using System.Text.Json;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Domain.Entities;

/// <summary>
/// Generic, cancellable background operation. Every long running action that used to run inside
/// a foreground HTTP request is enqueued as an <see cref="OperationJob"/> and executed by
/// <c>OperationJobBackgroundService</c>, so the client always gets an immediate handle it can
/// watch and cancel.
/// </summary>
public class OperationJob
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private OperationJob()
    {
    }

    public OperationJob(
        string kind,
        string? payloadJson,
        string? concurrencyKey,
        Guid? requestedByUserId,
        DateTimeOffset createdAt)
    {
        Id = Guid.NewGuid();
        Kind = string.IsNullOrWhiteSpace(kind) ? "unknown" : kind.Trim();
        Status = OperationJobStatus.Queued;
        PayloadJson = string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson;
        ConcurrencyKey = string.IsNullOrWhiteSpace(concurrencyKey) ? null : concurrencyKey.Trim();
        RequestedByUserId = requestedByUserId;
        CreatedAt = createdAt;
        WarningsJson = "[]";
    }

    public Guid Id { get; private set; }

    public string Kind { get; private set; } = string.Empty;

    public OperationJobStatus Status { get; private set; }

    public string PayloadJson { get; private set; } = "{}";

    public string? ResultJson { get; private set; }

    public string? ConcurrencyKey { get; private set; }

    public Guid? RequestedByUserId { get; private set; }

    public string? Stage { get; private set; }

    public string? Message { get; private set; }

    public double ProgressCurrent { get; private set; }

    public double ProgressTotal { get; private set; }

    public string? ProgressUnit { get; private set; }

    public string WarningsJson { get; private set; } = "[]";

    public string? ErrorMessage { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public DateTimeOffset? CancelRequestedAt { get; private set; }

    public bool IsTerminal => Status is OperationJobStatus.Succeeded or OperationJobStatus.Failed or OperationJobStatus.Cancelled;

    public void MarkRunning(DateTimeOffset startedAt)
    {
        Status = OperationJobStatus.Running;
        StartedAt = startedAt;
        CompletedAt = null;
        ErrorMessage = null;
    }

    public void ApplyProgress(
        double? progressCurrent,
        double? progressTotal,
        string? stage,
        string? message,
        string? progressUnit)
    {
        if (progressCurrent.HasValue)
        {
            ProgressCurrent = Math.Max(0, progressCurrent.Value);
        }

        if (progressTotal.HasValue)
        {
            ProgressTotal = Math.Max(0, progressTotal.Value);
        }

        if (ProgressTotal > 0 && ProgressCurrent > ProgressTotal)
        {
            ProgressCurrent = ProgressTotal;
        }

        if (!string.IsNullOrWhiteSpace(stage))
        {
            Stage = Truncate(stage, 128);
        }

        if (!string.IsNullOrWhiteSpace(message))
        {
            Message = Truncate(message, 512);
        }

        if (!string.IsNullOrWhiteSpace(progressUnit))
        {
            ProgressUnit = Truncate(progressUnit, 16);
        }
    }

    public void AppendWarnings(IReadOnlyCollection<string> warnings)
    {
        if (warnings.Count == 0)
        {
            return;
        }

        var merged = GetWarnings()
            .Concat(warnings.Where(static item => !string.IsNullOrWhiteSpace(item)).Select(static item => item.Trim()))
            .Distinct(StringComparer.Ordinal)
            .Take(50)
            .ToList();

        WarningsJson = JsonSerializer.Serialize(merged, JsonOptions);
    }

    public void SetResult(string? resultJson)
    {
        ResultJson = string.IsNullOrWhiteSpace(resultJson) ? null : resultJson;
    }

    public void MarkSucceeded(DateTimeOffset completedAt)
    {
        Status = OperationJobStatus.Succeeded;
        CompletedAt = completedAt;
        ErrorMessage = null;
        Message ??= "操作已完成。";
    }

    public void MarkFailed(string errorMessage, DateTimeOffset completedAt)
    {
        Status = OperationJobStatus.Failed;
        CompletedAt = completedAt;
        ErrorMessage = string.IsNullOrWhiteSpace(errorMessage) ? "操作失败。" : Truncate(errorMessage, 4096);
    }

    public void MarkCancelled(string? message, DateTimeOffset completedAt)
    {
        Status = OperationJobStatus.Cancelled;
        CompletedAt = completedAt;
        ErrorMessage = null;
        Message = string.IsNullOrWhiteSpace(message) ? "操作已取消。" : Truncate(message, 512);
    }

    public void RequestCancel(DateTimeOffset requestedAt)
    {
        if (IsTerminal)
        {
            return;
        }

        CancelRequestedAt ??= requestedAt;
    }

    public void Requeue(string warning)
    {
        Status = OperationJobStatus.Queued;
        StartedAt = null;
        CompletedAt = null;
        ErrorMessage = null;
        AppendWarnings([warning]);
    }

    public IReadOnlyList<string> GetWarnings()
    {
        if (string.IsNullOrWhiteSpace(WarningsJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(WarningsJson, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static string Truncate(string value, int maxLength)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
