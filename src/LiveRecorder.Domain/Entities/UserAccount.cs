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

    public string PasswordHash { get; private set; } = string.Empty;

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public void UpdatePassword(string passwordHash)
    {
        PasswordHash = passwordHash;
    }
}
