using System.Net;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Platforms.Douyin.Danmaku;
using LiveRecorder.Infrastructure.Platforms.Douyin.Signing;
using LiveRecorder.Infrastructure.Services;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Platforms.Douyin;

public sealed class DouyinHttpClient
{
    private const int MaxAttempts = 3;
    private const int MsTokenLength = 184;
    private static readonly Regex PaceStateRegex = new(
        "<script\\snonce=\"\\S+?\"\\s>self\\.__pace_f\\.push\\(\\[1,\"[a-z]?:\\[\\\\\"\\$\\\\\",\\\\\"\\$L\\d+\\\\\",null,(?<state>[\\s\\S]+?state[\\s\\S]+?)\\]\\\\n\"\\]\\)</script>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex EscapedQuoteRegex = new(
        "\\\\{1,7}\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex HtmlRoomIdRegex = new(
        "\"roomId\":\"(?<id>\\d{8,})\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlRoomIdNewRegex = new(
        "\"roomStore\":{[\\s\\S]*?\"roomInfo\":{[\\s\\S]*?\"roomId\":\"(?<id>\\d{8,})\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlUserUniqueIdRegex = new(
        "\"userStore\":{[\\s\\S]*?\"odin\":{[\\s\\S]*?\"user_unique_id\":\"(?<id>\\d{8,})\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlStateRoomIdRegex = new(
        "{\"state\":{[\\s\\S]*?\"roomStore\":{[\\s\\S]*?\"roomInfo\":{[\\s\\S]*?\"roomId\":\"(?<id>[0-9]+?)\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlStateUniqueIdRegex = new(
        "{\"state\":{[\\s\\S]*?\"userStore\":{[\\s\\S]*?\"odin\":{[\\s\\S]*?\"user_unique_id\":\"(?<id>[0-9]+?)\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex GenericRoomIdFieldRegex = new(
        "\"(?:roomId|room_id|id_str|id)\":\"(?<id>\\d{8,})\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex GenericUserUniqueIdFieldRegex = new(
        "\"(?:user_unique_id|userUniqueId|uniqueId)\":\"(?<id>\\d{8,})\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlTitleRegex = new(
        "\"roomStore\":{[\\s\\S]*?\"roomInfo\":{[\\s\\S]*?\"room\":{[\\s\\S]*?\"title\":\"(?<title>[\\s\\S]*?)\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlAnchorRegex = new(
        "\"roomStore\":{[\\s\\S]*?\"roomInfo\":{[\\s\\S]*?\"anchor\":{[\\s\\S]*?\"nickname\":\"(?<nickname>[\\s\\S]*?)\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlStatusRegex = new(
        "\"roomStore\":{[\\s\\S]*?\"roomInfo\":{[\\s\\S]*?\"room\":{[\\s\\S]*?\"status\":\"?(?<status>\\d+)\"?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly PlatformHttpClientFactory _platformHttpClientFactory;
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly DouyinXBogusSigner _xBogusSigner;
    private readonly DouyinLiveWsSignatureSigner _liveWsSignatureSigner;
    private readonly ILogger<DouyinHttpClient> _logger;

    public DouyinHttpClient(
        PlatformHttpClientFactory platformHttpClientFactory,
        IServiceScopeFactory serviceScopeFactory,
        DouyinXBogusSigner xBogusSigner,
        DouyinLiveWsSignatureSigner liveWsSignatureSigner,
        ILogger<DouyinHttpClient> logger)
    {
        _platformHttpClientFactory = platformHttpClientFactory;
        _serviceScopeFactory = serviceScopeFactory;
        _xBogusSigner = xBogusSigner;
        _liveWsSignatureSigner = liveWsSignatureSigner;
        _logger = logger;
    }

    public async Task<(Uri? FinalUri, string Body)> ResolvePageAsync(string input, CancellationToken cancellationToken = default)
    {
        var settings = await GetSystemSettingsAsync(cancellationToken);
        var cookieHeader = await BuildCookieHeaderAsync(settings, cancellationToken);
        using var response = await SendWithRetryAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, input);
                ApplyHtmlPageHeaders(request, settings, refererRoomId: null);

                if (!string.IsNullOrWhiteSpace(cookieHeader))
                {
                    request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
                }

                return request;
            },
            HttpCompletionOption.ResponseContentRead,
            cancellationToken);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return (response.RequestMessage?.RequestUri, body);
    }

    public async Task<JsonDocument> GetRoomEnterAsync(string roomId, CancellationToken cancellationToken = default)
    {
        var settings = await GetSystemSettingsAsync(cancellationToken);
        var cookieHeader = await BuildCookieHeaderAsync(settings, cancellationToken);
        using var response = await SendWithRetryAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, BuildRoomEnterUri(roomId));
                ApplyDefaultHeaders(request, settings, roomId);

                if (!string.IsNullOrWhiteSpace(cookieHeader))
                {
                    request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
                }

                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
    }

    public static int? TryExtractLiveStatusIntFromHtml(string? html)
    {
        var normalized = TryExtractNormalizedStatePayload(html);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        normalized = EscapedQuoteRegex.Replace(normalized, "\"");

        var match = HtmlStatusRegex.Match(normalized);
        if (match.Success && int.TryParse(match.Groups["status"].Value, out var status))
        {
            return status;
        }

        return null;
    }

    public async Task<StreamInputHeaders> GetStreamInputHeadersAsync(string roomId, CancellationToken cancellationToken = default)
    {
        var settings = await GetSystemSettingsAsync(cancellationToken);
        var cookieHeader = await BuildCookieHeaderAsync(settings, cancellationToken);
        var additionalHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Origin"] = "https://live.douyin.com"
        };

        return new StreamInputHeaders(
            settings.DouyinUserAgent,
            string.IsNullOrWhiteSpace(roomId) ? settings.DouyinReferer : $"https://live.douyin.com/{roomId}",
            string.IsNullOrWhiteSpace(cookieHeader) ? null : cookieHeader,
            additionalHeaders);
    }

    public async Task<byte[]> GetLiveImAsync(
        string roomId,
        string userUniqueId,
        string? cursor,
        string? internalExt,
        CancellationToken cancellationToken = default)
    {
        var settings = await GetSystemSettingsAsync(cancellationToken);
        var cookieHeader = await BuildLiveImCookieHeaderAsync(settings, roomId, cancellationToken);
        var requestUri = await BuildSignedLiveImUriAsync(
            roomId,
            userUniqueId,
            cursor,
            internalExt,
            settings.DouyinUserAgent,
            cancellationToken);
        using var response = await SendWithRetryAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
                ApplyLiveImHeaders(request, settings, roomId);
                request.Headers.Accept.ParseAdd("application/protobuf, application/octet-stream, */*");

                if (!string.IsNullOrWhiteSpace(cookieHeader))
                {
                    request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
                }

                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        if (body.Length == 0)
        {
            throw new InvalidOperationException($"Douyin live im returned an empty body for room {roomId}.");
        }

        return body;
    }

    public async Task<DouyinDanmakuBootstrap> GetDanmakuBootstrapAsync(
        string webRoomId,
        CancellationToken cancellationToken = default)
    {
        var pageHtml = await ResolveDanmakuPageHtmlAsync(webRoomId, cancellationToken);
        using var document = await GetRoomEnterAsync(webRoomId, cancellationToken);
        var root = document.RootElement;
        var room = GetRoomNode(root);
        var pageInfo = TryParseLivePageInfo(pageHtml);
        if (pageInfo is null)
        {
            _logger.LogWarning(
                "Douyin live page parsing did not resolve internal room identifiers for web room {WebRoomId}. Falling back to secondary candidate extraction.",
                webRoomId);
        }

        var fallbackLivePageInfo = TryExtractAnchorAndTitleFromHtml(pageHtml);
        var anchor = pageInfo?.Anchor ?? fallbackLivePageInfo.Anchor;
        var title = pageInfo?.Title ?? fallbackLivePageInfo.Title;

        var roomCandidates = new List<string>();
        var userUniqueIdCandidates = new List<string>();

        AddCandidate(roomCandidates, pageInfo?.RoomId);
        AddCandidates(roomCandidates, BuildDanmakuRoomIdCandidates(webRoomId, root, room, pageHtml));
        AddCandidate(userUniqueIdCandidates, pageInfo?.UserUniqueId);
        AddCandidates(userUniqueIdCandidates, BuildUserUniqueIdCandidates(root, room, pageHtml));

        if (roomCandidates.Count == 0)
        {
            roomCandidates.Add(webRoomId);
        }

        if (userUniqueIdCandidates.Count == 0)
        {
            userUniqueIdCandidates.Add(CreateAnonymousUserUniqueId());
        }

        var selectedRoomId = roomCandidates[0];
        var selectedUserUniqueId = userUniqueIdCandidates[0];
        string? cursor = null;
        string? internalExt = null;
        string? pushServer = null;
        TimeSpan heartbeatInterval = TimeSpan.Zero;
        IReadOnlyList<DanmakuEvent> initialEvents = [];
        var bestScore = int.MinValue;
        Exception? lastWarmupException = null;

        foreach (var roomCandidate in roomCandidates.Take(4))
        {
            foreach (var userUniqueIdCandidate in userUniqueIdCandidates.Take(4))
            {
                try
                {
                    var initialPayload = await GetLiveImAsync(
                        roomCandidate,
                        userUniqueIdCandidate,
                        cursor: null,
                        internalExt: null,
                        cancellationToken: cancellationToken);
                    var envelope = DouyinDanmakuProtocol.Parse(initialPayload);
                    var score = ScoreBootstrapEnvelope(envelope, roomCandidate, userUniqueIdCandidate, webRoomId);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        selectedRoomId = roomCandidate;
                        selectedUserUniqueId = userUniqueIdCandidate;
                        cursor = NormalizeOptional(envelope.Cursor);
                        internalExt = NormalizeOptional(envelope.InternalExt);
                        pushServer = NormalizeOptional(envelope.PushServer);
                        heartbeatInterval = envelope.HeartbeatDuration;
                        initialEvents = envelope.Events;
                    }

                    if (ShouldAcceptBootstrapEnvelope(envelope, roomCandidate, webRoomId))
                    {
                        goto BootstrapResolved;
                    }
                }
                catch (Exception ex)
                {
                    lastWarmupException = ex;
                }
            }
        }

BootstrapResolved:
        if (bestScore == int.MinValue && lastWarmupException is not null)
        {
            _logger.LogDebug(lastWarmupException, "Douyin danmaku bootstrap warm-up failed for room {WebRoomId}.", webRoomId);
        }

        return new DouyinDanmakuBootstrap(
            webRoomId,
            selectedRoomId,
            cursor,
            internalExt,
            selectedUserUniqueId,
            anchor,
            title,
            pushServer,
            heartbeatInterval,
            initialEvents);
    }

    public async Task<DouyinDanmakuWebSocketRequest> GetDanmakuWebSocketRequestAsync(
        DouyinDanmakuBootstrap bootstrap,
        CancellationToken cancellationToken = default)
    {
        var userUniqueId = NormalizeOptional(bootstrap.UserUniqueId);
        if (string.IsNullOrWhiteSpace(userUniqueId))
        {
            throw new InvalidOperationException("Douyin danmaku bootstrap did not resolve a user unique id for websocket connection.");
        }

        var settings = await GetSystemSettingsAsync(cancellationToken);
        var cookieHeader = await BuildLiveImCookieHeaderAsync(settings, bootstrap.WebRoomId, cancellationToken);
        var signature = await _liveWsSignatureSigner.SignAsync(bootstrap.DanmakuRoomId, userUniqueId, cancellationToken);
        var requestUri = BuildDanmakuWebSocketUri(
            bootstrap,
            signature,
            settings.DouyinUserAgent);
        var referer = string.IsNullOrWhiteSpace(bootstrap.WebRoomId)
            ? settings.DouyinReferer
            : $"https://live.douyin.com/{bootstrap.WebRoomId}";

        return new DouyinDanmakuWebSocketRequest(
            new Uri(requestUri),
            settings.DouyinUserAgent,
            referer,
            string.IsNullOrWhiteSpace(cookieHeader) ? null : cookieHeader,
            bootstrap.HeartbeatInterval > TimeSpan.Zero ? bootstrap.HeartbeatInterval : TimeSpan.FromSeconds(10));
    }

    private async Task<SystemSettingsDto> GetSystemSettingsAsync(CancellationToken cancellationToken)
    {
        using var scope = _serviceScopeFactory.CreateScope();
        var systemSettingsService = scope.ServiceProvider.GetRequiredService<ISystemSettingsService>();
        return await systemSettingsService.GetAsync(cancellationToken);
    }

    private async Task<string> BuildCookieHeaderAsync(SystemSettingsDto settings, CancellationToken cancellationToken)
    {
        var configuredCookie = settings.DouyinCookie?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(configuredCookie) &&
            configuredCookie.Contains("ttwid=", StringComparison.OrdinalIgnoreCase))
        {
            return configuredCookie;
        }

        var ttwidCookie = await FetchTtwidCookieAsync(settings, cancellationToken);
        if (string.IsNullOrWhiteSpace(ttwidCookie))
        {
            return configuredCookie;
        }

        if (string.IsNullOrWhiteSpace(configuredCookie))
        {
            return ttwidCookie;
        }

        return $"{configuredCookie.TrimEnd(';')}; {ttwidCookie}";
    }

    private async Task<string> BuildLiveImCookieHeaderAsync(
        SystemSettingsDto settings,
        string roomId,
        CancellationToken cancellationToken)
    {
        var baseCookieHeader = await BuildCookieHeaderAsync(settings, cancellationToken);
        var supplementalCookieHeader = await FetchSupplementalCookieHeaderAsync(
            settings,
            baseCookieHeader,
            roomId,
            cancellationToken);
        return MergeCookieHeaders(baseCookieHeader, supplementalCookieHeader);
    }

    private async Task<string?> FetchSupplementalCookieHeaderAsync(
        SystemSettingsDto settings,
        string existingCookieHeader,
        string? refererRoomId,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await SendWithRetryAsync(
                () =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Head, "https://live.douyin.com/webcast/user/");
                    ApplyDefaultHeaders(request, settings, refererRoomId);
                    request.Headers.TryAddWithoutValidation("X-Secsdk-Csrf-Request", "1");
                    request.Headers.TryAddWithoutValidation("X-Secsdk-Csrf-Version", "1.2.22");

                    if (!string.IsNullOrWhiteSpace(existingCookieHeader))
                    {
                        request.Headers.TryAddWithoutValidation("Cookie", existingCookieHeader);
                    }

                    return request;
                },
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            return ExtractCookieHeader(response);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Fetch supplemental Douyin cookies failed.");
            return null;
        }
    }

    private async Task<string> ResolveDanmakuPageHtmlAsync(string webRoomId, CancellationToken cancellationToken)
    {
        var (_, firstPageHtml) = await ResolvePageAsync($"https://live.douyin.com/{webRoomId}", cancellationToken);
        if (!string.IsNullOrWhiteSpace(TryExtractDanmakuRoomIdFromHtml(firstPageHtml)) &&
            !string.IsNullOrWhiteSpace(TryExtractUserUniqueIdFromHtml(firstPageHtml)))
        {
            return firstPageHtml;
        }

        var (_, secondPageHtml) = await ResolvePageAsync($"https://live.douyin.com/{webRoomId}", cancellationToken);
        return string.IsNullOrWhiteSpace(secondPageHtml) ? firstPageHtml : secondPageHtml;
    }

    private static string? ExtractCookieHeader(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var setCookieHeaders))
        {
            return null;
        }

        var cookiePairs = setCookieHeaders
            .Select(static header =>
                header.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault())
            .Where(static header => !string.IsNullOrWhiteSpace(header))
            .ToArray();

        return cookiePairs.Length == 0 ? null : MergeCookieHeaders(cookiePairs);
    }

    private static string MergeCookieHeaders(params string?[] cookieHeaders)
    {
        var cookies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cookieHeader in cookieHeaders)
        {
            if (string.IsNullOrWhiteSpace(cookieHeader))
            {
                continue;
            }

            foreach (var segment in cookieHeader.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var separatorIndex = segment.IndexOf('=');
                if (separatorIndex <= 0)
                {
                    continue;
                }

                var name = segment[..separatorIndex].Trim();
                if (IsCookieAttribute(name))
                {
                    continue;
                }

                cookies[name] = segment[(separatorIndex + 1)..].Trim();
            }
        }

        return string.Join("; ", cookies.Select(static item => $"{item.Key}={item.Value}"));
    }

    private static bool IsCookieAttribute(string name) =>
        name.Equals("domain", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("path", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("expires", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("max-age", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("samesite", StringComparison.OrdinalIgnoreCase);

    private async Task<string?> FetchTtwidCookieAsync(SystemSettingsDto settings, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await SendWithRetryAsync(
                () =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Get, settings.DouyinReferer);
                    ApplyHtmlPageHeaders(request, settings, refererRoomId: null);

                    if (!string.IsNullOrWhiteSpace(settings.DouyinCookie))
                    {
                        request.Headers.TryAddWithoutValidation("Cookie", settings.DouyinCookie.Trim());
                    }

                    return request;
                },
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (!response.Headers.TryGetValues("Set-Cookie", out var setCookieHeaders))
            {
                return null;
            }

            foreach (var cookieLine in setCookieHeaders)
            {
                var part = cookieLine
                    .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .FirstOrDefault(item => item.StartsWith("ttwid=", StringComparison.OrdinalIgnoreCase));

                if (!string.IsNullOrWhiteSpace(part))
                {
                    return part;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Fetch ttwid cookie failed.");
        }

        return null;
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(
        Func<HttpRequestMessage> requestFactory,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken)
    {
        var preferDirectConnection = false;

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            using var request = requestFactory();
            var useDirectConnection = preferDirectConnection;
            using var client = await _platformHttpClientFactory.CreateAsync(
                LivePlatformType.Douyin,
                forceDirectConnection: useDirectConnection,
                cancellationToken);

            try
            {
                var response = await client.SendAsync(request, completionOption, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    if (useDirectConnection)
                    {
                        _logger.LogInformation(
                            "Douyin request recovered through direct connection fallback on attempt {Attempt}.",
                            attempt);
                    }

                    return await BufferResponseAsync(response, cancellationToken);
                }

                if (attempt < MaxAttempts && IsTransientStatusCode(response.StatusCode))
                {
                    response.Dispose();
                    await DelayForRetryAsync(attempt, cancellationToken);
                    continue;
                }

                response.EnsureSuccessStatusCode();
                return await BufferResponseAsync(response, cancellationToken);
            }
            catch (Exception ex) when (attempt < MaxAttempts && IsTransientTransportException(ex, cancellationToken))
            {
                if (!preferDirectConnection)
                {
                    preferDirectConnection = true;
                    _logger.LogWarning(
                        ex,
                        "Douyin request transient failure on attempt {Attempt}. Retrying via direct connection fallback.",
                        attempt);
                }
                else
                {
                    _logger.LogWarning(
                        ex,
                        "Douyin request transient failure on attempt {Attempt} while using direct connection fallback. Retrying.",
                        attempt);
                }

                await DelayForRetryAsync(attempt, cancellationToken);
            }
        }

        using var lastRequest = requestFactory();
        using var finalClient = await _platformHttpClientFactory.CreateAsync(
            LivePlatformType.Douyin,
            forceDirectConnection: preferDirectConnection,
            cancellationToken);
        var finalResponse = await finalClient.SendAsync(lastRequest, completionOption, cancellationToken);
        return await BufferResponseAsync(finalResponse, cancellationToken);
    }

    private static async Task<HttpResponseMessage> BufferResponseAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        await using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var buffer = new MemoryStream();
        await responseStream.CopyToAsync(buffer, cancellationToken);

        var clone = new HttpResponseMessage(response.StatusCode)
        {
            ReasonPhrase = response.ReasonPhrase,
            Version = response.Version,
            RequestMessage = response.RequestMessage is null
                ? null
                : new HttpRequestMessage(response.RequestMessage.Method, response.RequestMessage.RequestUri),
            Content = new ByteArrayContent(buffer.ToArray())
        };

        foreach (var header in response.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        foreach (var header in response.Content.Headers)
        {
            clone.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        response.Dispose();
        return clone;
    }

    private static void ApplyDefaultHeaders(HttpRequestMessage request, SystemSettingsDto settings, string? refererRoomId)
    {
        request.Version = HttpVersion.Version11;
        request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        request.Headers.Accept.ParseAdd("application/json, text/plain, */*");
        request.Headers.ConnectionClose = true;
        request.Headers.UserAgent.ParseAdd(settings.DouyinUserAgent);
        request.Headers.TryAddWithoutValidation("Origin", "https://live.douyin.com");
        request.Headers.Referrer = new Uri(
            string.IsNullOrWhiteSpace(refererRoomId)
                ? settings.DouyinReferer
                : $"https://live.douyin.com/{refererRoomId}");
    }

    private static void ApplyHtmlPageHeaders(HttpRequestMessage request, SystemSettingsDto settings, string? refererRoomId)
    {
        request.Version = HttpVersion.Version11;
        request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");
        request.Headers.ConnectionClose = true;
        request.Headers.UserAgent.ParseAdd(settings.DouyinUserAgent);
        request.Headers.Referrer = new Uri(
            string.IsNullOrWhiteSpace(refererRoomId)
                ? settings.DouyinReferer
                : $"https://live.douyin.com/{refererRoomId}");
    }

    private static void ApplyLiveImHeaders(HttpRequestMessage request, SystemSettingsDto settings, string roomId)
    {
        ApplyDefaultHeaders(request, settings, roomId);
        request.Headers.TryAddWithoutValidation("Host", "live.douyin.com");
    }

    private static string BuildRoomEnterUri(string roomId)
    {
        var parameters = new Dictionary<string, string?>
        {
            ["aid"] = "6383",
            ["app_name"] = "douyin_web",
            ["device_platform"] = "web",
            ["language"] = "zh-CN",
            ["browser_language"] = "zh-CN",
            ["browser_platform"] = "Win32",
            ["browser_name"] = "Mozilla",
            ["browser_version"] = "5.0",
            ["enter_from"] = "web_live",
            ["cookie_enabled"] = "true",
            ["screen_width"] = "1920",
            ["screen_height"] = "1080",
            ["is_need_double_stream"] = "true",
            ["web_rid"] = roomId
        };

        return QueryHelpers.AddQueryString("https://live.douyin.com/webcast/room/web/enter/", parameters);
    }

    private async Task<string> BuildSignedLiveImUriAsync(
        string roomId,
        string userUniqueId,
        string? cursor,
        string? internalExt,
        string userAgent,
        CancellationToken cancellationToken)
    {
        var signingParameters = BuildLiveImSigningParameters(roomId, userUniqueId, cursor, internalExt, userAgent);
        var unencodedQuery = BuildUnencodedQueryString(signingParameters);
        var signedValue = await _xBogusSigner.SignAsync(unencodedQuery, userAgent, cancellationToken);
        var requestParameters = BuildLiveImRequestParameters(signingParameters, signedValue);
        return BuildQueryString("https://live.douyin.com/webcast/im/fetch/", requestParameters);
    }

    private static string BuildDanmakuWebSocketUri(
        DouyinDanmakuBootstrap bootstrap,
        string signature,
        string userAgent)
    {
        var pushServerHost = ResolveDanmakuPushServerHost(bootstrap.PushServer);
        var parameters = BuildDanmakuWebSocketParameters(bootstrap, signature, userAgent);
        return BuildQueryString($"wss://{pushServerHost}/webcast/im/push/v2/", parameters);
    }

    private static List<KeyValuePair<string, string?>> BuildLiveImSigningParameters(
        string roomId,
        string userUniqueId,
        string? cursor,
        string? internalExt,
        string userAgent)
    {
        var browserVersion = GetBrowserVersionParameter(userAgent);
        return
        [
            new("aid", "6383"),
            new("app_name", "douyin_web"),
            new("browser_language", "zh-CN"),
            new("browser_name", "Mozilla"),
            new("browser_online", "true"),
            new("browser_platform", "Win32"),
            new("browser_version", browserVersion),
            new("cookie_enabled", "true"),
            new("cursor", cursor ?? string.Empty),
            new("device_id", string.Empty),
            new("device_platform", "web"),
            new("did_rule", "3"),
            new("endpoint", "live_pc"),
            new("fetch_rule", "1"),
            new("identity", "audience"),
            new("insert_task_id", string.Empty),
            new("internal_ext", internalExt ?? string.Empty),
            new("last_rtt", "0"),
            new("live_id", "1"),
            new("live_reason", string.Empty),
            new("need_persist_msg_count", "15"),
            new("resp_content_type", "protobuf"),
            new("screen_height", "1080"),
            new("screen_width", "1920"),
            new("support_wrds", "1"),
            new("tz_name", "Asia/Shanghai"),
            new("version_code", "180800"),
            new("room_id", roomId),
            new("user_unique_id", userUniqueId),
            new("live_pc", roomId)
        ];
    }

    private static List<KeyValuePair<string, string?>> BuildLiveImRequestParameters(
        IEnumerable<KeyValuePair<string, string?>> signingParameters,
        string signedValue)
    {
        var requestParameters = new List<KeyValuePair<string, string?>>
        {
            new("aid", "6383"),
            new("app_name", "douyin_web"),
            new("browser_language", "zh-CN"),
            new("browser_name", "Mozilla"),
            new("browser_online", "true"),
            new("browser_platform", "Win32"),
            new("browser_version", signingParameters.FirstOrDefault(item => item.Key == "browser_version").Value ?? "5.0"),
            new("cookie_enabled", "true"),
            new("cursor", signingParameters.FirstOrDefault(item => item.Key == "cursor").Value ?? string.Empty),
            new("device_id", string.Empty),
            new("device_platform", "web"),
            new("did_rule", "3"),
            new("endpoint", "live_pc"),
            new("fetch_rule", "1"),
            new("identity", "audience"),
            new("insert_task_id", string.Empty),
            new("internal_ext", signingParameters.FirstOrDefault(item => item.Key == "internal_ext").Value ?? string.Empty),
            new("last_rtt", "0"),
            new("live_id", "1"),
            new("live_reason", string.Empty),
            new("need_persist_msg_count", "15"),
            new("resp_content_type", "protobuf"),
            new("screen_height", "1080"),
            new("screen_width", "1920"),
            new("support_wrds", "1"),
            new("tz_name", "Asia/Shanghai"),
            new("version_code", "180800"),
            new("msToken", CreateMsToken()),
            new("room_id", signingParameters.FirstOrDefault(item => item.Key == "room_id").Value ?? string.Empty),
            new("user_unique_id", signingParameters.FirstOrDefault(item => item.Key == "user_unique_id").Value ?? string.Empty),
            new("live_pc", signingParameters.FirstOrDefault(item => item.Key == "live_pc").Value ?? string.Empty),
            new("a_bogus", signedValue)
        };

        return requestParameters;
    }

    private static List<KeyValuePair<string, string?>> BuildDanmakuWebSocketParameters(
        DouyinDanmakuBootstrap bootstrap,
        string signature,
        string userAgent)
    {
        var browserVersion = GetBrowserVersionParameter(userAgent);
        return
        [
            new("aid", "6383"),
            new("app_name", "douyin_web"),
            new("browser_language", "zh-CN"),
            new("browser_name", "Mozilla"),
            new("browser_online", "true"),
            new("browser_platform", "Win32"),
            new("browser_version", browserVersion),
            new("compress", "gzip"),
            new("cookie_enabled", "true"),
            new("cursor", bootstrap.Cursor ?? string.Empty),
            new("device_platform", "web"),
            new("did_rule", "3"),
            new("endpoint", "live_pc"),
            new("heartbeatDuration", "0"),
            new("host", "https://live.douyin.com"),
            new("identity", "audience"),
            new("im_path", "/webcast/im/fetch/"),
            new("insert_task_id", string.Empty),
            new("internal_ext", bootstrap.InternalExt ?? string.Empty),
            new("live_id", "1"),
            new("live_reason", string.Empty),
            new("need_persist_msg_count", "15"),
            new("room_id", bootstrap.DanmakuRoomId),
            new("screen_height", "1080"),
            new("screen_width", "1920"),
            new("signature", signature),
            new("support_wrds", "1"),
            new("tz_name", "Asia/Shanghai"),
            new("update_version_code", DouyinLiveWsSignatureSigner.WebcastSdkVersion),
            new("user_unique_id", bootstrap.UserUniqueId),
            new("version_code", "180800"),
            new("webcast_sdk_version", DouyinLiveWsSignatureSigner.WebcastSdkVersion)
        ];
    }

    private static string BuildUnencodedQueryString(IEnumerable<KeyValuePair<string, string?>> parameters) =>
        string.Join("&", parameters.Select(item => $"{item.Key}={item.Value ?? string.Empty}"));

    private static string BuildQueryString(string baseUrl, IEnumerable<KeyValuePair<string, string?>> parameters)
    {
        var encodedParameters = string.Join(
            "&",
            parameters.Select(item =>
                $"{Uri.EscapeDataString(item.Key)}={Uri.EscapeDataString(item.Value ?? string.Empty)}"));

        return string.IsNullOrWhiteSpace(encodedParameters)
            ? baseUrl
            : $"{baseUrl}?{encodedParameters}";
    }

    private static string GetBrowserVersionParameter(string userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return "5.0";
        }

        return userAgent.StartsWith("Mozilla/", StringComparison.OrdinalIgnoreCase)
            ? userAgent["Mozilla/".Length..]
            : userAgent;
    }

    private static string ResolveDanmakuPushServerHost(string? pushServer)
    {
        if (string.IsNullOrWhiteSpace(pushServer))
        {
            return "webcast100-ws-web-lq.douyin.com";
        }

        var normalized = pushServer.Trim();
        if (Uri.TryCreate(normalized, UriKind.Absolute, out var absoluteUri))
        {
            return absoluteUri.Authority;
        }

        normalized = normalized
            .Replace("wss://", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("ws://", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("https://", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("http://", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim('/');

        var slashIndex = normalized.IndexOf('/');
        if (slashIndex >= 0)
        {
            normalized = normalized[..slashIndex];
        }

        return string.IsNullOrWhiteSpace(normalized) ? "webcast100-ws-web-lq.douyin.com" : normalized;
    }

    private static bool IsTransientStatusCode(HttpStatusCode statusCode) =>
        statusCode == HttpStatusCode.RequestTimeout ||
        statusCode == (HttpStatusCode)429 ||
        (int)statusCode >= 500;

    private static bool IsTransientTransportException(Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (exception is HttpRequestException or IOException or TimeoutException)
        {
            return true;
        }

        return exception.InnerException is not null &&
               IsTransientTransportException(exception.InnerException, cancellationToken);
    }

    private static Task DelayForRetryAsync(int attempt, CancellationToken cancellationToken) =>
        Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), cancellationToken);

    private static JsonElement GetRoomNode(JsonElement root)
    {
        if (!TryGetProperty(root, "data", out var data))
        {
            throw new InvalidOperationException("Douyin response does not contain a data node.");
        }

        if (data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0)
        {
            return data[0];
        }

        if (data.ValueKind == JsonValueKind.Object)
        {
            if (TryGetProperty(data, "data", out var innerData))
            {
                if (innerData.ValueKind == JsonValueKind.Array && innerData.GetArrayLength() > 0)
                {
                    return innerData[0];
                }

                if (innerData.ValueKind == JsonValueKind.Object)
                {
                    return innerData;
                }
            }

            if (TryGetProperty(data, "room", out var room))
            {
                return room;
            }

            return data;
        }

        throw new InvalidOperationException("Douyin response data node format is not supported.");
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty(name, out value))
            {
                return true;
            }

            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string? ReadNumericLikeString(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out var value))
        {
            return null;
        }

        return NormalizeNumericLikeString(ReadScalarString(value));
    }

    private static string? FindNumericLikeValue(JsonElement element, params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            var value = FindScalarStringByPropertyName(element, propertyName);
            var normalized = NormalizeNumericLikeString(value);
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                return normalized;
            }
        }

        return null;
    }

    private static IReadOnlyList<string> FindNumericLikeValues(JsonElement element, params string[] propertyNames)
    {
        var values = new List<string>();
        foreach (var propertyName in propertyNames)
        {
            CollectScalarStringsByPropertyName(element, propertyName, values);
        }

        return values
            .Select(NormalizeNumericLikeString)
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static string? FindScalarString(JsonElement element, params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            var value = FindScalarStringByPropertyName(element, propertyName);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    private static string? FindScalarStringByPropertyName(JsonElement element, string propertyName)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    var scalar = ReadScalarString(property.Value);
                    if (!string.IsNullOrWhiteSpace(scalar))
                    {
                        return scalar;
                    }
                }

                var nested = FindScalarStringByPropertyName(property.Value, propertyName);
                if (!string.IsNullOrWhiteSpace(nested))
                {
                    return nested;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var nested = FindScalarStringByPropertyName(item, propertyName);
                if (!string.IsNullOrWhiteSpace(nested))
                {
                    return nested;
                }
            }
        }

        return null;
    }

    private static void CollectScalarStringsByPropertyName(JsonElement element, string propertyName, ICollection<string> values)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    var scalar = ReadScalarString(property.Value);
                    if (!string.IsNullOrWhiteSpace(scalar))
                    {
                        values.Add(scalar);
                    }
                }

                CollectScalarStringsByPropertyName(property.Value, propertyName, values);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                CollectScalarStringsByPropertyName(item, propertyName, values);
            }
        }
    }

    private static string? ReadScalarString(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => bool.TrueString.ToLowerInvariant(),
            JsonValueKind.False => bool.FalseString.ToLowerInvariant(),
            _ => null
        };
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? NormalizeNumericLikeString(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.All(char.IsDigit) ? trimmed : null;
    }

    private static string CreateMsToken()
    {
        const string characters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_=";
        Span<char> buffer = stackalloc char[MsTokenLength];
        for (var index = 0; index < buffer.Length; index++)
        {
            buffer[index] = characters[Random.Shared.Next(0, characters.Length)];
        }

        return new string(buffer);
    }

    private static string CreateAnonymousUserUniqueId()
    {
        Span<char> buffer = stackalloc char[19];
        buffer[0] = '7';
        for (var index = 1; index < buffer.Length; index++)
        {
            buffer[index] = (char)('0' + Random.Shared.Next(0, 10));
        }

        return new string(buffer);
    }

    private static string? TryExtractNormalizedStatePayload(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return null;
        }

        var stateMatch = PaceStateRegex.Match(html);
        if (!stateMatch.Success)
        {
            return null;
        }

        var statePayload = stateMatch.Groups["state"].Value;
        return string.IsNullOrWhiteSpace(statePayload) ? null : Regex.Unescape(statePayload);
    }

    private static DouyinLivePageInfo? TryParseLivePageInfo(string? html)
    {
        var normalized = TryExtractNormalizedStatePayload(html);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        normalized = EscapedQuoteRegex.Replace(normalized, "\"");

        var roomId = MatchGroupValue(HtmlStateRoomIdRegex, normalized, "id");
        var userUniqueId = MatchGroupValue(HtmlStateUniqueIdRegex, normalized, "id");
        if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(userUniqueId))
        {
            return null;
        }

        var anchor = MatchGroupValue(HtmlAnchorRegex, normalized, "nickname");
        var title = MatchGroupValue(HtmlTitleRegex, normalized, "title");

        return new DouyinLivePageInfo(
            roomId,
            userUniqueId,
            DecodeUnicodeUrl(anchor),
            DecodeUnicodeUrl(title));
    }

    private static string? TryExtractDanmakuRoomIdFromHtml(string html)
    {
        var pageInfo = TryParseLivePageInfo(html);
        if (!string.IsNullOrWhiteSpace(pageInfo?.RoomId))
        {
            return pageInfo.RoomId;
        }

        foreach (var text in EnumerateCandidateHtmlPayloads(html))
        {
            var roomIdMatch = HtmlRoomIdNewRegex.Match(text);
            if (!roomIdMatch.Success)
            {
                roomIdMatch = HtmlRoomIdRegex.Match(text);
            }

            if (!roomIdMatch.Success)
            {
                roomIdMatch = GenericRoomIdFieldRegex.Match(text);
            }

            if (roomIdMatch.Success)
            {
                return roomIdMatch.Groups["id"].Value;
            }
        }

        return null;
    }

    private static string? TryExtractUserUniqueIdFromHtml(string? html)
    {
        var pageInfo = TryParseLivePageInfo(html);
        if (!string.IsNullOrWhiteSpace(pageInfo?.UserUniqueId))
        {
            return pageInfo.UserUniqueId;
        }

        foreach (var text in EnumerateCandidateHtmlPayloads(html))
        {
            var match = HtmlUserUniqueIdRegex.Match(text);
            if (!match.Success)
            {
                match = GenericUserUniqueIdFieldRegex.Match(text);
            }

            if (match.Success)
            {
                return match.Groups["id"].Value;
            }
        }

        return null;
    }

    private static (string? Anchor, string? Title) TryExtractAnchorAndTitleFromHtml(string? html)
    {
        var pageInfo = TryParseLivePageInfo(html);
        if (!string.IsNullOrWhiteSpace(pageInfo?.Anchor) || !string.IsNullOrWhiteSpace(pageInfo?.Title))
        {
            return (pageInfo.Anchor, pageInfo.Title);
        }

        var normalized = TryExtractNormalizedStatePayload(html);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return (null, null);
        }

        var anchorMatch = HtmlAnchorRegex.Match(normalized);
        var titleMatch = HtmlTitleRegex.Match(normalized);

        return (
            anchorMatch.Success ? Regex.Unescape(anchorMatch.Groups["nickname"].Value) : null,
            titleMatch.Success ? Regex.Unescape(titleMatch.Groups["title"].Value) : null
        );
    }

    private static string? MatchGroupValue(Regex regex, string input, string groupName)
    {
        var match = regex.Match(input);
        return match.Success ? match.Groups[groupName].Value : null;
    }

    private static string? DecodeUnicodeUrl(string? value) =>
        string.IsNullOrWhiteSpace(value) ? value : value.Replace("\\u0026", "&");

    private static IEnumerable<string> EnumerateCandidateHtmlPayloads(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            yield break;
        }

        var normalized = TryExtractNormalizedStatePayload(html);
        if (!string.IsNullOrWhiteSpace(normalized))
        {
            yield return normalized;
        }

        var unescaped = TryUnescapeHtmlPayload(html);
        if (!string.IsNullOrWhiteSpace(unescaped))
        {
            yield return unescaped;
        }

        yield return html;
    }

    private static string? TryUnescapeHtmlPayload(string html)
    {
        try
        {
            return Regex.Unescape(html);
        }
        catch
        {
            return null;
        }
    }

    private static List<string> BuildDanmakuRoomIdCandidates(string webRoomId, JsonElement root, JsonElement room, string pageHtml)
    {
        var candidates = new List<string>();
        AddCandidate(candidates, TryExtractDanmakuRoomIdFromHtml(pageHtml));
        AddCandidates(candidates, FindNumericLikeValues(root, "roomId", "room_id", "id_str", "liveRoomId", "live_room_id"));
        AddCandidates(candidates, FindNumericLikeValues(room, "roomId", "room_id", "id_str", "liveRoomId", "live_room_id", "id"));
        AddCandidate(candidates, webRoomId);

        return candidates
            .Where(static candidate => !string.IsNullOrWhiteSpace(candidate))
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(candidate => !string.Equals(candidate, webRoomId, StringComparison.Ordinal))
            .ThenByDescending(static candidate => candidate.Length)
            .ToList();
    }

    private static List<string> BuildUserUniqueIdCandidates(JsonElement root, JsonElement room, string pageHtml)
    {
        var anonymousUserUniqueId = CreateAnonymousUserUniqueId();
        var candidates = new List<string>();
        AddCandidate(candidates, TryExtractUserUniqueIdFromHtml(pageHtml));
        AddCandidates(candidates, FindNumericLikeValues(root, "user_unique_id", "userUniqueId", "uniqueId"));
        AddCandidates(candidates, FindNumericLikeValues(room, "user_unique_id", "userUniqueId", "uniqueId"));
        AddCandidate(candidates, anonymousUserUniqueId);

        return candidates
            .Where(static candidate => !string.IsNullOrWhiteSpace(candidate))
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(candidate => !string.Equals(candidate, anonymousUserUniqueId, StringComparison.Ordinal))
            .ThenByDescending(static candidate => candidate.Length)
            .ToList();
    }

    private static int ScoreBootstrapEnvelope(
        DouyinDanmakuProtocol.DouyinDanmakuEnvelope envelope,
        string roomIdCandidate,
        string userUniqueIdCandidate,
        string webRoomId)
    {
        var score = 0;
        if (!string.Equals(roomIdCandidate, webRoomId, StringComparison.Ordinal))
        {
            score += 24;
        }

        score += envelope.Events.Count * 12;
        score += envelope.Events.Count(static item => string.Equals(item.Type, "chat", StringComparison.OrdinalIgnoreCase)) * 100;
        score += envelope.Events.Count(static item => !string.Equals(item.Type, "other", StringComparison.OrdinalIgnoreCase)) * 20;

        if (!string.IsNullOrWhiteSpace(envelope.Cursor))
        {
            score += 4;
        }

        if (!string.IsNullOrWhiteSpace(envelope.InternalExt))
        {
            score += 4;
        }

        if (!string.IsNullOrWhiteSpace(envelope.PushServer))
        {
            score += 8;
        }

        if (envelope.HeartbeatDuration > TimeSpan.Zero)
        {
            score += 2;
        }

        if (userUniqueIdCandidate.Length >= 19)
        {
            score += 2;
        }

        return score;
    }

    private static bool ShouldAcceptBootstrapEnvelope(
        DouyinDanmakuProtocol.DouyinDanmakuEnvelope envelope,
        string roomIdCandidate,
        string webRoomId)
    {
        if (envelope.Events.Any(static item => string.Equals(item.Type, "chat", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (envelope.Events.Any(static item => !string.Equals(item.Type, "other", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return envelope.Events.Count >= 3 &&
               !string.Equals(roomIdCandidate, webRoomId, StringComparison.Ordinal);
    }

    private static void AddCandidate(ICollection<string> candidates, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return;
        }

        candidates.Add(candidate.Trim());
    }

    private static void AddCandidates(ICollection<string> candidates, IEnumerable<string> values)
    {
        foreach (var value in values)
        {
            AddCandidate(candidates, value);
        }
    }
}

internal sealed record DouyinLivePageInfo(
    string RoomId,
    string UserUniqueId,
    string? Anchor,
    string? Title);

public sealed record DouyinDanmakuBootstrap(
    string WebRoomId,
    string DanmakuRoomId,
    string? Cursor,
    string? InternalExt,
    string? UserUniqueId,
    string? Anchor,
    string? Title,
    string? PushServer,
    TimeSpan HeartbeatInterval,
    IReadOnlyList<DanmakuEvent> InitialEvents);

public sealed record DouyinDanmakuWebSocketRequest(
    Uri Uri,
    string UserAgent,
    string Referer,
    string? CookieHeader,
    TimeSpan HeartbeatInterval);
