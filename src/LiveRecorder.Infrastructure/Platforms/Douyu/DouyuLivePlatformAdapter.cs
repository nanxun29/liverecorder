using System.Text.Json;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Platforms.Common;

namespace LiveRecorder.Infrastructure.Platforms.Douyu;

public sealed class DouyuLivePlatformAdapter : ILivePlatformAdapter
{
    private readonly PlatformHttpRequestService _requestService;

    public DouyuLivePlatformAdapter(PlatformHttpRequestService requestService)
    {
        _requestService = requestService;
    }

    public LivePlatformType PlatformType => LivePlatformType.Douyu;

    public bool CanHandle(string input) =>
        !string.IsNullOrWhiteSpace(input) &&
        (input.Contains("douyu.com", StringComparison.OrdinalIgnoreCase) || !Uri.IsWellFormedUriString(input, UriKind.Absolute));

    public Task<ParsedLiveRoom> ParseRoomAsync(string input, CancellationToken cancellationToken = default)
    {
        var roomId = ExtractRoomId(input);
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new InvalidOperationException("Unable to extract the Douyu room id from the input.");
        }

        return Task.FromResult(new ParsedLiveRoom(
            PlatformType,
            roomId,
            input.Trim(),
            BuildPageUrl(roomId)));
    }

    public async Task<LiveStatusSnapshot> GetLiveStatusAsync(string roomId, CancellationToken cancellationToken = default)
    {
        using var document = await GetRoomDocumentAsync(roomId, cancellationToken);
        var data = document.RootElement.TryGetProperty("room", out var roomElement) ? roomElement :
            document.RootElement.TryGetProperty("data", out roomElement) ? roomElement : default;
        var status = PlatformAdapterUtilities.FindFirstInt(data, "show_status", "room_status", "videoLoop");
        var options = ParseStreamOptions(data);
        var isLive = options.Count > 0 || status == 1;

        return new LiveStatusSnapshot(
            isLive,
            PlatformAdapterUtilities.FindFirstString(data, "room_name", "roomName"),
            PlatformAdapterUtilities.FindFirstString(data, "nickname", "owner_name"),
            PlatformAdapterUtilities.FindFirstString(data, "owner_uid", "up_id", "rid"),
            PlatformAdapterUtilities.FindFirstString(data, "avatar"),
            PlatformAdapterUtilities.FindFirstString(data, "room_thumb", "room_pic"),
            status ?? (isLive ? 1 : 0),
            status?.ToString() ?? (isLive ? "live" : "offline"));
    }

    public async Task<StreamUrlResult> GetStreamUrlAsync(
        string roomId,
        string? preferredQuality = null,
        CancellationToken cancellationToken = default)
    {
        using var document = await GetRoomDocumentAsync(roomId, cancellationToken);
        var data = document.RootElement.TryGetProperty("room", out var roomElement) ? roomElement :
            document.RootElement.TryGetProperty("data", out roomElement) ? roomElement : default;
        var options = ParseStreamOptions(data);
        if (options.Count == 0)
        {
            var page = await _requestService.GetStringAsync(
                PlatformType,
                BuildPageUrl(roomId),
                referer: "https://www.douyu.com/",
                cancellationToken: cancellationToken);
            options = PlatformAdapterUtilities.ExtractPlayableUrls(page.Body, ".m3u8")
                .Select(static url => new StreamQualityOption("origin", "Origin", url, "hls", 90))
                .Concat(PlatformAdapterUtilities.ExtractPlayableUrls(page.Body, ".flv")
                    .Select(static url => new StreamQualityOption("origin", "Origin", url, "flv", 100)))
                .DistinctBy(static item => item.Url, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        if (options.Count == 0)
        {
            throw new InvalidOperationException("Douyu did not return any playable stream URL.");
        }

        var selected = PlatformAdapterUtilities.SelectQuality(options, preferredQuality);
        var inputHeaders = await _requestService.BuildStreamInputHeadersAsync(
            PlatformType,
            BuildPageUrl(roomId),
            cancellationToken: cancellationToken);
        return new StreamUrlResult(
            selected.QualityKey,
            selected.Protocol,
            selected.Url,
            inputHeaders,
            options);
    }

    private Task<JsonDocument> GetRoomDocumentAsync(string roomId, CancellationToken cancellationToken)
    {
        return _requestService.GetJsonAsync(
            PlatformType,
            $"https://www.douyu.com/betard/{Uri.EscapeDataString(roomId)}",
            referer: BuildPageUrl(roomId),
            cancellationToken: cancellationToken);
    }

    private static List<StreamQualityOption> ParseStreamOptions(JsonElement data)
    {
        var options = new List<StreamQualityOption>();

        AddStream(options, "origin", "Origin", "flv", JoinDouyuUrl(
            PlatformAdapterUtilities.FindFirstString(data, "flv_url"),
            PlatformAdapterUtilities.FindFirstString(data, "flv_live")));
        AddStream(options, "origin", "Origin", "hls", JoinDouyuUrl(
            PlatformAdapterUtilities.FindFirstString(data, "hls_url"),
            PlatformAdapterUtilities.FindFirstString(data, "hls_live")));
        AddStream(options, "origin", "Origin", "rtmp", JoinDouyuUrl(
            PlatformAdapterUtilities.FindFirstString(data, "rtmp_url"),
            PlatformAdapterUtilities.FindFirstString(data, "rtmp_live")));

        AddStream(options, "origin", "Origin", PlatformAdapterUtilities.InferProtocolFromUrl(
                PlatformAdapterUtilities.FindFirstString(data, "stream_url") ?? string.Empty),
            PlatformAdapterUtilities.FindFirstString(data, "stream_url"));

        return options
            .Where(static item => !string.IsNullOrWhiteSpace(item.Url))
            .DistinctBy(static item => item.Url, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void AddStream(
        ICollection<StreamQualityOption> options,
        string qualityKey,
        string qualityName,
        string protocol,
        string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        options.Add(new StreamQualityOption(qualityKey, qualityName, url, protocol, 100));
    }

    private static string? JoinDouyuUrl(string? baseUrl, string? liveName)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(liveName))
        {
            return baseUrl;
        }

        if (liveName.Contains("://", StringComparison.OrdinalIgnoreCase))
        {
            return liveName;
        }

        return $"{baseUrl.TrimEnd('/')}/{liveName.TrimStart('/')}";
    }

    private static string BuildPageUrl(string roomId) => $"https://www.douyu.com/{roomId}";

    private static string? ExtractRoomId(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var trimmedInput = input.Trim().Trim('/');
        if (!Uri.TryCreate(trimmedInput, UriKind.Absolute, out var uri))
        {
            return trimmedInput;
        }

        if (!uri.Host.Contains("douyu.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return uri.Segments
            .Select(static item => item.Trim('/'))
            .FirstOrDefault(static item => !string.IsNullOrWhiteSpace(item));
    }
}
