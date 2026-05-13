using System.Text.Json;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Platforms.Common;

namespace LiveRecorder.Infrastructure.Platforms.Huya;

public sealed class HuyaLivePlatformAdapter : ILivePlatformAdapter
{
    private readonly PlatformHttpRequestService _requestService;

    public HuyaLivePlatformAdapter(PlatformHttpRequestService requestService)
    {
        _requestService = requestService;
    }

    public LivePlatformType PlatformType => LivePlatformType.Huya;

    public bool CanHandle(string input) =>
        !string.IsNullOrWhiteSpace(input) &&
        (input.Contains("huya.com", StringComparison.OrdinalIgnoreCase) || !Uri.IsWellFormedUriString(input, UriKind.Absolute));

    public Task<ParsedLiveRoom> ParseRoomAsync(string input, CancellationToken cancellationToken = default)
    {
        var roomId = ExtractRoomId(input);
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new InvalidOperationException("Unable to extract the Huya room id from the input.");
        }

        return Task.FromResult(new ParsedLiveRoom(
            PlatformType,
            roomId,
            input.Trim(),
            BuildPageUrl(roomId)));
    }

    public async Task<LiveStatusSnapshot> GetLiveStatusAsync(string roomId, CancellationToken cancellationToken = default)
    {
        using var document = await GetProfileDocumentAsync(roomId, cancellationToken);
        var root = document.RootElement;
        var title = PlatformAdapterUtilities.FindFirstString(root, "introduction", "roomName");
        var anchorName = PlatformAdapterUtilities.FindFirstString(root, "nick", "screenName");
        var anchorId = PlatformAdapterUtilities.FindFirstString(root, "profileRoom", "uid") ??
                       PlatformAdapterUtilities.FindFirstString(root, "uid");
        var avatar = PlatformAdapterUtilities.FindFirstString(root, "avatar180", "avatar");
        var cover = PlatformAdapterUtilities.FindFirstString(root, "screenshot", "gameLiveScreenshot");
        var liveStatus = PlatformAdapterUtilities.FindFirstInt(root, "liveStatus", "status");
        var options = ParseStreamOptions(root);
        var isLive = options.Count > 0 || liveStatus is 1 or 2;

        return new LiveStatusSnapshot(
            isLive,
            title,
            anchorName,
            anchorId,
            avatar,
            cover,
            liveStatus ?? (isLive ? 1 : 0),
            liveStatus?.ToString() ?? (isLive ? "live" : "offline"));
    }

    public async Task<StreamUrlResult> GetStreamUrlAsync(
        string roomId,
        string? preferredQuality = null,
        CancellationToken cancellationToken = default)
    {
        using var document = await GetProfileDocumentAsync(roomId, cancellationToken);
        var options = ParseStreamOptions(document.RootElement);
        if (options.Count == 0)
        {
            var page = await _requestService.GetStringAsync(
                PlatformType,
                BuildPageUrl(roomId),
                referer: "https://www.huya.com/",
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
            throw new InvalidOperationException("Huya did not return any playable stream URL.");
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

    private Task<JsonDocument> GetProfileDocumentAsync(string roomId, CancellationToken cancellationToken)
    {
        return _requestService.GetJsonAsync(
            PlatformType,
            $"https://mp.huya.com/cache.php?m=Live&do=profileRoom&roomid={Uri.EscapeDataString(roomId)}",
            referer: BuildPageUrl(roomId),
            cancellationToken: cancellationToken);
    }

    private static List<StreamQualityOption> ParseStreamOptions(JsonElement root)
    {
        var streamInfoList = PlatformAdapterUtilities.FindFirstObject(root, "gameStreamInfoList") ??
                             PlatformAdapterUtilities.FindFirstObject(root, "streamInfoList");
        if (!streamInfoList.HasValue || streamInfoList.Value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var options = new List<StreamQualityOption>();
        foreach (var stream in streamInfoList.Value.EnumerateArray())
        {
            var streamName = PlatformAdapterUtilities.FindFirstString(stream, "sStreamName");
            if (string.IsNullOrWhiteSpace(streamName))
            {
                continue;
            }

            var qualityName = PlatformAdapterUtilities.FindFirstString(stream, "sDisplayName", "iBitRate") ?? "origin";
            var qualityKey = MapQualityKey(qualityName);

            var flvUrl = BuildUrl(
                PlatformAdapterUtilities.FindFirstString(stream, "sFlvUrl"),
                streamName,
                PlatformAdapterUtilities.FindFirstString(stream, "sFlvUrlSuffix"),
                PlatformAdapterUtilities.FindFirstString(stream, "sFlvAntiCode"));
            if (!string.IsNullOrWhiteSpace(flvUrl))
            {
                options.Add(new StreamQualityOption(
                    qualityKey,
                    qualityName,
                    flvUrl,
                    "flv",
                    PlatformAdapterUtilities.GetQualityRank(qualityKey)));
            }

            var hlsUrl = BuildUrl(
                PlatformAdapterUtilities.FindFirstString(stream, "sHlsUrl"),
                streamName,
                PlatformAdapterUtilities.FindFirstString(stream, "sHlsUrlSuffix"),
                PlatformAdapterUtilities.FindFirstString(stream, "sHlsAntiCode"));
            if (!string.IsNullOrWhiteSpace(hlsUrl))
            {
                options.Add(new StreamQualityOption(
                    qualityKey,
                    qualityName,
                    hlsUrl,
                    "hls",
                    PlatformAdapterUtilities.GetQualityRank(qualityKey) - 5));
            }
        }

        return options
            .DistinctBy(static item => item.Url, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(static item => item.Rank)
            .ToList();
    }

    private static string? BuildUrl(string? baseUrl, string? streamName, string? suffix, string? query)
    {
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(streamName) || string.IsNullOrWhiteSpace(suffix))
        {
            return null;
        }

        var url = $"{baseUrl.TrimEnd('/')}/{streamName}.{suffix.TrimStart('.')}";
        return string.IsNullOrWhiteSpace(query) ? url : $"{url}?{query.TrimStart('?')}";
    }

    private static string MapQualityKey(string qualityName)
    {
        var normalized = qualityName.Trim();
        if (normalized.Contains("蓝光", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("1080", StringComparison.OrdinalIgnoreCase))
        {
            return "FULL_HD";
        }

        if (normalized.Contains("超清", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("高清", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("720", StringComparison.OrdinalIgnoreCase))
        {
            return "HD";
        }

        if (normalized.Contains("标清", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("流畅", StringComparison.OrdinalIgnoreCase))
        {
            return "SD";
        }

        return "origin";
    }

    private static string BuildPageUrl(string roomId) => $"https://www.huya.com/{roomId}";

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

        if (!uri.Host.Contains("huya.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return uri.Segments
            .Select(static item => item.Trim('/'))
            .FirstOrDefault(static item => !string.IsNullOrWhiteSpace(item));
    }
}
