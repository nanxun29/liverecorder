using System.Net.WebSockets;
using System.Text;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Platforms.Bilibili.Danmaku;

public sealed class BilibiliDanmakuAdapter : ILiveDanmakuAdapter
{
    private readonly BilibiliHttpClient _bilibiliHttpClient;
    private readonly ILoggerFactory _loggerFactory;

    public BilibiliDanmakuAdapter(
        BilibiliHttpClient bilibiliHttpClient,
        ILoggerFactory loggerFactory)
    {
        _bilibiliHttpClient = bilibiliHttpClient;
        _loggerFactory = loggerFactory;
    }

    public LivePlatformType PlatformType => LivePlatformType.Bilibili;

    public bool CanHandle(LivePlatformType platformType) => platformType == LivePlatformType.Bilibili;

    public Task<ILiveDanmakuConnection> ConnectAsync(
        DanmakuConnectionContext context,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<ILiveDanmakuConnection>(
            new BilibiliDanmakuConnection(
                _bilibiliHttpClient,
                _loggerFactory.CreateLogger<BilibiliDanmakuConnection>(),
                context));
}

internal sealed class BilibiliDanmakuConnection : ILiveDanmakuConnection
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(95);
    private readonly BilibiliHttpClient _bilibiliHttpClient;
    private readonly ILogger<BilibiliDanmakuConnection> _logger;
    private readonly DanmakuConnectionContext _context;
    private readonly SemaphoreSlim _sendGate = new(1, 1);

    private ClientWebSocket? _socket;

    public BilibiliDanmakuConnection(
        BilibiliHttpClient bilibiliHttpClient,
        ILogger<BilibiliDanmakuConnection> logger,
        DanmakuConnectionContext context)
    {
        _bilibiliHttpClient = bilibiliHttpClient;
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
                var serverInfo = await _bilibiliHttpClient.GetDanmakuServerAsync(_context.RoomId, cancellationToken);
                socket = CreateSocket();
                _socket = socket;
                using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    connectCts.CancelAfter(ConnectTimeout);
                    await socket.ConnectAsync(serverInfo.Endpoint, connectCts.Token);
                }

                connectionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

                await SendPacketAsync(
                    socket,
                    BilibiliDanmakuProtocol.CreateAuthenticationPacket(
                        _context.RoomId,
                        serverInfo.Token,
                        serverInfo.Buvid3,
                        serverInfo.Uid),
                    connectionCts.Token);

                heartbeatTask = RunHeartbeatAsync(socket, connectionCts);

                _logger.LogInformation(
                    "Bilibili danmaku websocket connected for room {RoomId}. Endpoint={Endpoint}",
                    _context.RoomId,
                    serverInfo.Endpoint);

                backoff = TimeSpan.FromSeconds(1);
                await ReceiveLoopAsync(socket, onEvent, connectionCts.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Bilibili danmaku websocket failed for room {RoomId}. Retrying.", _context.RoomId);
            }
            finally
            {
                if (connectionCts is not null)
                {
                    connectionCts.Cancel();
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
                        _logger.LogDebug(ex, "Bilibili heartbeat loop ended with an error for room {RoomId}.", _context.RoomId);
                    }
                }

                await CloseSocketAsync(socket, cancellationToken);
                if (ReferenceEquals(_socket, socket))
                {
                    _socket = null;
                }

                connectionCts?.Dispose();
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

    private ClientWebSocket CreateSocket()
    {
        var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
        socket.Options.SetRequestHeader("Origin", BilibiliRequestDefaults.Origin);
        socket.Options.SetRequestHeader("Referer", $"{BilibiliRequestDefaults.RefererBase}{_context.RoomId}");
        socket.Options.SetRequestHeader("User-Agent", BilibiliRequestDefaults.UserAgent);
        socket.Options.Cookies = _bilibiliHttpClient.CreateCookieContainer();
        return socket;
    }

    private async Task ReceiveLoopAsync(
        ClientWebSocket socket,
        Func<DanmakuEvent, Task> onEvent,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested &&
               socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            var (messageType, payload) = await ReceiveMessageAsync(socket, cancellationToken);
            if (messageType == WebSocketMessageType.Close)
            {
                _logger.LogWarning("Bilibili danmaku websocket was closed by the remote endpoint for room {RoomId}.", _context.RoomId);
                return;
            }

            if (messageType == WebSocketMessageType.Text)
            {
                _logger.LogDebug(
                    "Bilibili danmaku websocket returned a text payload for room {RoomId}: {Payload}",
                    _context.RoomId,
                    Encoding.UTF8.GetString(payload));
                continue;
            }

            foreach (var danmakuEvent in BilibiliDanmakuProtocol.Parse(payload))
            {
                await onEvent(danmakuEvent);
            }
        }
    }

    private async Task RunHeartbeatAsync(ClientWebSocket socket, CancellationTokenSource connectionCts)
    {
        var cancellationToken = connectionCts.Token;
        var interval = TimeSpan.FromSeconds(30);
        try
        {
            while (!cancellationToken.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                await Task.Delay(interval, cancellationToken);
                if (cancellationToken.IsCancellationRequested || socket.State != WebSocketState.Open)
                {
                    break;
                }

                await SendPacketAsync(socket, BilibiliDanmakuProtocol.CreateHeartbeatPacket(), cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Bilibili danmaku heartbeat failed for room {RoomId}; forcing reconnect.", _context.RoomId);
            try { connectionCts.Cancel(); } catch { }
        }
    }

    private async Task SendPacketAsync(ClientWebSocket socket, byte[] payload, CancellationToken cancellationToken)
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
