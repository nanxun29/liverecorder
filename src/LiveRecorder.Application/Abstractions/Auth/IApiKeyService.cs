using LiveRecorder.Application.Models.Auth;

namespace LiveRecorder.Application.Abstractions.Auth;

public interface IApiKeyService
{
    Task<IReadOnlyList<ApiKeyDto>> ListAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<CreateApiKeyResponse> CreateAsync(Guid userId, CreateApiKeyRequest request, CancellationToken cancellationToken = default);

    Task<ApiKeyDto> UpdateAsync(Guid userId, Guid apiKeyId, UpdateApiKeyRequest request, CancellationToken cancellationToken = default);

    Task RevokeAsync(Guid userId, Guid apiKeyId, CancellationToken cancellationToken = default);

    Task<AuthenticatedUser?> ValidateKeyAsync(string rawKey, string? remoteIp = null, CancellationToken cancellationToken = default);
}
