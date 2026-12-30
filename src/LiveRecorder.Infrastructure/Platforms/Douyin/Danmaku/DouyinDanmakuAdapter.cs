using System.Net;
using System.Net.WebSockets;
using System.Text;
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
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(90);
    private readonly DouyinHttpClient _douyinHttpClient;
    private readonly ILogger<DouyinDanmakuConnection> _logger;
    private readonly DanmakuConnectionContext _context;
    private readonly SemaphoreSlim _sendGate = new(1, 1);

    private ClientWebSocket? _socket;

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

        var backoff = TimeSpan.FromSeconds(1);
        var maxBackoff = TimeSpan.FromSeconds(Math.Max(1, _context.RetryDelayMaxSeconds));

        while (!cancellationToken.IsCancellationRequested)
        {
            ClientWebSocket? socket = null;
            CancellationTokenSource? connectionCts = null;
            Task? heartbeatTask = null;

            try
            {
                var bootstrap = await _douyinHttpClient.GetDanmakuBootstrapAsync(_context.RoomId, cancellationToken);

                _logger.LogInformation(
                    "Douyin danmaku bootstrap resolved web room {WebRoomId} to im room {DanmakuRoomId}. UserUniqueId={UserUniqueId}; PushServer={PushServer}; InitialEvents={InitialEvents}",
                    _context.RoomId,
                    bootstrap.DanmakuRoomId,
                    bootstrap.UserUniqueId,
                    bootstrap.PushServer ?? "(bootstrap-pending)",
                    bootstrap.InitialEvents.Count);

                foreach (var danmakuEvent in bootstrap.InitialEvents)
                {
                    await onEvent(danmakuEvent);
                }

                var shouldFallbackToPolling = false;
                try
                {
                    var request = await _douyinHttpClient.GetDanmakuWebSocketRequestAsync(bootstrap, cancellationToken);
                    socket = CreateSocket(request);
                    _socket = socket;
                    using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                    {
                        connectCts.CancelAfter(ConnectTimeout);
                        await socket.ConnectAsync(request.Uri, connectCts.Token);
                    }

                    _logger.LogInformation(
                        "Douyin danmaku websocket connected for room {WebRoomId}. Endpoint={Endpoint}",
                        _context.RoomId,
                        request.Uri);

                    connectionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    heartbeatTask = RunHeartbeatAsync(socket, request.HeartbeatInterval, connectionCts);

                    backoff = TimeSpan.FromSeconds(1);
                    await ReceiveLoopAsync(socket, bootstrap, onEvent, connectionCts.Token);

                    if (!cancellationToken.IsCancellationRequested)
                    {
                        _logger.LogWarning(
                            "Douyin danmaku websocket ended unexpectedly for room {RoomId}. Falling back to HTTP polling.",
                            _context.RoomId);
                        shouldFallbackToPolling = true;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Douyin danmaku websocket startup failed for room {RoomId}. Falling back to HTTP polling.",
                        _context.RoomId);
                    shouldFallbackToPolling = true;
                }
                finally
                {
                    await TeardownSocketAsync(socket, connectionCts, heartbeatTask);
                    socket = null;
                    connectionCts = null;
                    heartbeatTask = null;
                }

                if (shouldFallbackToPolling && !cancellationToken.IsCancellationRequested)
                {
                    await RunPollingLoopAsync(bootstrap, onEvent, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Douyin danmaku websocket failed for room {RoomId}. Retrying.", _context.RoomId);
            }
            finally
            {
                await TeardownSocketAsync(socket, connectionCts, heartbeatTask);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            await Task.Delay(backoff, cancellationToken);
            backoff = TimeSpan.FromSeconds(Math.Min(maxBackoff.TotalSeconds, backoff.TotalSeconds * 2));
        }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseSocketAsync(_socket, CancellationToken.None);
        _socket = null;
        _sendGate.Dispose();
    }

    private async Task TeardownSocketAsync(
        ClientWebSocket? socket,
        CancellationTokenSource? connectionCts,
        Task? heartbeatTask)
    {
        if (connectionCts is not null)
        {
            try { connectionCts.Cancel(); } catch { }
        }

        if (heartbeatTask is not null)
        {
            try
            {
                await heartbeatTask;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Douyin danmaku heartbeat loop ended with an error for room {RoomId}.", _context.RoomId);
            }
        }

        await CloseSocketAsync(socket, CancellationToken.None);
        if (ReferenceEquals(_socket, socket))
        {
            _socket = null;
        }

        connectionCts?.Dispose();
    }

    private ClientWebSocket CreateSocket(DouyinDanmakuWebSocketRequest request)
    {
        var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
        socket.Options.SetRequestHeader("Origin", "https://live.douyin.com");
        socket.Options.SetRequestHeader("User-Agent", request.UserAgent);
        socket.Options.SetRequestHeader("Referer", request.Referer);

        if (!string.IsNullOrWhiteSpace(request.CookieHeader))
        {
            socket.Options.SetRequestHeader("Cookie", request.CookieHeader.Trim());
        }

        return socket;
    }

    private async Task ReceiveLoopAsync(
        ClientWebSocket socket,
        DouyinDanmakuBootstrap bootstrap,
        Func<DanmakuEvent, Task> onEvent,
        CancellationToken cancellationToken)
    {
        string? cursor = bootstrap.Cursor;
        string? internalExt = bootstrap.InternalExt;

        while (!cancellationToken.IsCancellationRequested &&
               socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            var (messageType, payload) = await ReceiveMessageAsync(socket, cancellationToken);
            if (messageType == WebSocketMessageType.Close)
            {
                _logger.LogWarning(
                    "Douyin danmaku websocket closed by remote endpoint for room {RoomId}. State={State}",
                    _context.RoomId,
                    socket.State);
                return;
            }

            if (messageType == WebSocketMessageType.Text)
            {
                _logger.LogDebug(
                    "Douyin danmaku websocket returned text payload for room {RoomId}: {Payload}",
                    _context.RoomId,
                    Encoding.UTF8.GetString(payload));
                continue;
            }

            var envelope = DouyinDanmakuProtocol.Parse(payload);
            if (!string.IsNullOrWhiteSpace(envelope.Cursor))
            {
                cursor = envelope.Cursor;
            }

            if (!string.IsNullOrWhiteSpace(envelope.InternalExt))
            {
                internalExt = envelope.InternalExt;
            }

            if (envelope.NeedAck)
            {
                await SendFrameAsync(
                    socket,
                    DouyinDanmakuProtocol.CreateAckFrame(internalExt, envelope.LogId),
                    cancellationToken);
            }

            foreach (var danmakuEvent in envelope.Events)
            {
                await onEvent(danmakuEvent);
            }

            if (envelope.Events.Count == 0 &&
                string.Equals(envelope.PayloadType, "msg", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogDebug(
                    "Douyin danmaku websocket received an empty message frame for room {RoomId}. CursorPresent={HasCursor}; InternalExtPresent={HasInternalExt}",
                    _context.RoomId,
                    !string.IsNullOrWhiteSpace(cursor),
                    !string.IsNullOrWhiteSpace(internalExt));
            }
        }
    }

    private async Task RunPollingLoopAsync(
        DouyinDanmakuBootstrap bootstrap,
        Func<DanmakuEvent, Task> onEvent,
        CancellationToken cancellationToken)
    {
        var danmakuRoomId = bootstrap.DanmakuRoomId;
        var cursor = bootstrap.Cursor ?? string.Empty;
        var internalExt = bootstrap.InternalExt ?? string.Empty;
        var userUniqueId = bootstrap.UserUniqueId ?? throw new InvalidOperationException("Douyin danmaku polling fallback requires a resolved user unique id.");
        var backoff = TimeSpan.FromSeconds(1);
        var minPollInterval = TimeSpan.FromMilliseconds(Math.Max(100, _context.MinPollIntervalMilliseconds));
        var maxBackoff = TimeSpan.FromSeconds(Math.Max(1, _context.RetryDelayMaxSeconds));
        var consecutiveEmptyPolls = 0;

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

                if (!string.IsNullOrWhiteSpace(envelope.Cursor))
                {
                    cursor = envelope.Cursor;
                }

                if (!string.IsNullOrWhiteSpace(envelope.InternalExt))
                {
                    internalExt = envelope.InternalExt;
                }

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
                                "Douyin danmaku polling refreshed im room id from {OldDanmakuRoomId} to {NewDanmakuRoomId} for web room {WebRoomId}.",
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

                        if (!string.IsNullOrWhiteSpace(refreshedBootstrap.UserUniqueId))
                        {
                            userUniqueId = refreshedBootstrap.UserUniqueId;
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
                _logger.LogWarning(ex, "Douyin danmaku polling fallback failed for room {RoomId}. Retrying.", _context.RoomId);
                await Task.Delay(backoff, cancellationToken);
                backoff = TimeSpan.FromSeconds(Math.Min(maxBackoff.TotalSeconds, backoff.TotalSeconds * 2));
            }
        }
    }

    private async Task RunHeartbeatAsync(
        ClientWebSocket socket,
        TimeSpan heartbeatInterval,
        CancellationTokenSource connectionCts)
    {
        var cancellationToken = connectionCts.Token;
        var effectiveInterval = heartbeatInterval <= TimeSpan.Zero
            ? TimeSpan.FromSeconds(10)
            : heartbeatInterval < TimeSpan.FromSeconds(10)
                ? TimeSpan.FromSeconds(10)
                : heartbeatInterval;

        try
        {
            while (!cancellationToken.IsCancellationRequested &&
                   socket.State == WebSocketState.Open)
            {
                await Task.Delay(effectiveInterval, cancellationToken);
                if (cancellationToken.IsCancellationRequested || socket.State != WebSocketState.Open)
                {
                    break;
                }

                await SendFrameAsync(socket, DouyinDanmakuProtocol.CreateHeartbeatFrame(), cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Douyin danmaku heartbeat failed for room {RoomId}; forcing reconnect.", _context.RoomId);
            try { connectionCts.Cancel(); } catch { }
        }
    }

    private async Task SendFrameAsync(ClientWebSocket socket, byte[] payload, CancellationToken cancellationToken)
    {
        await _sendGate.WaitAsync(cancellationToken);
        try
        {
            if (socket.State != WebSocketState.Open)
            {
                return;
            }

            await socket.SendAsync(
                new ArraySegment<byte>(payload),
                WebSocketMessageType.Binary,
                true,
                cancellationToken);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    private static async Task<(WebSocketMessageType MessageType, byte[] Payload)> ReceiveMessageAsync(
        ClientWebSocket socket,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        using var output = new MemoryStream();
        using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        receiveCts.CancelAfter(ReceiveTimeout);

        while (true)
        {
            var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), receiveCts.Token);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return (WebSocketMessageType.Close, Array.Empty<byte>());
            }

            if (result.Count > 0)
            {
                output.Write(buffer, 0, result.Count);
            }

            if (result.EndOfMessage)
            {
                return (result.MessageType, output.ToArray());
            }
        }
    }

    private static async Task CloseSocketAsync(ClientWebSocket? socket, CancellationToken cancellationToken)
    {
        if (socket is null)
        {
            return;
        }

        try
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var closeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                closeCts.CancelAfter(TimeSpan.FromSeconds(5));
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "disposed", closeCts.Token);
            }
        }
        catch
        {
        }
        finally
        {
            socket.Dispose();
        }
    }
}
