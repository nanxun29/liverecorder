using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Platforms.Douyin.Danmaku;

public sealed class DouyinDanmakuAdapter : ILiveDanmakuAdapter
{
    private readonly DouyinHttpClient _douyinHttpClient;
    private readonly ILoggerFactory _loggerFactory;

    public DouyinDanmakuAdapter(
        DouyinHttpClient douyinHttpClient,
        ILoggerFactory loggerFactory)
    {
        _douyinHttpClient = douyinHttpClient;
        _loggerFactory = loggerFactory;
    }

    public LivePlatformType PlatformType => LivePlatformType.Douyin;

    public bool CanHandle(LivePlatformType platformType) => platformType == LivePlatformType.Douyin;

    public Task<ILiveDanmakuConnection> ConnectAsync(DanmakuConnectionContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult<ILiveDanmakuConnection>(new DouyinDanmakuConnection(_douyinHttpClient, _loggerFactory.CreateLogger<DouyinDanmakuConnection>(), context));
}

internal sealed class DouyinDanmakuConnection : ILiveDanmakuConnection
{
    private readonly DouyinHttpClient _douyinHttpClient;
    private readonly ILogger<DouyinDanmakuConnection> _logger;
    private readonly DanmakuConnectionContext _context;

    public DouyinDanmakuConnection(
        DouyinHttpClient douyinHttpClient,
        ILogger<DouyinDanmakuConnection> logger,
        DanmakuConnectionContext context)
    {
        _douyinHttpClient = douyinHttpClient;
        _logger = logger;
        _context = context;
    }

    public async Task StartAsync(Func<DanmakuEvent, Task> onEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onEvent);

        var bootstrap = await _douyinHttpClient.GetDanmakuBootstrapAsync(_context.RoomId, cancellationToken);
        var danmakuRoomId = bootstrap.DanmakuRoomId;
        var cursor = bootstrap.Cursor ?? string.Empty;
        var internalExt = bootstrap.InternalExt ?? string.Empty;
        var userUniqueId = bootstrap.UserUniqueId ?? throw new InvalidOperationException("Douyin danmaku bootstrap did not provide a user unique id.");
        var backoff = TimeSpan.FromSeconds(1);
        var minPollInterval = TimeSpan.FromMilliseconds(Math.Max(100, _context.MinPollIntervalMilliseconds));
        var maxBackoff = TimeSpan.FromSeconds(Math.Max(1, _context.RetryDelayMaxSeconds));
        var consecutiveEmptyPolls = 0;

        _logger.LogInformation(
            "Douyin danmaku bootstrap resolved web room {WebRoomId} to im room {DanmakuRoomId}. CursorPresent={HasCursor}; InternalExtPresent={HasInternalExt}; UserUniqueId={UserUniqueId}",
            _context.RoomId,
            danmakuRoomId,
            !string.IsNullOrWhiteSpace(cursor),
            !string.IsNullOrWhiteSpace(internalExt),
            userUniqueId);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var bytes = await _douyinHttpClient.GetLiveImAsync(
                    danmakuRoomId,
                    userUniqueId,
                    cursor,
                    internalExt,
                    cancellationToken);
                var envelope = DouyinDanmakuProtocol.Parse(bytes);

                cursor = envelope.Cursor ?? cursor;
                internalExt = envelope.InternalExt ?? internalExt;

                foreach (var danmakuEvent in envelope.Events)
                {
                    await onEvent(danmakuEvent);
                }

                if (envelope.Events.Count == 0)
                {
                    consecutiveEmptyPolls++;
                    if (consecutiveEmptyPolls == 1 || consecutiveEmptyPolls % 30 == 0)
                    {
                        _logger.LogWarning(
                            "Douyin danmaku polling returned no events for web room {WebRoomId}. ImRoomId={DanmakuRoomId}; EmptyPolls={EmptyPolls}; CursorPresent={HasCursor}; InternalExtPresent={HasInternalExt}",
                            _context.RoomId,
                            danmakuRoomId,
                            consecutiveEmptyPolls,
                            !string.IsNullOrWhiteSpace(cursor),
                            !string.IsNullOrWhiteSpace(internalExt));
                    }

                    if (consecutiveEmptyPolls % 30 == 0)
                    {
                        var refreshedBootstrap = await _douyinHttpClient.GetDanmakuBootstrapAsync(_context.RoomId, cancellationToken);
                        if (!string.Equals(refreshedBootstrap.DanmakuRoomId, danmakuRoomId, StringComparison.Ordinal))
                        {
                            _logger.LogInformation(
                                "Douyin danmaku bootstrap refreshed im room id from {OldDanmakuRoomId} to {NewDanmakuRoomId} for web room {WebRoomId}.",
                                danmakuRoomId,
                                refreshedBootstrap.DanmakuRoomId,
                                _context.RoomId);
                            danmakuRoomId = refreshedBootstrap.DanmakuRoomId;
                        }

                        if (!string.IsNullOrWhiteSpace(refreshedBootstrap.Cursor))
                        {
                            cursor = refreshedBootstrap.Cursor;
                        }

                        if (!string.IsNullOrWhiteSpace(refreshedBootstrap.InternalExt))
                        {
                            internalExt = refreshedBootstrap.InternalExt;
                        }
                    }
                }
                else
                {
                    consecutiveEmptyPolls = 0;
                }

                backoff = TimeSpan.FromSeconds(1);
                var pollDelay = envelope.PollInterval < minPollInterval ? minPollInterval : envelope.PollInterval;
                await Task.Delay(pollDelay, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Douyin danmaku polling failed for room {RoomId}. Retrying.", _context.RoomId);
                await Task.Delay(backoff, cancellationToken);
                backoff = TimeSpan.FromSeconds(Math.Min(maxBackoff.TotalSeconds, backoff.TotalSeconds * 2));
            }
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
