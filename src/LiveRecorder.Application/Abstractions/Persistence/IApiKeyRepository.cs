using LiveRecorder.Domain.Entities;

namespace LiveRecorder.Application.Abstractions.Persistence;

public interface IApiKeyRepository
{
    Task<IReadOnlyList<ApiKey>> ListByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<ApiKey?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<ApiKey?> GetByKeyHashAsync(string keyHash, CancellationToken cancellationToken = default);

    Task AddAsync(ApiKey apiKey, CancellationToken cancellationToken = default);

    void Update(ApiKey apiKey);

    Task RecordUsageAsync(Guid id, DateTimeOffset usedAt, string? remoteIp, CancellationToken cancellationToken = default);
}
