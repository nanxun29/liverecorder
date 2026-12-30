using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveRecorder.Application.Abstractions.Auth;
using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Models.Auth;
using LiveRecorder.Application.Services;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace LiveRecorder.Infrastructure.Security;

/// <summary>
/// Hand rolled OAuth2 / OIDC authorization-code (PKCE) and device-code implementation. Deliberately
/// independent from the ASP.NET Core authentication schemes so the existing bearer-token sessions and
/// the client contract (<c>token</c>/<c>expiresAt</c>/<c>user</c>) stay exactly the same.
/// </summary>
public sealed class OAuthService : IOAuthService
{
    internal const string SettingsKey = "auth.oauth.config";
    private const string ProviderName = "oidc";
    private static readonly TimeSpan DiscoveryCacheLifetime = TimeSpan.FromMinutes(10);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IAppSettingRepository _appSettingRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserAccountRepository _userAccountRepository;
    private readonly AuthService _authService;
    private readonly IOAuthStateStore _stateStore;
    private readonly IMemoryCache _cache;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISystemLogService _systemLogService;
    private readonly ILogger<OAuthService> _logger;

    public OAuthService(
        IAppSettingRepository appSettingRepository,
        IUnitOfWork unitOfWork,
        IUserAccountRepository userAccountRepository,
        AuthService authService,
        IOAuthStateStore stateStore,
        IMemoryCache cache,
        IHttpClientFactory httpClientFactory,
        ISystemLogService systemLogService,
        ILogger<OAuthService> logger)
    {
        _appSettingRepository = appSettingRepository;
        _unitOfWork = unitOfWork;
        _userAccountRepository = userAccountRepository;
        _authService = authService;
        _stateStore = stateStore;
        _cache = cache;
        _httpClientFactory = httpClientFactory;
        _systemLogService = systemLogService;
        _logger = logger;
    }

    public async Task<OAuthSettingsDto> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        var setting = await _appSettingRepository.GetByKeyAsync(SettingsKey, cancellationToken);
        if (setting is null || string.IsNullOrWhiteSpace(setting.Value))
        {
            return new OAuthSettingsDto();
        }

        try
        {
            return JsonSerializer.Deserialize<OAuthSettingsDto>(setting.Value, JsonOptions) ?? new OAuthSettingsDto();
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Stored OAuth settings could not be parsed, falling back to defaults");
            return new OAuthSettingsDto();
        }
    }

    public async Task<OAuthSettingsDto> UpdateSettingsAsync(
        OAuthSettingsDto settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var normalized = settings.Clone();
        normalized.DisplayName = string.IsNullOrWhiteSpace(normalized.DisplayName) ? "单点登录" : normalized.DisplayName.Trim();
        normalized.Scopes = string.IsNullOrWhiteSpace(normalized.Scopes) ? "openid profile email" : normalized.Scopes.Trim();
        normalized.GroupsClaim = string.IsNullOrWhiteSpace(normalized.GroupsClaim)
            ? "groups,roles,realm_access.roles"
            : normalized.GroupsClaim.Trim();
        normalized.AllowedGroups = normalized.AllowedGroups
            .Where(static item => !string.IsNullOrWhiteSpace(item))
            .Select(static item => item.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var payload = JsonSerializer.Serialize(normalized, JsonOptions);
        var now = DateTimeOffset.UtcNow;
        var existing = await _appSettingRepository.GetByKeyAsync(SettingsKey, cancellationToken);
        if (existing is null)
        {
            await _appSettingRepository.AddAsync(new AppSetting(SettingsKey, payload, now), cancellationToken);
        }
        else
        {
            existing.Update(payload, now);
            _appSettingRepository.Update(existing);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        _cache.Remove(DiscoveryCacheKey(normalized.Authority));
        _cache.Remove(OidcConfigManagerCacheKey(normalized.Authority));
        return normalized;
    }

    public async Task<OAuthProviderInfoDto> GetProviderInfoAsync(CancellationToken cancellationToken = default)
    {
        var settings = await GetSettingsAsync(cancellationToken);
        var misconfiguration = Validate(settings);
        return new OAuthProviderInfoDto
        {
            Enabled = settings.Enabled,
            DisplayName = string.IsNullOrWhiteSpace(settings.DisplayName) ? "单点登录" : settings.DisplayName,
            Misconfigured = settings.Enabled && misconfiguration is not null,
            MisconfiguredReason = settings.Enabled ? misconfiguration : null,
            AllowLocalPasswordLogin = settings.AllowLocalPasswordLogin,
            DeviceFlowEnabled = settings.DeviceFlowEnabled,
            AutoRedirect = settings.AutoRedirect
        };
    }

    public async Task<OAuthStartResultDto> BeginAuthorizationAsync(
        BeginOAuthRequest request,
        string redirectUri,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = await GetSettingsAsync(cancellationToken);
        EnsureConfigured(settings);

        var endpoints = await ResolveEndpointsAsync(settings, cancellationToken);
        var state = CreateRandomToken(24);
        var codeVerifier = CreateRandomToken(32);
        var nonce = CreateRandomToken(16);
        var flow = string.Equals(request.Flow, "device", StringComparison.OrdinalIgnoreCase) ? "device" : "web";
        if (flow == "device" && !settings.DeviceFlowEnabled)
        {
            throw new InvalidOperationException("当前未启用设备码登录。");
        }

        _stateStore.SaveState(state, new OAuthStatePayload
        {
            Provider = ProviderName,
            CodeVerifier = codeVerifier,
            Nonce = nonce,
            ReturnUrl = NormalizeReturnUrl(request.ReturnUrl),
            RememberMe = request.RememberMe,
            Flow = flow,
            UserCode = string.IsNullOrWhiteSpace(request.UserCode) ? null : request.UserCode.Trim(),
            RedirectUri = redirectUri
        });

        var query = new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = settings.ClientId.Trim(),
            ["redirect_uri"] = redirectUri,
            ["scope"] = settings.Scopes.Trim(),
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = ComputeCodeChallenge(codeVerifier),
            ["code_challenge_method"] = "S256"
        };

        return new OAuthStartResultDto
        {
            RedirectUrl = AppendQuery(endpoints.AuthorizeEndpoint, query)
        };
    }

    public async Task<OAuthCallbackResultDto> HandleCallbackAsync(
        string code,
        string state,
        string? error,
        string redirectUri,
        CancellationToken cancellationToken = default)
    {
        var payload = _stateStore.TakeState(state)
            ?? throw new InvalidOperationException("登录状态已失效，请重新发起单点登录。");

        if (!string.IsNullOrWhiteSpace(error))
        {
            throw new InvalidOperationException($"身份提供方返回错误：{error}");
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            throw new InvalidOperationException("身份提供方没有返回授权码。");
        }

        var settings = await GetSettingsAsync(cancellationToken);
        EnsureConfigured(settings);
        var endpoints = await ResolveEndpointsAsync(settings, cancellationToken);

        var tokenResponse = await ExchangeCodeAsync(
            settings,
            endpoints,
            code,
            payload.CodeVerifier ?? string.Empty,
            payload.RedirectUri ?? redirectUri,
            cancellationToken);

        var claims = await ResolveClaimsAsync(
            settings,
            endpoints,
            tokenResponse.IdToken,
            tokenResponse.AccessToken,
            payload.Nonce,
            cancellationToken);

        var user = await ResolveUserAsync(settings, claims, cancellationToken);
        var session = await _authService.CreateSessionAsync(user, payload.RememberMe, cancellationToken);
        var result = new OAuthCallbackResultDto
        {
            Session = session,
            ReturnUrl = payload.ReturnUrl,
            RememberMe = payload.RememberMe
        };

        if (string.Equals(payload.Flow, "device", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(payload.UserCode))
        {
            if (!settings.DeviceFlowEnabled)
            {
                throw new InvalidOperationException("当前未启用设备码登录。");
            }

            // The browser completed the flow for a device code: hand the session to the polling app.
            var pending = _stateStore.GetDevice(payload.UserCode);
            if (pending is null ||
                pending.ProviderDriven ||
                !string.Equals(pending.Status, "pending", StringComparison.OrdinalIgnoreCase) ||
                DateTimeOffset.UtcNow > pending.ExpiresAt)
            {
                throw new InvalidOperationException("设备码已失效或已完成授权，请重新发起登录。");
            }

            pending.Status = "succeeded";
            pending.Result = result;
            pending.Message = "授权成功，请返回 App。";
            _stateStore.SaveDevice(payload.UserCode, pending);

            return new OAuthCallbackResultDto
            {
                Session = session,
                ReturnUrl = null,
                RememberMe = payload.RememberMe,
                DeviceAuthorized = true,
                DeviceUserCode = payload.UserCode
            };
        }

        return result;
    }

    public async Task<OAuthDeviceStartResultDto> BeginDeviceAuthorizationAsync(
        string verificationBaseUri,
        CancellationToken cancellationToken = default)
    {
        var settings = await GetSettingsAsync(cancellationToken);
        EnsureConfigured(settings);

        if (!settings.DeviceFlowEnabled)
        {
            throw new InvalidOperationException("当前未启用设备码登录。");
        }

        var endpoints = await ResolveEndpointsAsync(settings, cancellationToken);
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(10);
        var redirectUri = $"{verificationBaseUri.TrimEnd('/')}/api/auth/oauth/callback";

        if (!string.IsNullOrWhiteSpace(endpoints.DeviceAuthorizationEndpoint))
        {
            using var client = CreateClient();
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = settings.ClientId.Trim(),
                ["scope"] = settings.Scopes.Trim()
            });
            using var response = await client.PostAsync(endpoints.DeviceAuthorizationEndpoint, content, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"设备码申请失败（HTTP {(int)response.StatusCode}）：{Truncate(body, 200)}");
            }

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var deviceCode = ReadString(root, "device_code") ?? throw new InvalidOperationException("设备码响应缺少 device_code。");
            var userCode = ReadString(root, "user_code") ?? throw new InvalidOperationException("设备码响应缺少 user_code。");
            var verificationUri = ReadString(root, "verification_uri_complete") ?? ReadString(root, "verification_uri") ?? string.Empty;
            var interval = ReadInt(root, "interval") ?? 5;
            var expiresIn = ReadInt(root, "expires_in") ?? 600;

            _stateStore.SaveDevice(userCode, new OAuthDevicePending
            {
                Status = "pending",
                ProviderDriven = true,
                ProviderDeviceCode = deviceCode,
                ClientId = settings.ClientId.Trim(),
                ClientSecret = settings.ClientSecret,
                TokenEndpoint = endpoints.TokenEndpoint,
                UserInfoEndpoint = endpoints.UserInfoEndpoint,
                Scope = settings.Scopes.Trim(),
                RedirectUri = redirectUri,
                CreatedAt = DateTimeOffset.UtcNow,
                ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn)
            });

            return new OAuthDeviceStartResultDto
            {
                UserCode = userCode,
                VerificationUri = verificationUri,
                IntervalSeconds = Math.Clamp(interval, 3, 30),
                ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn),
                ProviderDriven = true
            };
        }

        // Fallback for providers without RFC 8628: the app shows a code, the user completes the normal
        // browser flow, and the callback attaches the session to this device code.
        var localCode = CreateUserCode();
        _stateStore.SaveDevice(localCode, new OAuthDevicePending
        {
            Status = "pending",
            ProviderDriven = false,
            RedirectUri = redirectUri,
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = expiresAt
        });

        return new OAuthDeviceStartResultDto
        {
            UserCode = localCode,
            VerificationUri = $"{verificationBaseUri.TrimEnd('/')}/auth/device?code={WebUtility.UrlEncode(localCode)}",
            IntervalSeconds = 5,
            ExpiresAt = expiresAt,
            ProviderDriven = false
        };
    }

    public async Task<OAuthDevicePollResultDto> PollDeviceAuthorizationAsync(
        string userCode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userCode))
        {
            return new OAuthDevicePollResultDto { Status = "expired", Message = "缺少设备码。" };
        }

        var pending = _stateStore.GetDevice(userCode);
        if (pending is null)
        {
            return new OAuthDevicePollResultDto { Status = "expired", Message = "设备码已失效，请重新发起登录。" };
        }

        if (DateTimeOffset.UtcNow > pending.ExpiresAt)
        {
            _stateStore.RemoveDevice(userCode);
            return new OAuthDevicePollResultDto { Status = "expired", Message = "设备码已过期，请重新发起登录。" };
        }

        if (string.Equals(pending.Status, "succeeded", StringComparison.OrdinalIgnoreCase) && pending.Result is not null)
        {
            _stateStore.RemoveDevice(userCode);
            return new OAuthDevicePollResultDto
            {
                Status = "succeeded",
                Session = pending.Result.Session,
                Message = "登录成功。"
            };
        }

        if (string.Equals(pending.Status, "denied", StringComparison.OrdinalIgnoreCase))
        {
            _stateStore.RemoveDevice(userCode);
            return new OAuthDevicePollResultDto { Status = "denied", Message = pending.Message ?? "授权被拒绝。" };
        }

        if (!pending.ProviderDriven)
        {
            return new OAuthDevicePollResultDto { Status = "pending", Message = "等待浏览器完成授权…" };
        }

        // Provider driven: poll the identity provider on behalf of the app.
        var settings = await GetSettingsAsync(cancellationToken);
        using var client = CreateClient();
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
            ["device_code"] = pending.ProviderDeviceCode ?? string.Empty,
            ["client_id"] = pending.ClientId ?? settings.ClientId.Trim()
        };
        if (!string.IsNullOrWhiteSpace(pending.ClientSecret))
        {
            form["client_secret"] = pending.ClientSecret.Trim();
        }

        using var content = new FormUrlEncodedContent(form);

        using var response = await client.PostAsync(pending.TokenEndpoint, content, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var errorCode = ReadErrorCode(body);
            return errorCode switch
            {
                "authorization_pending" => new OAuthDevicePollResultDto { Status = "pending", Message = "等待授权…" },
                "slow_down" => new OAuthDevicePollResultDto { Status = "slowDown", Message = "请降低轮询频率。" },
                "expired_token" => ExpireDevice(userCode),
                "access_denied" => DenyDevice(userCode, "用户拒绝了授权。"),
                _ => new OAuthDevicePollResultDto
                {
                    Status = "pending",
                    Message = errorCode is null ? $"授权服务返回 HTTP {(int)response.StatusCode}。" : $"授权失败：{errorCode}"
                }
            };
        }

        var tokenResponse = ParseTokenResponse(body);
        var endpoints = new OidcEndpoints(
            AuthorizeEndpoint: string.Empty,
            TokenEndpoint: pending.TokenEndpoint,
            UserInfoEndpoint: pending.UserInfoEndpoint,
            DeviceAuthorizationEndpoint: null,
            EndSessionEndpoint: null);
        var claims = await ResolveClaimsAsync(
            settings,
            endpoints,
            tokenResponse.IdToken,
            tokenResponse.AccessToken,
            nonce: null,
            cancellationToken);

        UserAccount user;
        try
        {
            user = await ResolveUserAsync(settings, claims, cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidOperationException)
        {
            return DenyDevice(userCode, ex.Message);
        }

        var session = await _authService.CreateSessionAsync(user, rememberMe: false, cancellationToken);
        var result = new OAuthCallbackResultDto
        {
            Session = session,
            RememberMe = false
        };

        _stateStore.RemoveDevice(userCode);
        return new OAuthDevicePollResultDto
        {
            Status = "succeeded",
            Session = session,
            Message = "登录成功。"
        };
    }

    public async Task<OAuthTestResultDto> TestConnectionAsync(
        OAuthSettingsDto? draft,
        string? redirectUri,
        CancellationToken cancellationToken = default)
    {
        var settings = draft ?? await GetSettingsAsync(cancellationToken);
        var warnings = new List<string>();
        var misconfiguration = Validate(settings);
        if (misconfiguration is not null)
        {
            return new OAuthTestResultDto
            {
                Success = false,
                Message = misconfiguration,
                RedirectUri = redirectUri,
                Warnings = warnings
            };
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
            var endpoints = await ResolveEndpointsAsync(settings, timeoutCts.Token, skipCache: true);
            if (string.IsNullOrWhiteSpace(endpoints.AuthorizeEndpoint))
            {
                warnings.Add("未发现 authorize 端点，请手动填写授权地址。");
            }

            if (string.IsNullOrWhiteSpace(endpoints.TokenEndpoint))
            {
                warnings.Add("未发现 token 端点，请手动填写令牌地址。");
            }

            if (!settings.AllowedGroups.Any())
            {
                warnings.Add("未配置允许的用户组，任何人都无法通过单点登录进入。");
            }

            var discoverySucceeded = !string.IsNullOrWhiteSpace(settings.Authority);
            return new OAuthTestResultDto
            {
                Success = !string.IsNullOrWhiteSpace(endpoints.AuthorizeEndpoint) &&
                          !string.IsNullOrWhiteSpace(endpoints.TokenEndpoint),
                Message = discoverySucceeded
                    ? "已成功读取身份提供方元数据。"
                    : "已使用手动填写的端点（未配置 authority，跳过自动发现）。",
                Issuer = endpoints.Issuer,
                AuthorizeEndpoint = endpoints.AuthorizeEndpoint,
                TokenEndpoint = endpoints.TokenEndpoint,
                UserInfoEndpoint = endpoints.UserInfoEndpoint,
                DeviceAuthorizationEndpoint = endpoints.DeviceAuthorizationEndpoint,
                SupportsIdToken = !string.IsNullOrWhiteSpace(endpoints.JwksUri) ||
                                  (!string.IsNullOrWhiteSpace(settings.Authority)),
                RedirectUri = redirectUri,
                Warnings = warnings
            };
        }
        catch (Exception ex)
        {
            return new OAuthTestResultDto
            {
                Success = false,
                Message = $"连接失败：{ex.Message}",
                RedirectUri = redirectUri,
                Warnings = warnings
            };
        }
    }

    private OAuthDevicePollResultDto ExpireDevice(string userCode)
    {
        _stateStore.RemoveDevice(userCode);
        return new OAuthDevicePollResultDto { Status = "expired", Message = "设备码已过期，请重新发起登录。" };
    }

    private OAuthDevicePollResultDto DenyDevice(string userCode, string message)
    {
        var pending = _stateStore.GetDevice(userCode);
        if (pending is not null)
        {
            pending.Status = "denied";
            pending.Message = message;
            _stateStore.SaveDevice(userCode, pending);
        }

        return new OAuthDevicePollResultDto { Status = "denied", Message = message };
    }

    private async Task<OAuthTokenResponse> ExchangeCodeAsync(
        OAuthSettingsDto settings,
        OidcEndpoints endpoints,
        string code,
        string codeVerifier,
        string redirectUri,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(endpoints.TokenEndpoint))
        {
            throw new InvalidOperationException("未配置令牌端点（token endpoint）。");
        }

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = settings.ClientId.Trim(),
            ["code_verifier"] = codeVerifier
        };
        if (!string.IsNullOrWhiteSpace(settings.ClientSecret))
        {
            form["client_secret"] = settings.ClientSecret.Trim();
        }

        using var client = CreateClient();
        using var content = new FormUrlEncodedContent(form);
        using var response = await client.PostAsync(endpoints.TokenEndpoint, content, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"令牌交换失败（HTTP {(int)response.StatusCode}）：{Truncate(body, 300)}");
        }

        var token = ParseTokenResponse(body);
        if (string.IsNullOrWhiteSpace(token.AccessToken) && string.IsNullOrWhiteSpace(token.IdToken))
        {
            throw new InvalidOperationException("令牌响应既没有 access_token 也没有 id_token。");
        }

        return token;
    }

    private async Task<ClaimsIdentity> ResolveClaimsAsync(
        OAuthSettingsDto settings,
        OidcEndpoints endpoints,
        string? idToken,
        string? accessToken,
        string? nonce,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(idToken) && !string.IsNullOrWhiteSpace(settings.Authority))
        {
            var identity = await ValidateIdTokenAsync(settings, idToken, nonce, cancellationToken);
            if (identity is not null)
            {
                return identity;
            }
        }

        var userInfoEndpoint = endpoints.UserInfoEndpoint;
        if (string.IsNullOrWhiteSpace(userInfoEndpoint))
        {
            throw new InvalidOperationException("无法读取用户信息：既没有通过验签的 id_token，也没有配置 userinfo 端点。");
        }

        if (string.IsNullOrWhiteSpace(accessToken))
        {
            throw new InvalidOperationException("缺少 access_token，无法调用 userinfo 端点。");
        }

        using var client = CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, userInfoEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"读取用户信息失败（HTTP {(int)response.StatusCode}）。");
        }

        using var document = JsonDocument.Parse(body);
        var claims = new List<Claim>();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in property.Value.EnumerateArray())
                {
                    claims.Add(new Claim(property.Name, item.ToString()));
                }

                continue;
            }

            claims.Add(new Claim(
                property.Name,
                property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? string.Empty : property.Value.ToString()));
        }

        return new ClaimsIdentity(claims, "oauth2");
    }

    private async Task<ClaimsIdentity?> ValidateIdTokenAsync(
        OAuthSettingsDto settings,
        string idToken,
        string? nonce,
        CancellationToken cancellationToken)
    {
        var authority = settings.Authority.Trim().TrimEnd('/');
        var metadataAddress = $"{authority}/.well-known/openid-configuration";
        try
        {
            var configurationManager = _cache.GetOrCreate(OidcConfigManagerCacheKey(settings.Authority), entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = DiscoveryCacheLifetime;
                return new ConfigurationManager<OpenIdConnectConfiguration>(
                    metadataAddress,
                    new OpenIdConnectConfigurationRetriever(),
                    new HttpDocumentRetriever(CreateClient()) { RequireHttps = metadataAddress.StartsWith("https", StringComparison.OrdinalIgnoreCase) });
            })!;

            var configuration = await configurationManager.GetConfigurationAsync(cancellationToken);
            var handler = new JsonWebTokenHandler();
            var parameters = new TokenValidationParameters
            {
                ValidIssuer = configuration.Issuer,
                ValidAudience = settings.ClientId.Trim(),
                IssuerSigningKeys = configuration.SigningKeys,
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ClockSkew = TimeSpan.FromSeconds(Math.Clamp(settings.ClockSkewSeconds, 0, 3600))
            };

            var result = await handler.ValidateTokenAsync(idToken, parameters);
            if (!result.IsValid)
            {
                throw new InvalidOperationException($"id_token 校验失败：{result.Exception?.Message ?? "未知原因"}");
            }

            if (!string.IsNullOrWhiteSpace(nonce))
            {
                var tokenNonce = result.ClaimsIdentity.FindFirst("nonce")?.Value;
                if (!string.Equals(tokenNonce, nonce, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("id_token 的 nonce 不匹配。");
                }
            }

            return result.ClaimsIdentity;
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not InvalidCastException)
        {
            _logger.LogWarning(ex, "id_token validation failed, falling back to the userinfo endpoint");
            return null;
        }
    }

    private async Task<UserAccount> ResolveUserAsync(
        OAuthSettingsDto settings,
        ClaimsIdentity identity,
        CancellationToken cancellationToken)
    {
        var claims = identity.Claims.ToList();
        var subject = OAuthClaimReader.ReadString(claims, settings.SubjectClaim);
        if (string.IsNullOrWhiteSpace(subject))
        {
            throw new InvalidOperationException($"身份声明中缺少 {settings.SubjectClaim}，无法识别用户。");
        }

        var groups = ResolveGroups(settings, claims);
        var allowedGroups = settings.AllowedGroups;
        var matchedGroups = groups
            .Intersect(allowedGroups, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (allowedGroups.Count == 0)
        {
            await LogDeniedAsync(subject, groups, allowedGroups, "未配置允许的用户组（fail-closed）。", cancellationToken);
            throw new InvalidOperationException("单点登录未配置允许的用户组，已拒绝登录。请联系管理员在“单点登录”设置中配置。");
        }

        if (matchedGroups.Length == 0)
        {
            await LogDeniedAsync(subject, groups, allowedGroups, "用户不属于任何允许的用户组。", cancellationToken);
            throw new InvalidOperationException(
                $"该账号不在允许的用户组内。当前组：{(groups.Count == 0 ? "无" : string.Join(", ", groups))}；允许：{string.Join(", ", allowedGroups)}。");
        }

        var email = OAuthClaimReader.ReadString(claims, settings.EmailClaim);
        var displayName = OAuthClaimReader.ReadString(claims, settings.DisplayNameClaim)
                          ?? OAuthClaimReader.ReadString(claims, settings.UsernameClaim)
                          ?? subject;
        var preferredUsername = OAuthClaimReader.ReadString(claims, settings.UsernameClaim)
                                ?? BuildUsernameFromEmail(email)
                                ?? $"oidc_{ShortHash(subject)}";

        var existing = await _userAccountRepository.GetByExternalIdentityAsync(ProviderName, subject, cancellationToken);
        if (existing is not null)
        {
            if (!existing.IsActive)
            {
                throw new InvalidOperationException("该账号已被停用。");
            }

            existing.LinkExternalIdentity(ProviderName, subject, settings.Authority, email, displayName);
            existing.RecordLogin(DateTimeOffset.UtcNow);
            _userAccountRepository.Update(existing);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return existing;
        }

        if (!settings.AutoProvisionUsers)
        {
            await LogDeniedAsync(subject, groups, allowedGroups, "自动创建账号已关闭，且没有匹配的本地账号。", cancellationToken);
            throw new InvalidOperationException("该账号尚未在本系统中创建，且自动创建已关闭。");
        }

        var username = await EnsureUniqueUsernameAsync(preferredUsername, cancellationToken);
        var user = new UserAccount(username, displayName, passwordHash: null!, DateTimeOffset.UtcNow);
        user.LinkExternalIdentity(ProviderName, subject, settings.Authority, email, displayName);
        user.RecordLogin(DateTimeOffset.UtcNow);
        await _userAccountRepository.AddAsync(user, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "Auth",
            "已通过单点登录创建本地账号。",
            $"username={user.Username}; subject={subject}; groups={string.Join('|', groups)}",
            cancellationToken: cancellationToken);

        return user;
    }

    private static IReadOnlyList<string> ResolveGroups(OAuthSettingsDto settings, IReadOnlyList<Claim> claims)
    {
        var paths = settings.GroupsClaim
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var groups = new List<string>();
        foreach (var path in paths)
        {
            groups.AddRange(OAuthClaimReader.ReadValues(claims, path));
        }

        return groups
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task<string> EnsureUniqueUsernameAsync(string candidate, CancellationToken cancellationToken)
    {
        var sanitized = SanitizeUsername(candidate);
        if (!await _userAccountRepository.UsernameExistsAsync(sanitized, cancellationToken))
        {
            return sanitized;
        }

        for (var suffix = 2; suffix <= 50; suffix++)
        {
            var attempt = $"{sanitized}-{suffix}";
            if (!await _userAccountRepository.UsernameExistsAsync(attempt, cancellationToken))
            {
                return attempt;
            }
        }

        return $"oidc_{ShortHash(candidate)}";
    }

    private async Task LogDeniedAsync(
        string subject,
        IReadOnlyList<string> groups,
        IReadOnlyList<string> allowedGroups,
        string reason,
        CancellationToken cancellationToken)
    {
        _logger.LogWarning(
            "SSO login denied for subject {Subject}. reason={Reason}; groups={Groups}; allowed={Allowed}",
            subject,
            reason,
            string.Join('|', groups),
            string.Join('|', allowedGroups));

        try
        {
            await _systemLogService.WriteAsync(
                SystemLogLevel.Warning,
                "Auth",
                "单点登录被拒绝。",
                $"reason={reason}; subject={subject}; groups={(groups.Count == 0 ? "-" : string.Join('|', groups))}; allowed={(allowedGroups.Count == 0 ? "-" : string.Join('|', allowedGroups))}",
                cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to write SSO denial audit log");
        }
    }

    private static string? Validate(OAuthSettingsDto settings)
    {
        if (!settings.Enabled)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(settings.ClientId))
        {
            return "未配置 Client ID。";
        }

        if (string.IsNullOrWhiteSpace(settings.Authority) &&
            (string.IsNullOrWhiteSpace(settings.AuthorizeUrl) || string.IsNullOrWhiteSpace(settings.TokenUrl)))
        {
            return "请填写 Authority（推荐）或同时填写授权地址与令牌地址。";
        }

        if (!settings.AllowedGroups.Any(static group => !string.IsNullOrWhiteSpace(group)))
        {
            // Fail closed: an empty allow-list must never mean "everyone".
            return "未配置允许的用户组：启用单点登录后必须至少配置一个可登录的组名。";
        }

        return null;
    }

    private static void EnsureConfigured(OAuthSettingsDto settings)
    {
        if (!settings.Enabled)
        {
            throw new InvalidOperationException("单点登录未启用。");
        }

        var misconfiguration = Validate(settings);
        if (misconfiguration is not null)
        {
            throw new InvalidOperationException(misconfiguration);
        }
    }

    private async Task<OidcEndpoints> ResolveEndpointsAsync(
        OAuthSettingsDto settings,
        CancellationToken cancellationToken,
        bool skipCache = false)
    {
        var authority = settings.Authority.Trim().TrimEnd('/');
        OidcEndpoints? discovered = null;

        if (!string.IsNullOrWhiteSpace(authority))
        {
            var cacheKey = DiscoveryCacheKey(authority);
            if (skipCache)
            {
                _cache.Remove(cacheKey);
                _cache.Remove(OidcConfigManagerCacheKey(authority));
            }

            if (!_cache.TryGetValue(cacheKey, out discovered))
            {
                try
                {
                    using var client = CreateClient();
                    var metadataAddress = $"{authority}/.well-known/openid-configuration";
                    using var response = await client.GetAsync(metadataAddress, cancellationToken);
                    var body = await response.Content.ReadAsStringAsync(cancellationToken);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new InvalidOperationException(
                            $"无法读取 {metadataAddress}（HTTP {(int)response.StatusCode}）。");
                    }

                    using var document = JsonDocument.Parse(body);
                    var root = document.RootElement;
                    discovered = new OidcEndpoints(
                        ReadString(root, "authorization_endpoint") ?? string.Empty,
                        ReadString(root, "token_endpoint"),
                        ReadString(root, "userinfo_endpoint"),
                        ReadString(root, "device_authorization_endpoint"),
                        ReadString(root, "end_session_endpoint"),
                        ReadString(root, "issuer") ?? authority,
                        ReadString(root, "jwks_uri"));
                    _cache.Set(cacheKey, discovered, DiscoveryCacheLifetime);
                }
                catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
                {
                    _logger.LogWarning(ex, "OIDC discovery failed for authority {Authority}", authority);
                    discovered = new OidcEndpoints(string.Empty, null, null, null, null, authority, null);
                }
            }
        }

        discovered ??= new OidcEndpoints(string.Empty, null, null, null, null, authority, null);

        return discovered with
        {
            AuthorizeEndpoint = string.IsNullOrWhiteSpace(settings.AuthorizeUrl)
                ? discovered.AuthorizeEndpoint
                : settings.AuthorizeUrl.Trim(),
            TokenEndpoint = string.IsNullOrWhiteSpace(settings.TokenUrl) ? discovered.TokenEndpoint : settings.TokenUrl.Trim(),
            UserInfoEndpoint = string.IsNullOrWhiteSpace(settings.UserInfoUrl) ? discovered.UserInfoEndpoint : settings.UserInfoUrl.Trim(),
            EndSessionEndpoint = string.IsNullOrWhiteSpace(settings.EndSessionUrl)
                ? discovered.EndSessionEndpoint
                : settings.EndSessionUrl.Trim()
        };
    }

    private HttpClient CreateClient() => _httpClientFactory.CreateClient("oauth");

    internal static string DiscoveryCacheKey(string authority) => $"oauth:discovery:{authority.Trim().TrimEnd('/').ToLowerInvariant()}";

    internal static string OidcConfigManagerCacheKey(string authority) => $"oauth:oidc-config:{authority.Trim().TrimEnd('/').ToLowerInvariant()}";

    private static OAuthTokenResponse ParseTokenResponse(string body)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        return new OAuthTokenResponse(
            ReadString(root, "access_token"),
            ReadString(root, "id_token"),
            ReadString(root, "refresh_token"),
            ReadString(root, "token_type"),
            ReadInt(root, "expires_in"));
    }

    private static string? ReadErrorCode(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return ReadString(document.RootElement, "error");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ReadString(JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(propertyName, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? ReadInt(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        };
    }

    private static string ComputeCodeChallenge(string codeVerifier)
    {
        var bytes = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier));
        return Base64UrlEncode(bytes);
    }

    private static string CreateRandomToken(int byteLength) => Base64UrlEncode(RandomNumberGenerator.GetBytes(byteLength));

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string CreateUserCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var buffer = new char[8];
        var bytes = RandomNumberGenerator.GetBytes(buffer.Length);
        for (var index = 0; index < buffer.Length; index++)
        {
            buffer[index] = alphabet[bytes[index] % alphabet.Length];
        }

        return new string(buffer);
    }

    internal static string? NormalizeReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            return null;
        }

        var trimmed = returnUrl.Trim();
        // Only in-app absolute paths are allowed, so the callback cannot be used as an open redirect.
        if (!trimmed.StartsWith('/') ||
            trimmed.StartsWith("//", StringComparison.Ordinal) ||
            trimmed.StartsWith("/\\", StringComparison.Ordinal) ||
            trimmed.Contains('\\') ||
            trimmed.Any(char.IsControl))
        {
            return null;
        }

        return trimmed;
    }

    private static string? BuildUsernameFromEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        var atIndex = email.IndexOf('@', StringComparison.Ordinal);
        return atIndex > 0 ? email[..atIndex] : email;
    }

    private static string SanitizeUsername(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(character) || character is '.' or '_' or '-')
            {
                builder.Append(character);
            }
        }

        var sanitized = builder.ToString().Trim('.', '_', '-');
        if (sanitized.Length == 0)
        {
            sanitized = "oidc-user";
        }

        return sanitized.Length <= 48 ? sanitized : sanitized[..48];
    }

    private static string ShortHash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes)[..8].ToLowerInvariant();
    }

    private static string AppendQuery(string baseUrl, IReadOnlyDictionary<string, string?> values)
    {
        var separator = baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        var builder = new StringBuilder(baseUrl);
        foreach (var (key, value) in values)
        {
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            builder.Append(builder.Length == baseUrl.Length ? separator : '&');
            builder.Append(WebUtility.UrlEncode(key));
            builder.Append('=');
            builder.Append(WebUtility.UrlEncode(value));
        }

        return builder.ToString();
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private sealed record OAuthTokenResponse(
        string? AccessToken,
        string? IdToken,
        string? RefreshToken,
        string? TokenType,
        int? ExpiresIn);

    private sealed record OidcEndpoints(
        string AuthorizeEndpoint,
        string? TokenEndpoint,
        string? UserInfoEndpoint,
        string? DeviceAuthorizationEndpoint,
        string? EndSessionEndpoint,
        string? Issuer = null,
        string? JwksUri = null);
}
