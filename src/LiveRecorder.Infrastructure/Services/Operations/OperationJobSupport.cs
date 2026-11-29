using System.Text.Json;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Infrastructure.Services.Operations;

internal static class OperationJobSupport
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static OperationJobDto Map(OperationJob job) => new()
    {
        Id = job.Id,
        Kind = job.Kind,
        Status = MapStatus(job.Status),
        Stage = job.Stage,
        Message = job.Message,
        ProgressCurrent = job.ProgressCurrent,
        ProgressTotal = job.ProgressTotal,
        ProgressPercent = job.ProgressTotal > 0
            ? Math.Round(Math.Clamp(job.ProgressCurrent / job.ProgressTotal * 100d, 0d, 100d), 2)
            : null,
        ProgressUnit = job.ProgressUnit,
        Warnings = job.GetWarnings(),
        ErrorMessage = job.ErrorMessage,
        Result = ParseResult(job.ResultJson),
        ConcurrencyKey = job.ConcurrencyKey,
        CreatedAt = job.CreatedAt,
        StartedAt = job.StartedAt,
        CompletedAt = job.CompletedAt,
        CancelRequestedAt = job.CancelRequestedAt,
        CanCancel = job.Status is OperationJobStatus.Queued or OperationJobStatus.Running
    };

    internal static string MapStatus(OperationJobStatus status) =>
        status switch
        {
            OperationJobStatus.Running => OperationJobStatuses.Running,
            OperationJobStatus.Succeeded => OperationJobStatuses.Succeeded,
            OperationJobStatus.Failed => OperationJobStatuses.Failed,
            OperationJobStatus.Cancelled => OperationJobStatuses.Cancelled,
            _ => OperationJobStatuses.Queued
        };

    internal static string? SerializePayload(object? payload) =>
        payload is null ? null : JsonSerializer.Serialize(payload, JsonOptions);

    private static JsonElement? ParseResult(string? resultJson)
    {
        if (string.IsNullOrWhiteSpace(resultJson))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(resultJson);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
