using LiveRecorder.Domain.Entities;

namespace LiveRecorder.Application.Abstractions.Recording;

public interface IRecordMediaService
{
    Task<RecordPreviewTicketGrant> CreatePreviewTicketAsync(Guid recordTaskId, CancellationToken cancellationToken = default);

    Task<RecordPreviewTicketGrant> CreatePreviewTicketForTaskAsync(RecordTask recordTask, CancellationToken cancellationToken = default) =>
        CreatePreviewTicketAsync(recordTask.Id, cancellationToken);

    Task<RecordMediaFile?> ResolvePreviewAsync(string ticket, CancellationToken cancellationToken = default);
}

public sealed record RecordPreviewTicketGrant(
    string Ticket,
    DateTimeOffset ExpiresAt);

public sealed record RecordMediaFile(
    Guid RecordTaskId,
    string FilePath,
    string ContentType);
