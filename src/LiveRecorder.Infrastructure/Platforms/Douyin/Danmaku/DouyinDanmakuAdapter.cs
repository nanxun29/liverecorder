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
            CancellationTokenSource? heartbeatCancellation = null;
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

                try
                {
                    var request = await _douyinHttpClient.GetDanmakuWebSocketRequestAsync(bootstrap, cancellationToken);
                    socket = CreateSocket(request);
                    _socket = socket;
                    await socket.ConnectAsync(request.Uri, cancellationToken);

                    _logger.LogInformation(
                        "Douyin danmaku websocket connected for room {WebRoomId}. Endpoint={Endpoint}",
                        _context.RoomId,
                        request.Uri);

                    heartbeatCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    heartbeatTask = RunHeartbeatAsync(socket, request.HeartbeatInterval, heartbeatCancellation.Token);

                    backoff = TimeSpan.FromSeconds(1);
                    await ReceiveLoopAsync(socket, bootstrap, onEvent, cancellationToken);

                    if (!cancellationToken.IsCancellationRequested)
                    {
                        _logger.LogWarning(
                            "Douyin danmaku websocket ended unexpectedly for room {RoomId}. Falling back to HTTP polling.",
                            _context.RoomId);
                        await RunPollingLoopAsync(bootstrap, onEvent, cancellationToken);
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
                if (heartbeatCancellation is not null)
                {
                    heartbeatCancellation.Cancel();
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

                await CloseSocketAsync(socket, cancellationToken);
                if (ReferenceEquals(_socket, socket))
                {
                    _socket = null;
                }

                heartbeatCancellation?.Dispose();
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

    private ClientWebSocket CreateSocket(DouyinDanmakuWebSocketRequest request)
    {
        var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = Timeout.InfiniteTimeSpan;
        socket.Options.SetRequestHeader("Origin", "https://live.douyin.com");
        socket.Options.SetRequestHeader("User-Agent", request.UserAgent);
        socket.Options.SetRequestHeader("Referer", request.Referer);

        var cookies = BuildCookieContainer(request.CookieHeader);
        if (cookies.Count > 0)
        {
            socket.Options.Cookies = cookies;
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

    private async Task RunHeartbeatAsync(ClientWebSocket socket, TimeSpan heartbeatInterval, CancellationToken cancellationToken)
    {
        var effectiveInterval = heartbeatInterval <= TimeSpan.Zero
            ? TimeSpan.FromSeconds(10)
            : heartbeatInterval < TimeSpan.FromSeconds(10)
                ? TimeSpan.FromSeconds(10)
                : heartbeatInterval;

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

        while (true)
        {
            var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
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

    private static CookieContainer BuildCookieContainer(string? cookieHeader)
    {
        var container = new CookieContainer();
        if (string.IsNullOrWhiteSpace(cookieHeader))
        {
            return container;
        }

        foreach (var segment in cookieHeader.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separatorIndex = segment.IndexOf('=');
            if (separatorIndex <= 0)
            {
                continue;
            }

            var name = segment[..separatorIndex].Trim();
            var value = segment[(separatorIndex + 1)..].Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            container.Add(new Cookie(name, value, "/", ".douyin.com"));
        }

        return container;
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
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "disposed", cancellationToken);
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
