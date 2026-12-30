using System.Security.Cryptography;
using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Domain.Enums;
using Microsoft.Extensions.Caching.Memory;

namespace LiveRecorder.Infrastructure.Services;

public sealed class RecordMediaService : IRecordMediaService
{
    private static readonly TimeSpan PreviewTicketLifetime = TimeSpan.FromMinutes(5);

    private readonly IMemoryCache _memoryCache;
    private readonly IRecordTaskRepository _recordTaskRepository;
    private readonly IRecordResultRepository _recordResultRepository;

    public RecordMediaService(
        IMemoryCache memoryCache,
        IRecordTaskRepository recordTaskRepository,
        IRecordResultRepository recordResultRepository)
    {
        _memoryCache = memoryCache;
        _recordTaskRepository = recordTaskRepository;
        _recordResultRepository = recordResultRepository;
    }

    public async Task<RecordPreviewTicketGrant> CreatePreviewTicketAsync(Guid recordTaskId, CancellationToken cancellationToken = default)
    {
        var recordTask = await _recordTaskRepository.GetByIdAsync(recordTaskId, cancellationToken)
            ?? throw new KeyNotFoundException("Recording task was not found.");
        var recordResult = recordTask.Result ?? await _recordResultRepository.GetByTaskIdAsync(recordTaskId, cancellationToken);
        return IssuePreviewTicket(recordTask, recordResult);
    }

    public async Task<RecordPreviewTicketGrant> CreatePreviewTicketForTaskAsync(
        LiveRecorder.Domain.Entities.RecordTask recordTask,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recordTask);
        var recordResult = recordTask.Result ?? await _recordResultRepository.GetByTaskIdAsync(recordTask.Id, cancellationToken);
        return IssuePreviewTicket(recordTask, recordResult);
    }

    private RecordPreviewTicketGrant IssuePreviewTicket(
        LiveRecorder.Domain.Entities.RecordTask recordTask,
        LiveRecorder.Domain.Entities.RecordResult? recordResult)
    {
        if (recordTask.Status is not (RecordTaskStatus.Completed or RecordTaskStatus.Stopped))
        {
            throw new InvalidOperationException("Preview is only available for finalized MP4 tasks.");
        }

        if (recordTask.OutputFormat != RecordOutputFormat.Mp4)
        {
            throw new NotSupportedException("Only MP4 recordings are supported for preview.");
        }

        var filePath = recordResult?.FilePath ?? recordTask.OutputFilePath;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new InvalidOperationException("Preview file path is missing.");
        }

        var absoluteFilePath = Path.IsPathRooted(filePath)
            ? filePath
            : Path.GetFullPath(filePath, AppContext.BaseDirectory);

        if (Directory.Exists(absoluteFilePath))
        {
            throw new NotSupportedException("Segmented recordings are not supported for preview.");
        }

        if (!absoluteFilePath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException("Only MP4 recordings are supported for preview.");
        }

        if (!File.Exists(absoluteFilePath))
        {
            throw new InvalidOperationException("Preview file does not exist on disk.");
        }

        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var expiresAt = DateTimeOffset.UtcNow.Add(PreviewTicketLifetime);

        _memoryCache.Set(
            GetCacheKey(ticket),
            new PreviewTicketPayload(recordTask.Id, absoluteFilePath, "video/mp4"),
            expiresAt);

        return new RecordPreviewTicketGrant(ticket, expiresAt);
    }

    public Task<RecordMediaFile?> ResolvePreviewAsync(string ticket, CancellationToken cancellationToken = default)
    {
        if (!_memoryCache.TryGetValue(GetCacheKey(ticket), out PreviewTicketPayload? payload) || payload is null)
        {
            return Task.FromResult<RecordMediaFile?>(null);
        }

        if (!File.Exists(payload.FilePath))
        {
            _memoryCache.Remove(GetCacheKey(ticket));
            return Task.FromResult<RecordMediaFile?>(null);
        }

        return Task.FromResult<RecordMediaFile?>(
            new RecordMediaFile(payload.RecordTaskId, payload.FilePath, payload.ContentType));
    }

    private static string GetCacheKey(string ticket) => $"record-preview:{ticket}";

    private sealed record PreviewTicketPayload(
        Guid RecordTaskId,
        string FilePath,
        string ContentType);
}
