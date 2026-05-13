using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Abstractions.Platforms;

public interface ILiveDanmakuAdapter
{
    LivePlatformType PlatformType { get; }

    bool CanHandle(LivePlatformType platformType);

    Task<ILiveDanmakuConnection> ConnectAsync(DanmakuConnectionContext context, CancellationToken cancellationToken = default);
}

public interface ILiveDanmakuAdapterFactory
{
    ILiveDanmakuAdapter GetByPlatform(LivePlatformType platformType);

    ILiveDanmakuAdapter? TryGetByPlatform(LivePlatformType platformType);
}

public interface ILiveDanmakuConnection : IAsyncDisposable
{
    Task StartAsync(Func<DanmakuEvent, Task> onEvent, CancellationToken cancellationToken = default);
}

public sealed record DanmakuConnectionContext(
    Guid LiveRoomId,
    Guid RecordSessionId,
    LivePlatformType PlatformType,
    string RoomId,
    string? AnchorName,
    string? Title,
    string? SourceUrl,
    int MinPollIntervalMilliseconds = 1000,
    int RetryDelayMaxSeconds = 15);

public sealed record DanmakuEvent(
    string Type,
    string? User,
    string? UserId,
    string? Content,
    DateTimeOffset OccurredAt,
    string RawPayload,
    IReadOnlyDictionary<string, string>? Extra = null);
