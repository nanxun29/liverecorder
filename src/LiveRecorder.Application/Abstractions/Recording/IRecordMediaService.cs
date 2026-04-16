namespace LiveRecorder.Application.Abstractions.Recording;

public interface IRecordMediaService
{
    Task<RecordPreviewTicketGrant> CreatePreviewTicketAsync(Guid recordTaskId, CancellationToken cancellationToken = default);

    Task<RecordMediaFile?> ResolvePreviewAsync(string ticket, CancellationToken cancellationToken = default);
}

public sealed record RecordPreviewTicketGrant(
    string Ticket,
    DateTimeOffset ExpiresAt);

public sealed record RecordMediaFile(
    Guid RecordTaskId,
    string FilePath,
    string ContentType);
