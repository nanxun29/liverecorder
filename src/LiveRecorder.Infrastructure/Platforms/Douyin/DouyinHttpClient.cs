using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Infrastructure.Platforms.Douyin.Signing;
using Microsoft.AspNetCore.WebUtilities;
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

    private static readonly Regex HtmlTitleRegex = new(
        "\"roomStore\":{[\\s\\S]*?\"roomInfo\":{[\\s\\S]*?\"room\":{[\\s\\S]*?\"title\":\"(?<title>[\\s\\S]*?)\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlAnchorRegex = new(
        "\"roomStore\":{[\\s\\S]*?\"roomInfo\":{[\\s\\S]*?\"anchor\":{[\\s\\S]*?\"nickname\":\"(?<nickname>[\\s\\S]*?)\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISystemSettingsService _systemSettingsService;
    private readonly DouyinXBogusSigner _xBogusSigner;
    private readonly ILogger<DouyinHttpClient> _logger;

    public DouyinHttpClient(
        IHttpClientFactory httpClientFactory,
        ISystemSettingsService systemSettingsService,
        DouyinXBogusSigner xBogusSigner,
        ILogger<DouyinHttpClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _systemSettingsService = systemSettingsService;
        _xBogusSigner = xBogusSigner;
        _logger = logger;
    }

    public async Task<(Uri? FinalUri, string Body)> ResolvePageAsync(string input, CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        var cookieHeader = await BuildCookieHeaderAsync(settings, cancellationToken);
        using var response = await SendWithRetryAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, input);
                ApplyDefaultHeaders(request, settings, refererRoomId: null);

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
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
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

    public async Task<StreamInputHeaders> GetStreamInputHeadersAsync(string roomId, CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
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
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        var cookieHeader = await BuildCookieHeaderAsync(settings, cancellationToken);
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
        var (_, pageHtml) = await ResolvePageAsync($"https://live.douyin.com/{webRoomId}", cancellationToken);
        using var document = await GetRoomEnterAsync(webRoomId, cancellationToken);
        var root = document.RootElement;
        var room = GetRoomNode(root);

        var danmakuRoomId =
            TryExtractDanmakuRoomIdFromHtml(pageHtml) ??
            ReadNumericLikeString(room, "id_str") ??
            ReadNumericLikeString(room, "id") ??
            ReadNumericLikeString(room, "room_id") ??
            ReadNumericLikeString(room, "roomId") ??
            FindNumericLikeValue(room, "id_str", "room_id", "roomId", "id") ??
            webRoomId;

        var (anchor, title) = TryExtractAnchorAndTitleFromHtml(pageHtml);

        return new DouyinDanmakuBootstrap(
            webRoomId,
            danmakuRoomId,
            null,
            null,
            CreateAnonymousUserUniqueId(),
            anchor,
            title);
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

    private async Task<string?> FetchTtwidCookieAsync(SystemSettingsDto settings, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await SendWithRetryAsync(
                () =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Get, settings.DouyinReferer);
                    ApplyDefaultHeaders(request, settings, refererRoomId: null);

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
        var client = _httpClientFactory.CreateClient("douyin");

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            using var request = requestFactory();

            try
            {
                var response = await client.SendAsync(request, completionOption, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    return response;
                }

                if (attempt < MaxAttempts && IsTransientStatusCode(response.StatusCode))
                {
                    response.Dispose();
                    await DelayForRetryAsync(attempt, cancellationToken);
                    continue;
                }

                response.EnsureSuccessStatusCode();
                return response;
            }
            catch (Exception ex) when (attempt < MaxAttempts && IsTransientTransportException(ex, cancellationToken))
            {
                _logger.LogWarning(ex, "Douyin request transient failure on attempt {Attempt}. Retrying.", attempt);
                await DelayForRetryAsync(attempt, cancellationToken);
            }
        }

        using var lastRequest = requestFactory();
        return await client.SendAsync(lastRequest, completionOption, cancellationToken);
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
        var parameters = BuildLiveImParameters(roomId, userUniqueId, cursor, internalExt, userAgent);
        var unencodedQuery = string.Join("&", parameters.Select(p => $"{p.Key}={p.Value}"));
        var signedValue = await _xBogusSigner.SignAsync(unencodedQuery, userAgent, cancellationToken);
        parameters["a_bogus"] = signedValue;
        return QueryHelpers.AddQueryString("https://live.douyin.com/webcast/im/fetch/", parameters);
    }

    private static Dictionary<string, string?> BuildLiveImParameters(
        string roomId,
        string userUniqueId,
        string? cursor,
        string? internalExt,
        string userAgent)
    {
        return new Dictionary<string, string?>
        {
            ["aid"] = "6383",
            ["app_name"] = "douyin_web",
            ["browser_language"] = "zh-CN",
            ["browser_name"] = "Mozilla",
            ["browser_online"] = "true",
            ["browser_platform"] = "Win32",
            ["browser_version"] = string.IsNullOrWhiteSpace(userAgent) ? "5.0" : userAgent,
            ["compress"] = "gzip",
            ["cookie_enabled"] = "true",
            ["cursor"] = cursor ?? string.Empty,
            ["device_id"] = string.Empty,
            ["device_platform"] = "web",
            ["did_rule"] = "3",
            ["endpoint"] = "live_pc",
            ["fetch_rule"] = "1",
            ["host"] = "https://live.douyin.com",
            ["identity"] = "audience",
            ["insert_task_id"] = string.Empty,
            ["internal_ext"] = internalExt ?? string.Empty,
            ["last_rtt"] = "0",
            ["live_id"] = "1",
            ["live_pc"] = roomId,
            ["live_reason"] = string.Empty,
            ["msToken"] = CreateMsToken(),
            ["need_persist_msg_count"] = "15",
            ["room_id"] = roomId,
            ["room_id_str"] = roomId,
            ["resp_content_type"] = "protobuf",
            ["screen_height"] = "1080",
            ["screen_width"] = "1920",
            ["support_wrds"] = "1",
            ["tz_name"] = "Asia/Shanghai",
            ["user_unique_id"] = userUniqueId,
            ["version_code"] = "180800",
            ["webcast_sdk_version"] = "1.0.15"
        };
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

    private static string? TryExtractDanmakuRoomIdFromHtml(string html)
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
        if (string.IsNullOrWhiteSpace(statePayload))
        {
            return null;
        }

        var normalized = Regex.Unescape(statePayload);
        var roomIdMatch = HtmlRoomIdNewRegex.Match(normalized);
        if (!roomIdMatch.Success)
        {
            roomIdMatch = HtmlRoomIdRegex.Match(normalized);
        }
        return roomIdMatch.Success ? roomIdMatch.Groups["id"].Value : null;
    }
    private static (string? Anchor, string? Title) TryExtractAnchorAndTitleFromHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return (null, null);
        }

        var stateMatch = PaceStateRegex.Match(html);
        if (!stateMatch.Success)
        {
            return (null, null);
        }

        var statePayload = stateMatch.Groups["state"].Value;
        if (string.IsNullOrWhiteSpace(statePayload))
        {
            return (null, null);
        }

        var normalized = Regex.Unescape(statePayload);
        
        var anchorMatch = HtmlAnchorRegex.Match(normalized);
        var titleMatch = HtmlTitleRegex.Match(normalized);

        return (
            anchorMatch.Success ? Regex.Unescape(anchorMatch.Groups["nickname"].Value) : null,
            titleMatch.Success ? Regex.Unescape(titleMatch.Groups["title"].Value) : null
        );
    }
}

public sealed record DouyinDanmakuBootstrap(
    string WebRoomId,
    string DanmakuRoomId,
    string? Cursor,
    string? InternalExt,
    string? UserUniqueId,
    string? Anchor,
    string? Title);
