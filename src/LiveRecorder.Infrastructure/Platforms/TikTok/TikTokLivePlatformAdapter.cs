using System.Text.Json;
using System.Text.RegularExpressions;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Platforms.Common;

namespace LiveRecorder.Infrastructure.Platforms.TikTok;

public sealed class TikTokLivePlatformAdapter : ILivePlatformAdapter
{
    private static readonly Regex HandleRegex = new(
        @"@(?<handle>[A-Za-z0-9._-]{2,})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly PlatformHttpRequestService _requestService;

    public TikTokLivePlatformAdapter(PlatformHttpRequestService requestService)
    {
        _requestService = requestService;
    }

    public LivePlatformType PlatformType => LivePlatformType.TikTok;

    public bool CanHandle(string input) =>
        !string.IsNullOrWhiteSpace(input) &&
        (input.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase) ||
         input.Contains("vt.tiktok.com", StringComparison.OrdinalIgnoreCase) ||
         HandleRegex.IsMatch(input));

    public async Task<ParsedLiveRoom> ParseRoomAsync(string input, CancellationToken cancellationToken = default)
    {
        var handle = ExtractHandle(input);
        if (string.IsNullOrWhiteSpace(handle))
        {
            var response = await _requestService.GetStringAsync(
                PlatformType,
                input.Trim(),
                referer: "https://www.tiktok.com/",
                cancellationToken: cancellationToken);
            handle = ExtractHandle(response.FinalUri?.AbsoluteUri) ?? ExtractHandle(response.Body);
        }

        if (string.IsNullOrWhiteSpace(handle))
        {
            throw new InvalidOperationException("Unable to extract the TikTok live handle from the input.");
        }

        return new ParsedLiveRoom(
            PlatformType,
            handle,
            input.Trim(),
            BuildPageUrl(handle));
    }

    public async Task<LiveStatusSnapshot> GetLiveStatusAsync(string roomId, CancellationToken cancellationToken = default)
    {
        var page = await _requestService.GetStringAsync(
            PlatformType,
            BuildPageUrl(roomId),
            referer: "https://www.tiktok.com/",
            cancellationToken: cancellationToken);
        var options = ExtractStreamOptions(page.Body);
        var title = PlatformAdapterUtilities.ExtractMetaContent(page.Body, "og:title", "twitter:title");
        var anchorName = PlatformAdapterUtilities.ExtractMetaContent(page.Body, "og:description") ??
                         $"@{roomId}";
        var cover = PlatformAdapterUtilities.ExtractMetaContent(page.Body, "og:image", "twitter:image");
        var isLive = options.Count > 0 || page.Body.Contains("\"isLive\":true", StringComparison.OrdinalIgnoreCase);

        return new LiveStatusSnapshot(
            isLive,
            title,
            anchorName,
            $"@{roomId}",
            AvatarUrl: null,
            CoverUrl: cover,
            isLive ? 1 : 0,
            isLive ? "live" : "offline");
    }

    public async Task<StreamUrlResult> GetStreamUrlAsync(
        string roomId,
        string? preferredQuality = null,
        CancellationToken cancellationToken = default)
    {
        var page = await _requestService.GetStringAsync(
            PlatformType,
            BuildPageUrl(roomId),
            referer: "https://www.tiktok.com/",
            cancellationToken: cancellationToken);
        var options = ExtractStreamOptions(page.Body);
        if (options.Count == 0)
        {
            throw new InvalidOperationException("TikTok did not return any playable stream URL.");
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

    private static IReadOnlyList<StreamQualityOption> ExtractStreamOptions(string html)
    {
        var options = new List<StreamQualityOption>();
        var scriptPayload = PlatformAdapterUtilities.ExtractScriptTagJsonById(html, "SIGI_STATE") ??
                            PlatformAdapterUtilities.ExtractScriptTagJsonById(html, "__UNIVERSAL_DATA_FOR_REHYDRATION__");
        using var scriptDocument = PlatformAdapterUtilities.TryParseJson(scriptPayload);
        if (scriptDocument is not null)
        {
            var hlsUrl = PlatformAdapterUtilities.FindFirstString(scriptDocument.RootElement, "hls_pull_url");
            var flvUrl = PlatformAdapterUtilities.FindFirstString(scriptDocument.RootElement, "flv_pull_url");

            if (!string.IsNullOrWhiteSpace(flvUrl))
            {
                options.Add(new StreamQualityOption("origin", "Origin", flvUrl, "flv", 100));
            }

            if (!string.IsNullOrWhiteSpace(hlsUrl))
            {
                options.Add(new StreamQualityOption("origin", "Origin", hlsUrl, "hls", 90));
            }
        }

        foreach (var url in PlatformAdapterUtilities.ExtractPlayableUrls(html, ".m3u8"))
        {
            options.Add(new StreamQualityOption("origin", "Origin", url, "hls", 90));
        }

        foreach (var url in PlatformAdapterUtilities.ExtractPlayableUrls(html, ".flv"))
        {
            options.Add(new StreamQualityOption("origin", "Origin", url, "flv", 100));
        }

        return options
            .DistinctBy(static item => item.Url, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(static item => item.Rank)
            .ToList();
    }

    private static string BuildPageUrl(string handle) => $"https://www.tiktok.com/@{handle}/live";

    private static string? ExtractHandle(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var match = HandleRegex.Match(value);
        return match.Success ? match.Groups["handle"].Value : null;
    }
}
