using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using LiveRecorder.Application.Abstractions.Auth;
using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Models.Auth;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Services;

public sealed class ApiKeyService : IApiKeyService
{
    public const string KeyPrefixToken = "lr_live_";
    private const int KeyRandomByteLength = 32;
    private const int MaxKeyNameLength = 128;
    private const int MaxExpiresInDays = 3650;
    private static readonly TimeSpan UsageUpdateThrottleWindow = TimeSpan.FromSeconds(60);

    private static readonly ConcurrentDictionary<Guid, DateTimeOffset> LastUsageWriteAt = new();

    private readonly IApiKeyRepository _apiKeyRepository;
    private readonly IUserAccountRepository _userAccountRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISystemLogService _systemLogService;

    public ApiKeyService(
        IApiKeyRepository apiKeyRepository,
        IUserAccountRepository userAccountRepository,
        IUnitOfWork unitOfWork,
        ISystemLogService systemLogService)
    {
        _apiKeyRepository = apiKeyRepository;
        _userAccountRepository = userAccountRepository;
        _unitOfWork = unitOfWork;
        _systemLogService = systemLogService;
    }

    public async Task<IReadOnlyList<ApiKeyDto>> ListAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var keys = await _apiKeyRepository.ListByUserIdAsync(userId, cancellationToken);
        return keys.Select(Map).ToList();
    }

    public async Task<CreateApiKeyResponse> CreateAsync(
        Guid userId,
        CreateApiKeyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var name = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("请输入 API 密钥名称。");
        }

        if (name.Length > MaxKeyNameLength)
        {
            throw new InvalidOperationException($"API 密钥名称长度不能超过 {MaxKeyNameLength} 个字符。");
        }

        if (!Enum.IsDefined(request.Scope))
        {
            throw new InvalidOperationException("无效的 API 密钥权限范围。");
        }

        var user = await _userAccountRepository.GetByIdAsync(userId, cancellationToken)
            ?? throw new KeyNotFoundException("当前账号不存在。");
        if (!user.IsActive)
        {
            throw new UnauthorizedAccessException("当前账号已被禁用。");
        }

        var now = DateTimeOffset.UtcNow;
        DateTimeOffset? expiresAt = request.ExpiresInDays is > 0
            ? now.AddDays(Math.Clamp(request.ExpiresInDays.Value, 1, MaxExpiresInDays))
            : null;

        var plaintext = GeneratePlaintextKey();
        var keyPrefix = BuildDisplayPrefix(plaintext);
        var keyHash = ComputeSha256Hex(plaintext);

        var apiKey = new ApiKey(userId, name, keyPrefix, keyHash, request.Scope, expiresAt, now);
        await _apiKeyRepository.AddAsync(apiKey, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "Auth",
            $"Created API key '{apiKey.Name}' ({apiKey.KeyPrefix}) with scope {apiKey.Scope}.",
            cancellationToken: cancellationToken);

        return new CreateApiKeyResponse
        {
            ApiKey = Map(apiKey),
            PlaintextKey = plaintext
        };
    }

    public async Task<ApiKeyDto> UpdateAsync(
        Guid userId,
        Guid apiKeyId,
        UpdateApiKeyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var apiKey = await _apiKeyRepository.GetByIdAsync(apiKeyId, cancellationToken);
        if (apiKey is null || apiKey.UserAccountId != userId || apiKey.RevokedAt is not null)
        {
            throw new KeyNotFoundException("未找到指定的 API 密钥。");
        }

        if (request.Name is not null)
        {
            var trimmedName = request.Name.Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                throw new InvalidOperationException("API 密钥名称不能为空。");
            }

            if (trimmedName.Length > MaxKeyNameLength)
            {
                throw new InvalidOperationException($"API 密钥名称长度不能超过 {MaxKeyNameLength} 个字符。");
            }
        }

        if (request.Scope.HasValue && !Enum.IsDefined(request.Scope.Value))
        {
            throw new InvalidOperationException("无效的 API 密钥权限范围。");
        }

        apiKey.Update(request.Name, request.Scope, request.IsEnabled);
        _apiKeyRepository.Update(apiKey);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "Auth",
            $"Updated API key '{apiKey.Name}' ({apiKey.KeyPrefix}): enabled={apiKey.IsEnabled}, scope={apiKey.Scope}.",
            cancellationToken: cancellationToken);

        return Map(apiKey);
    }

    public async Task RevokeAsync(Guid userId, Guid apiKeyId, CancellationToken cancellationToken = default)
    {
        var apiKey = await _apiKeyRepository.GetByIdAsync(apiKeyId, cancellationToken);
        if (apiKey is null || apiKey.UserAccountId != userId || apiKey.RevokedAt is not null)
        {
            throw new KeyNotFoundException("未找到指定的 API 密钥。");
        }

        apiKey.Revoke(DateTimeOffset.UtcNow);
        _apiKeyRepository.Update(apiKey);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        LastUsageWriteAt.TryRemove(apiKey.Id, out _);

        await _systemLogService.WriteAsync(
            SystemLogLevel.Warning,
            "Auth",
            $"Revoked API key '{apiKey.Name}' ({apiKey.KeyPrefix}).",
            cancellationToken: cancellationToken);
    }

    public async Task<AuthenticatedUser?> ValidateKeyAsync(
        string rawKey,
        string? remoteIp = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            return null;
        }

        var trimmed = rawKey.Trim();
        if (!trimmed.StartsWith("lr_", StringComparison.Ordinal))
        {
            return null;
        }

        var keyHash = ComputeSha256Hex(trimmed);
        var apiKey = await _apiKeyRepository.GetByKeyHashAsync(keyHash, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        if (apiKey is null || !apiKey.IsValid(now))
        {
            return null;
        }

        var user = await _userAccountRepository.GetByIdAsync(apiKey.UserAccountId, cancellationToken);
        if (user is null || !user.IsActive)
        {
            return null;
        }

        if (ShouldRecordUsage(apiKey, now))
        {
            LastUsageWriteAt[apiKey.Id] = now;
            apiKey.RecordUsage(now, remoteIp);
            _apiKeyRepository.Update(apiKey);
            try
            {
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch
            {
                // Usage timestamp is best-effort and must never fail an authenticated API request.
            }
        }

        return new AuthenticatedUser
        {
            UserId = user.Id,
            Username = user.Username,
            DisplayName = user.DisplayName,
            Token = apiKey.KeyPrefix,
            ExpiresAt = apiKey.ExpiresAt ?? DateTimeOffset.MaxValue,
            AuthMethod = "api_key",
            ApiKeyScope = apiKey.Scope,
            ApiKeyId = apiKey.Id
        };
    }

    public static string ComputeSha256Hex(string plaintext)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(plaintext));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string GeneratePlaintextKey()
    {
        var bytes = RandomNumberGenerator.GetBytes(KeyRandomByteLength);
        var encoded = Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
        return $"{KeyPrefixToken}{encoded}";
    }

    private static string BuildDisplayPrefix(string plaintext)
    {
        var visibleLength = Math.Min(16, plaintext.Length);
        return $"{plaintext[..visibleLength]}...";
    }

    private static bool ShouldRecordUsage(ApiKey apiKey, DateTimeOffset now)
    {
        if (LastUsageWriteAt.TryGetValue(apiKey.Id, out var lastWritten) &&
            now - lastWritten < UsageUpdateThrottleWindow)
        {
            return false;
        }

        return apiKey.LastUsedAt is null || now - apiKey.LastUsedAt.Value >= UsageUpdateThrottleWindow;
    }

    private static ApiKeyDto Map(ApiKey key) => new()
    {
        Id = key.Id,
        Name = key.Name,
        KeyPrefix = key.KeyPrefix,
        Scope = key.Scope,
        IsEnabled = key.IsEnabled,
        ExpiresAt = key.ExpiresAt,
        LastUsedAt = key.LastUsedAt,
        LastUsedIp = key.LastUsedIp,
        CreatedAt = key.CreatedAt
    };
}
