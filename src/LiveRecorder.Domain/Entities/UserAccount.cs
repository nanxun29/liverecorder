namespace LiveRecorder.Domain.Entities;

public class UserAccount
{
    private UserAccount()
    {
    }

    public UserAccount(string username, string displayName, string passwordHash, DateTimeOffset createdAt)
    {
        Id = Guid.NewGuid();
        Username = username;
        DisplayName = displayName;
        PasswordHash = passwordHash;
        IsActive = true;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public string Username { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    /// <summary>Null for accounts that only sign in through an external identity provider.</summary>
    public string? PasswordHash { get; private set; }

    public string? Email { get; private set; }

    public string? ExternalProvider { get; private set; }

    public string? ExternalSubject { get; private set; }

    public string? ExternalIssuer { get; private set; }

    public DateTimeOffset? LastLoginAt { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public bool HasPassword => !string.IsNullOrWhiteSpace(PasswordHash);

    public void UpdatePassword(string passwordHash)
    {
        PasswordHash = passwordHash;
    }

    /// <summary>Links (or relinks) an external identity, e.g. <c>https://sso.example.com|sub-123</c>.</summary>
    public void LinkExternalIdentity(string provider, string subject, string? issuer, string? email, string displayName)
    {
        ExternalProvider = Truncate(provider, 64);
        ExternalSubject = Truncate(subject, 256);
        ExternalIssuer = Truncate(issuer, 256);
        Email = Truncate(email, 256);
        if (!string.IsNullOrWhiteSpace(displayName))
        {
            DisplayName = Truncate(displayName, 64);
        }
    }

    public void RecordLogin(DateTimeOffset at)
    {
        LastLoginAt = at;
    }

    public void SetUsername(string username) => Username = Truncate(username, 64);

    public void SetDisplayName(string displayName) => DisplayName = Truncate(displayName, 64);

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
