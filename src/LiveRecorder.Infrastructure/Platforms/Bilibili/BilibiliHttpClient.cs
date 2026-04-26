using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Services;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Platforms.Bilibili;

public sealed class BilibiliHttpClient
{
    private static readonly Regex RoomIdRegex = new(
        """^(?:(?:https?:\/\/)?live\.bilibili\.com\/(?:blanc\/|h5\/)?)?(?<id>\d+)\/?(?:[#\?].*)?$""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly PlatformHttpClientFactory _platformHttpClientFactory;
    private readonly BilibiliWbiSigner _wbiSigner;
    private readonly ILogger<BilibiliHttpClient> _logger;
    private readonly string _buvid3 = BilibiliRequestDefaults.GenerateBuvid3();

    public BilibiliHttpClient(
        PlatformHttpClientFactory platformHttpClientFactory,
        BilibiliWbiSigner wbiSigner,
        ILogger<BilibiliHttpClient> logger)
    {
        _platformHttpClientFactory = platformHttpClientFactory;
        _wbiSigner = wbiSigner;
        _logger = logger;
    }

    internal async Task<BilibiliResolvedRoom> ResolveRoomAsync(string input, CancellationToken cancellationToken = default)
    {
        var trimmedInput = input.Trim();
        var roomReference = ExtractRoomReference(trimmedInput);
        if (string.IsNullOrWhiteSpace(roomReference))
        {
            throw new InvalidOperationException("Unable to extract a Bilibili live room id from the input.");
        }

        var roomInit = await GetRoomInitAsync(roomReference, cancellationToken);
        if (string.IsNullOrWhiteSpace(roomInit.RoomId))
        {
            throw new InvalidOperationException("Bilibili did not return a valid room id.");
        }

        return new BilibiliResolvedRoom(
            roomInit.RoomId,
            roomInit.ShortRoomId,
            $"https://live.bilibili.com/{roomInit.RoomId}");
    }

    internal async Task<BilibiliRoomInfo> GetRoomInfoAsync(string roomId, CancellationToken cancellationToken = default)
    {
        using var document = await GetSignedApiDocumentAsync(
            $"{BilibiliRequestDefaults.LiveApiHost}/xlive/web-room/v1/index/getInfoByRoom",
            [
                new("room_id", roomId),
                new("web_location", "444.8")
            ],
            cancellationToken);

        var data = GetRequiredProperty(document.RootElement, "data");
        var roomInfo = GetRequiredProperty(data, "room_info");
        var anchorInfo = TryGetNestedProperty(data, out var anchorValue, "anchor_info", "base_info")
            ? anchorValue
            : default;

        return new BilibiliRoomInfo(
            GetNumericLikeString(roomInfo, "room_id") ?? roomId,
            GetNumericLikeString(roomInfo, "short_id"),
            GetInt(roomInfo, "live_status") ?? 0,
            GetString(roomInfo, "title"),
            GetString(anchorInfo, "uname"),
            GetNumericLikeString(anchorInfo, "uid"),
            GetString(anchorInfo, "face") ?? GetString(anchorInfo, "head_photo"),
            GetString(roomInfo, "cover") ?? GetString(roomInfo, "keyframe"));
    }

    internal async Task<BilibiliStreamSelection> GetStreamUrlAsync(
        string roomId,
        string? preferredQuality,
        CancellationToken cancellationToken = default)
    {
        var requestQn = MapRequestedQn(preferredQuality);
        using var document = await GetSignedApiDocumentAsync(
            $"{BilibiliRequestDefaults.LiveApiHost}/xlive/web-room/v2/index/getRoomPlayInfo",
            [
                new("room_id", roomId),
                new("no_playurl", "0"),
                new("mask", "1"),
                new("qn", requestQn.ToString()),
                new("platform", "web"),
                new("protocol", "0,1"),
                new("format", "0,1,2"),
                new("codec", "0,1,2"),
                new("dolby", "5"),
                new("panorama", "1"),
                new("hdr_type", "0,1"),
                new("web_location", "444.8")
            ],
            cancellationToken);

        var data = GetRequiredProperty(document.RootElement, "data");
        var liveStatus = GetInt(data, "live_status") ?? 0;
        if (liveStatus != 1)
        {
            throw new InvalidOperationException($"Bilibili room {roomId} is not currently live.");
        }

        if (!TryGetNestedProperty(data, out var streams, "playurl_info", "playurl", "stream") ||
            streams.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("Bilibili did not return any playable stream entries.");
        }

        var candidates = new List<BilibiliStreamCandidate>();
        foreach (var stream in streams.EnumerateArray())
        {
            var protocolName = GetString(stream, "protocol_name") ?? string.Empty;
            if (!TryGetProperty(stream, "format", out var formatArray) || formatArray.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var format in formatArray.EnumerateArray())
            {
                var formatName = GetString(format, "format_name") ?? string.Empty;
                if (!TryGetProperty(format, "codec", out var codecArray) || codecArray.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var codec in codecArray.EnumerateArray())
                {
                    var baseUrl = GetString(codec, "base_url");
                    if (string.IsNullOrWhiteSpace(baseUrl))
                    {
                        continue;
                    }

                    var codecName = GetString(codec, "codec_name") ?? string.Empty;
                    var currentQn = GetInt(codec, "current_qn") ?? requestQn;
                    if (!TryGetProperty(codec, "url_info", out var urlInfoArray) || urlInfoArray.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (var urlInfo in urlInfoArray.EnumerateArray())
                    {
                        var host = GetString(urlInfo, "host");
                        var extra = GetString(urlInfo, "extra") ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(host))
                        {
                            continue;
                        }

                        var url = BuildPlayableUrl(host, baseUrl, extra);
                        var qualityKey = GetQualityKey(currentQn);
                        candidates.Add(new BilibiliStreamCandidate(
                            qualityKey,
                            GetQualityName(currentQn),
                            currentQn,
                            InferProtocol(protocolName, formatName, url),
                            url,
                            protocolName,
                            formatName,
                            codecName,
                            ComputeRank(currentQn, protocolName, formatName, codecName)));
                    }
                }
            }
        }

        var orderedCandidates = candidates
            .DistinctBy(static item => item.Url)
            .OrderByDescending(static item => item.Rank)
            .ThenBy(static item => item.Protocol)
            .ToList();
        if (orderedCandidates.Count == 0)
        {
            throw new InvalidOperationException("Bilibili did not return any playable stream URL.");
        }

        var selected = SelectCandidate(orderedCandidates, preferredQuality);
        var compatibilityFallback = SelectRecorderCompatibleCandidate(orderedCandidates, preferredQuality);
        if (compatibilityFallback is not null &&
            !string.Equals(selected.Url, compatibilityFallback.Url, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation(
                "Bilibili stream selection fell back to a recorder-compatible stream. RequestedQuality={RequestedQuality}; SelectedCodec={SelectedCodec}; SelectedProtocol={SelectedProtocol}; FallbackCodec={FallbackCodec}; FallbackProtocol={FallbackProtocol}; FallbackQuality={FallbackQuality}",
                preferredQuality ?? "auto",
                selected.CodecName,
                selected.Protocol,
                compatibilityFallback.CodecName,
                compatibilityFallback.Protocol,
                compatibilityFallback.QualityKey);
            selected = compatibilityFallback;
        }

        var availableQualities = orderedCandidates
            .GroupBy(static item => item.QualityKey, StringComparer.OrdinalIgnoreCase)
            .Select(static group =>
            {
                var first = group.OrderByDescending(static item => item.Rank).First();
                return new StreamQualityOption(
                    first.QualityKey,
                    first.QualityName,
                    first.Url,
                    first.Protocol,
                    first.Rank);
            })
            .OrderByDescending(static item => item.Rank)
            .ToList();

        return new BilibiliStreamSelection(
            selected,
            availableQualities,
            GetStreamInputHeaders(roomId));
    }

    internal async Task<BilibiliDanmakuServerInfo> GetDanmakuServerAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        using var document = await GetSignedApiDocumentAsync(
            $"{BilibiliRequestDefaults.LiveApiHost}/xlive/web-room/v1/index/getDanmuInfo",
            [
                new("id", roomId),
                new("type", "0"),
                new("web_location", "444.8")
            ],
            cancellationToken);

        var data = GetRequiredProperty(document.RootElement, "data");
        if (!TryGetProperty(data, "host_list", out var hostList) || hostList.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("Bilibili danmaku server response did not include a host list.");
        }

        foreach (var host in hostList.EnumerateArray())
        {
            var hostname = GetString(host, "host");
            var wssPort = GetInt(host, "wss_port");
            var wssPortValue = wssPort.GetValueOrDefault();
            if (!string.IsNullOrWhiteSpace(hostname) && wssPortValue > 0)
            {
                return new BilibiliDanmakuServerInfo(
                    new Uri($"wss://{hostname}:{wssPortValue}/sub"),
                    GetString(data, "token") ?? string.Empty,
                    _buvid3,
                    0);
            }
        }

        foreach (var host in hostList.EnumerateArray())
        {
            var hostname = GetString(host, "host");
            var wsPort = GetInt(host, "ws_port") ?? GetInt(host, "port");
            var wsPortValue = wsPort.GetValueOrDefault();
            if (!string.IsNullOrWhiteSpace(hostname) && wsPortValue > 0)
            {
                return new BilibiliDanmakuServerInfo(
                    new Uri($"ws://{hostname}:{wsPortValue}/sub"),
                    GetString(data, "token") ?? string.Empty,
                    _buvid3,
                    0);
            }
        }

        throw new InvalidOperationException("Bilibili danmaku server response did not contain a usable websocket endpoint.");
    }

    internal StreamInputHeaders GetStreamInputHeaders(string roomId)
    {
        return new StreamInputHeaders(
            BilibiliRequestDefaults.UserAgent,
            $"{BilibiliRequestDefaults.RefererBase}{roomId}",
            $"buvid3={_buvid3}",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Origin"] = BilibiliRequestDefaults.Origin
            });
    }

    internal CookieContainer CreateCookieContainer()
    {
        var container = new CookieContainer();
        container.Add(new Cookie("buvid3", _buvid3, "/", ".bilibili.com"));
        return container;
    }

    private async Task<BilibiliRoomInit> GetRoomInitAsync(string roomReference, CancellationToken cancellationToken)
    {
        using var document = await GetApiDocumentAsync(
            $"{BilibiliRequestDefaults.LiveApiHost}/room/v1/Room/room_init",
            [
                new("id", roomReference)
            ],
            cancellationToken);

        var data = GetRequiredProperty(document.RootElement, "data");
        return new BilibiliRoomInit(
            GetNumericLikeString(data, "room_id") ?? roomReference,
            GetNumericLikeString(data, "short_id"),
            GetInt(data, "live_status") ?? 0);
    }

    private async Task<JsonDocument> GetSignedApiDocumentAsync(
        string endpoint,
        IEnumerable<KeyValuePair<string, string?>> queryParameters,
        CancellationToken cancellationToken)
    {
        var signedQuery = await _wbiSigner.SignAsync(queryParameters, cancellationToken);
        return await GetApiDocumentAsync(
            endpoint,
            signedQuery.Select(static item => new KeyValuePair<string, string?>(item.Key, item.Value)),
            cancellationToken);
    }

    private async Task<JsonDocument> GetApiDocumentAsync(
        string endpoint,
        IEnumerable<KeyValuePair<string, string?>> queryParameters,
        CancellationToken cancellationToken)
    {
        var requestUri = BuildUri(endpoint, queryParameters);
        using var response = await SendWithRetryAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
                BilibiliRequestDefaults.Apply(request);
                request.Headers.TryAddWithoutValidation("Cookie", $"buvid3={_buvid3}");
                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        EnsureApiSuccess(document.RootElement, requestUri);
        return document;
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(
        Func<HttpRequestMessage> requestFactory,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken)
    {
        Exception? lastException = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using var client = await _platformHttpClientFactory.CreateAsync(
                    LivePlatformType.Bilibili,
                    forceDirectConnection: false,
                    cancellationToken);
                var response = await client.SendAsync(requestFactory(), completionOption, cancellationToken);

                if (attempt < 3 && IsTransientStatusCode(response.StatusCode))
                {
                    response.Dispose();
                    await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), cancellationToken);
                    continue;
                }

                response.EnsureSuccessStatusCode();
                return await BufferResponseAsync(response, cancellationToken);
            }
            catch (Exception ex) when (attempt < 3 && IsTransientException(ex, cancellationToken))
            {
                lastException = ex;
                _logger.LogDebug(ex, "Retrying Bilibili request attempt {Attempt}", attempt);
                await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), cancellationToken);
            }
        }

        throw lastException ?? new InvalidOperationException("Bilibili request failed.");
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

    private static string? ExtractRoomReference(string input)
    {
        var match = RoomIdRegex.Match(input);
        if (match.Success)
        {
            return match.Groups["id"].Value;
        }

        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (!uri.Host.Contains("live.bilibili.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return uri.Segments
            .Select(static item => item.Trim('/'))
            .FirstOrDefault(static item => item.All(char.IsDigit));
    }

    private static string BuildPlayableUrl(string host, string baseUrl, string extra)
    {
        var normalizedHost = host.TrimEnd('/');
        var normalizedBaseUrl = baseUrl.StartsWith('/') ? baseUrl : "/" + baseUrl;
        return $"{normalizedHost}{normalizedBaseUrl}{extra}";
    }

    private static string InferProtocol(string protocolName, string formatName, string url)
    {
        if (formatName.Contains("flv", StringComparison.OrdinalIgnoreCase))
        {
            return "flv";
        }

        if (protocolName.Contains("hls", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
        {
            return "hls";
        }

        return formatName.Equals("fmp4", StringComparison.OrdinalIgnoreCase) ? "fmp4" : protocolName;
    }

    private static int ComputeRank(int qn, string protocolName, string formatName, string codecName)
    {
        var rank = qn * 100;
        rank += formatName.Contains("flv", StringComparison.OrdinalIgnoreCase) ? 30 : 0;
        rank += protocolName.Contains("http_stream", StringComparison.OrdinalIgnoreCase) ? 10 : 0;
        rank += codecName.Contains("avc", StringComparison.OrdinalIgnoreCase) ? 5 : 0;
        return rank;
    }

    private static BilibiliStreamCandidate SelectCandidate(
        IReadOnlyList<BilibiliStreamCandidate> candidates,
        string? preferredQuality)
    {
        if (!string.IsNullOrWhiteSpace(preferredQuality))
        {
            var normalized = preferredQuality.Trim();
            var preferredQn = MapRequestedQn(normalized);
            var matched = candidates
                .Where(item =>
                    item.Qn == preferredQn ||
                    item.QualityKey.Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
                    item.QualityName.Equals(normalized, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(static item => item.Rank)
                .FirstOrDefault();
            if (matched is not null)
            {
                return matched;
            }
        }

        return candidates[0];
    }

    private static BilibiliStreamCandidate? SelectRecorderCompatibleCandidate(
        IReadOnlyList<BilibiliStreamCandidate> candidates,
        string? preferredQuality)
    {
        var exactMatches = string.IsNullOrWhiteSpace(preferredQuality)
            ? Array.Empty<BilibiliStreamCandidate>()
            : candidates
                .Where(item => MatchesPreferredQuality(item, preferredQuality))
                .ToArray();

        var exactAvc = OrderRecorderCompatibility(exactMatches)
            .FirstOrDefault(static item => IsAvcCodec(item.CodecName));
        if (exactAvc is not null)
        {
            return exactAvc;
        }

        var anyAvc = OrderRecorderCompatibility(candidates)
            .FirstOrDefault(static item => IsAvcCodec(item.CodecName));
        if (anyAvc is not null)
        {
            return anyAvc;
        }

        var exactHevc = OrderRecorderCompatibility(exactMatches)
            .FirstOrDefault(static item => IsHevcCodec(item.CodecName));
        if (exactHevc is not null)
        {
            return exactHevc;
        }

        var anyHevc = OrderRecorderCompatibility(candidates)
            .FirstOrDefault(static item => IsHevcCodec(item.CodecName));
        if (anyHevc is not null)
        {
            return anyHevc;
        }

        return null;
    }

    private static IEnumerable<BilibiliStreamCandidate> OrderRecorderCompatibility(IEnumerable<BilibiliStreamCandidate> candidates) =>
        candidates
            .OrderByDescending(static item => GetCodecCompatibilityScore(item.CodecName))
            .ThenByDescending(static item => GetTransportCompatibilityScore(item.ProtocolName, item.FormatName, item.Protocol))
            .ThenByDescending(static item => item.Qn)
            .ThenByDescending(static item => item.Rank);

    private static int GetCodecCompatibilityScore(string codecName)
    {
        if (IsAvcCodec(codecName))
        {
            return 3;
        }

        if (IsHevcCodec(codecName))
        {
            return 2;
        }

        if (IsAv1Codec(codecName))
        {
            return 0;
        }

        return 1;
    }

    private static int GetTransportCompatibilityScore(string protocolName, string formatName, string protocol)
    {
        var score = 0;
        if (formatName.Contains("flv", StringComparison.OrdinalIgnoreCase))
        {
            score += 3;
        }
        else if (protocolName.Contains("http_stream", StringComparison.OrdinalIgnoreCase))
        {
            score += 2;
        }
        else if (protocol.Equals("hls", StringComparison.OrdinalIgnoreCase))
        {
            score += 1;
        }

        if (formatName.Equals("fmp4", StringComparison.OrdinalIgnoreCase))
        {
            score -= 1;
        }

        return score;
    }

    private static bool MatchesPreferredQuality(BilibiliStreamCandidate candidate, string preferredQuality)
    {
        var normalized = preferredQuality.Trim();
        var preferredQn = MapRequestedQn(normalized);
        return candidate.Qn == preferredQn ||
               candidate.QualityKey.Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
               candidate.QualityName.Equals(normalized, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAvcCodec(string codecName) =>
        codecName.Contains("avc", StringComparison.OrdinalIgnoreCase) ||
        codecName.Contains("h264", StringComparison.OrdinalIgnoreCase);

    private static bool IsHevcCodec(string codecName) =>
        codecName.Contains("hevc", StringComparison.OrdinalIgnoreCase) ||
        codecName.Contains("h265", StringComparison.OrdinalIgnoreCase);

    private static bool IsAv1Codec(string codecName) =>
        codecName.Contains("av1", StringComparison.OrdinalIgnoreCase);

    private static int MapRequestedQn(string? preferredQuality)
    {
        if (string.IsNullOrWhiteSpace(preferredQuality))
        {
            return 10000;
        }

        var normalized = preferredQuality.Trim();
        if (int.TryParse(normalized, out var numeric))
        {
            return numeric;
        }

        return normalized.ToLowerInvariant() switch
        {
            "dolby" => 30000,
            "4k" or "uhd" => 20000,
            "origin" or "source" or "raw" => 10000,
            "full_hd" or "fullhd" or "blue_ray" or "blueray" => 400,
            "hd" or "super" => 250,
            "sd" or "high" => 150,
            "ld" or "smooth" or "fluency" => 80,
            _ => 10000
        };
    }

    private static string GetQualityKey(int qn) =>
        qn switch
        {
            30000 => "dolby",
            20000 => "uhd",
            10000 => "origin",
            400 => "full_hd",
            250 => "hd",
            150 => "sd",
            80 => "ld",
            _ => qn.ToString()
        };

    private static string GetQualityName(int qn) =>
        qn switch
        {
            30000 => "Dolby",
            20000 => "UHD",
            10000 => "Origin",
            400 => "Full HD",
            250 => "HD",
            150 => "SD",
            80 => "Low",
            _ => qn.ToString()
        };

    private static bool IsTransientStatusCode(HttpStatusCode statusCode) =>
        statusCode == HttpStatusCode.RequestTimeout ||
        statusCode == (HttpStatusCode)429 ||
        (int)statusCode >= 500;

    private static bool IsTransientException(Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        return exception is HttpRequestException or IOException or TimeoutException ||
               exception.InnerException is not null && IsTransientException(exception.InnerException, cancellationToken);
    }

    private static string BuildUri(string endpoint, IEnumerable<KeyValuePair<string, string?>> queryParameters)
    {
        var lookup = queryParameters.ToDictionary(
            static item => item.Key,
            static item => item.Value,
            StringComparer.Ordinal);
        return QueryHelpers.AddQueryString(endpoint, lookup);
    }

    private static void EnsureApiSuccess(JsonElement root, string requestUri)
    {
        var code = GetInt(root, "code") ?? 0;
        if (code == 0)
        {
            return;
        }

        var message = GetString(root, "message") ?? GetString(root, "msg") ?? "unknown error";
        throw new InvalidOperationException(
            $"Bilibili API request failed ({code}) for request {requestUri}: {message}");
    }

    private static JsonElement GetRequiredProperty(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out var value))
        {
            throw new InvalidOperationException($"Bilibili response is missing required property '{propertyName}'.");
        }

        return value;
    }

    private static bool TryGetProperty(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    private static bool TryGetNestedProperty(JsonElement element, out JsonElement value, params string[] path)
    {
        value = element;
        foreach (var segment in path)
        {
            if (!TryGetProperty(value, segment, out value))
            {
                return false;
            }
        }

        return true;
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }

    private static int? GetInt(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var intValue))
        {
            return intValue;
        }

        return value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out intValue)
            ? intValue
            : null;
    }

    private static string? GetNumericLikeString(JsonElement element, string propertyName)
    {
        var value = GetString(element, propertyName);
        return !string.IsNullOrWhiteSpace(value) && value.All(char.IsDigit) ? value : null;
    }
}

internal static class BilibiliRequestDefaults
{
    public const string ClientName = "bilibili";
    public const string LiveApiHost = "https://api.live.bilibili.com";
    public const string Origin = "https://live.bilibili.com";
    public const string RefererBase = "https://live.bilibili.com/";
    public const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/132.0.0.0 Safari/537.36 Edg/132.0.0.0";

    public static void Apply(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/javascript, */*; q=0.01");
        request.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN");
        request.Headers.TryAddWithoutValidation("Origin", Origin);
        request.Headers.TryAddWithoutValidation("Referer", RefererBase);
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
    }

    public static string GenerateBuvid3()
    {
        Span<byte> randomBytes = stackalloc byte[16];
        Random.Shared.NextBytes(randomBytes);
        var guid = new Guid(randomBytes).ToString().ToUpperInvariant();
        var suffix = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % 100000).ToString("D5");
        return $"{guid}{suffix}infoc";
    }
}

internal sealed record BilibiliResolvedRoom(
    string RoomId,
    string? ShortRoomId,
    string NormalizedUrl);

internal sealed record BilibiliRoomInit(
    string RoomId,
    string? ShortRoomId,
    int LiveStatus);

internal sealed record BilibiliRoomInfo(
    string RoomId,
    string? ShortRoomId,
    int LiveStatus,
    string? Title,
    string? AnchorName,
    string? AnchorId,
    string? AvatarUrl,
    string? CoverUrl);

internal sealed record BilibiliStreamCandidate(
    string QualityKey,
    string QualityName,
    int Qn,
    string Protocol,
    string Url,
    string ProtocolName,
    string FormatName,
    string CodecName,
    int Rank);

internal sealed record BilibiliStreamSelection(
    BilibiliStreamCandidate Selected,
    IReadOnlyList<StreamQualityOption> AvailableQualities,
    StreamInputHeaders InputHeaders);

internal sealed record BilibiliDanmakuServerInfo(
    Uri Endpoint,
    string Token,
    string Buvid3,
    long Uid);
