using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Models.Logs;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace LiveRecorder.Application.Services;

public sealed class SystemLogService : ISystemLogService
{
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ISystemLogRepository _systemLogRepository;

    public SystemLogService(
        IServiceScopeFactory serviceScopeFactory,
        ISystemLogRepository systemLogRepository)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _systemLogRepository = systemLogRepository;
    }

    public async Task WriteAsync(
        SystemLogLevel level,
        string category,
        string message,
        string? detail = null,
        Guid? liveRoomId = null,
        Guid? recordSessionId = null,
        Guid? recordTaskId = null,
        CancellationToken cancellationToken = default)
    {
        var entry = new SystemLogEntry(level, category, message, detail, liveRoomId, recordSessionId, recordTaskId, DateTimeOffset.UtcNow);

        using var scope = _serviceScopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ISystemLogRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await repository.AddAsync(entry, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SystemLogDto>> ListAsync(
        Guid? liveRoomId = null,
        Guid? recordSessionId = null,
        Guid? recordTaskId = null,
        int take = 200,
        CancellationToken cancellationToken = default)
    {
        var entries = await _systemLogRepository.ListAsync(liveRoomId, recordSessionId, recordTaskId, take, cancellationToken);
        return entries
            .Select(static item => new SystemLogDto
            {
                Id = item.Id,
                Level = item.Level,
                Category = item.Category,
                Message = item.Message,
                Detail = item.Detail,
                LiveRoomId = item.LiveRoomId,
                RecordSessionId = item.RecordSessionId,
                RecordTaskId = item.RecordTaskId,
                CreatedAt = item.CreatedAt
            })
            .ToList();
    }
}
