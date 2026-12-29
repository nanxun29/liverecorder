using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Domain.Entities;

public class ApiKey
{
    private ApiKey()
    {
    }

    public ApiKey(
        Guid userAccountId,
        string name,
        string keyPrefix,
        string keyHash,
        ApiKeyScope scope,
        DateTimeOffset? expiresAt,
        DateTimeOffset createdAt)
    {
        Id = Guid.NewGuid();
        UserAccountId = userAccountId;
        Name = name;
        KeyPrefix = keyPrefix;
        KeyHash = keyHash;
        Scope = scope;
        IsEnabled = true;
        ExpiresAt = expiresAt;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public Guid UserAccountId { get; private set; }

    public UserAccount? UserAccount { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string KeyPrefix { get; private set; } = string.Empty;

    public string KeyHash { get; private set; } = string.Empty;

    public ApiKeyScope Scope { get; private set; } = ApiKeyScope.Operate;

    public bool IsEnabled { get; private set; } = true;

    public DateTimeOffset? ExpiresAt { get; private set; }

    public DateTimeOffset? LastUsedAt { get; private set; }

    public string? LastUsedIp { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsValid(DateTimeOffset now) =>
        RevokedAt is null &&
        IsEnabled &&
        (ExpiresAt is null || ExpiresAt.Value > now);

    public void Update(string? name, ApiKeyScope? scope, bool? isEnabled)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            Name = name.Trim();
        }

        if (scope.HasValue)
        {
            Scope = scope.Value;
        }

        if (isEnabled.HasValue)
        {
            IsEnabled = isEnabled.Value;
        }
    }

    public void RecordUsage(DateTimeOffset usedAt, string? ip)
    {
        LastUsedAt = usedAt;
        LastUsedIp = string.IsNullOrWhiteSpace(ip)
            ? null
            : ip.Trim().Length > 64
                ? ip.Trim()[..64]
                : ip.Trim();
    }

    public void Revoke(DateTimeOffset revokedAt)
    {
        RevokedAt = revokedAt;
        IsEnabled = false;
    }
}
