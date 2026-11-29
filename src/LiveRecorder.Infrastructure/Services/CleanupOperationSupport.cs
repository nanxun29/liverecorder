using System.Text.Json;
using LiveRecorder.Application.Models.Cleanup;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Infrastructure.Services;

internal static class CleanupOperationSupport
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static CleanupOperationDto Map(CleanupOperation operation) => new()
    {
        Id = operation.Id,
        Kind = MapKind(operation.Kind),
        Status = MapStatus(operation.Status),
        DeleteFiles = operation.DeleteFiles,
        CreatedAt = operation.CreatedAt,
        StartedAt = operation.StartedAt,
        CompletedAt = operation.CompletedAt,
        TotalSessionCount = operation.TotalSessionCount,
        ProcessedSessionCount = operation.ProcessedSessionCount,
        DeletedSessionCount = operation.DeletedSessionCount,
        DeletedTaskCount = operation.DeletedTaskCount,
        DeletedResultCount = operation.DeletedResultCount,
        DeletedLogCount = operation.DeletedLogCount,
        DeletedFileCount = operation.DeletedFileCount,
        DeletedDanmakuFileCount = operation.DeletedDanmakuFileCount,
        Warnings = operation.GetWarnings(),
        ErrorMessage = operation.ErrorMessage,
        CancelRequestedAt = operation.CancelRequestedAt,
        CanCancel = operation.Status is CleanupOperationStatus.Queued or CleanupOperationStatus.Running
    };

    internal static string MapKind(CleanupOperationKind kind) =>
        kind switch
        {
            CleanupOperationKind.Conditional => CleanupOperationKinds.Conditional,
            CleanupOperationKind.Empty => CleanupOperationKinds.Empty,
            CleanupOperationKind.Retention => CleanupOperationKinds.Retention,
            _ => CleanupOperationKinds.Selected
        };

    internal static string MapStatus(CleanupOperationStatus status) =>
        status switch
        {
            CleanupOperationStatus.Running => CleanupOperationStatuses.Running,
            CleanupOperationStatus.Completed => CleanupOperationStatuses.Completed,
            CleanupOperationStatus.Failed => CleanupOperationStatuses.Failed,
            CleanupOperationStatus.Cancelled => CleanupOperationStatuses.Cancelled,
            _ => CleanupOperationStatuses.Queued
        };

    internal static CleanupVideoFileCondition ParseVideoFileCondition(string? value) =>
        value?.Trim() switch
        {
            var item when string.Equals(item, CleanupVideoFileConditions.AllMissing, StringComparison.OrdinalIgnoreCase) => CleanupVideoFileCondition.AllMissing,
            var item when string.Equals(item, CleanupVideoFileConditions.AllPresent, StringComparison.OrdinalIgnoreCase) => CleanupVideoFileCondition.AllPresent,
            _ => CleanupVideoFileCondition.Any
        };

    internal static IReadOnlySet<RecordTaskStatus> ParseTaskStatuses(IReadOnlyCollection<int>? values)
    {
        if (values is null || values.Count == 0)
        {
            return new HashSet<RecordTaskStatus>();
        }

        return values
            .Where(static value => Enum.IsDefined(typeof(RecordTaskStatus), value))
            .Select(static value => (RecordTaskStatus)value)
            .ToHashSet();
    }
}

internal sealed class SelectedCleanupOperationFilters
{
    public IReadOnlyList<Guid> SessionIds { get; init; } = [];
}

internal class ConditionalCleanupOperationFilters
{
    public string VideoFileCondition { get; init; } = CleanupVideoFileConditions.Any;

    public IReadOnlyList<int> TaskStatuses { get; init; } = [];
}

internal sealed class RetentionCleanupOperationFilters : ConditionalCleanupOperationFilters
{
    public int RetentionDays { get; init; } = 30;

    public bool RequireUploadSuccess { get; init; }
}

internal sealed class EmptyCleanupOperationFilters
{
}

internal sealed class CleanupTaskCandidate
{
    public Guid SessionId { get; init; }

    public RecordTaskStatus Status { get; init; }

    public string? ResultFilePath { get; init; }

    public string? OutputFilePath { get; init; }
}
