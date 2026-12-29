namespace LiveRecorder.Application.Models.Auth;

public sealed class LoginRequest
{
    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public bool RememberMe { get; set; }
}

public sealed class AuthenticatedUser
{
    public required Guid UserId { get; init; }

    public required string Username { get; init; }

    public required string DisplayName { get; init; }

    public required string Token { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public string AuthMethod { get; init; } = "session";

    public LiveRecorder.Domain.Enums.ApiKeyScope? ApiKeyScope { get; init; }

    public Guid? ApiKeyId { get; init; }
}

public sealed class LoginResponse
{
    public required string Token { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public required AuthenticatedUser User { get; init; }
}

public sealed class ChangePasswordRequest
{
    public string CurrentPassword { get; set; } = string.Empty;

    public string NewPassword { get; set; } = string.Empty;
}
