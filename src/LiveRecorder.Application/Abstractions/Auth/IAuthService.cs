using LiveRecorder.Application.Models.Auth;

namespace LiveRecorder.Application.Abstractions.Auth;

public interface IAuthService
{
    Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);

    Task LogoutAsync(string token, CancellationToken cancellationToken = default);

    Task<AuthenticatedUser?> ValidateTokenAsync(string token, CancellationToken cancellationToken = default);

    Task ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken cancellationToken = default);
}
