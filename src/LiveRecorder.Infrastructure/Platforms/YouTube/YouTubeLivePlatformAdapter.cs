using System.Text.Json;
using System.Text.RegularExpressions;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Platforms.Common;
using Microsoft.AspNetCore.WebUtilities;

namespace LiveRecorder.Infrastructure.Platforms.YouTube;

public sealed class YouTubeLivePlatformAdapter : ILivePlatformAdapter
{
    private static readonly Regex VideoIdRegex = new(
        @"^[A-Za-z0-9_-]{11}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly PlatformHttpRequestService _requestService;

    public YouTubeLivePlatformAdapter(PlatformHttpRequestService requestService)
    {
        _requestService = requestService;
    }

    public LivePlatformType PlatformType => LivePlatformType.YouTube;

    public bool CanHandle(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        return input.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
               input.Contains("youtu.be", StringComparison.OrdinalIgnoreCase) ||
               VideoIdRegex.IsMatch(input.Trim());
    }

    public async Task<ParsedLiveRoom> ParseRoomAsync(string input, CancellationToken cancellationToken = default)
    {
        var trimmedInput = input.Trim();
        var videoId = ExtractVideoId(trimmedInput);
        if (!string.IsNullOrWhiteSpace(videoId))
        {
            return new ParsedLiveRoom(
                PlatformType,
                videoId,
                trimmedInput,
                BuildWatchUrl(videoId));
        }

        var response = await _requestService.GetStringAsync(
            PlatformType,
            trimmedInput,
            referer: "https://www.youtube.com/",
            cancellationToken: cancellationToken);
        videoId = ExtractVideoId(response.FinalUri?.AbsoluteUri) ?? ExtractVideoId(response.Body);
        if (string.IsNullOrWhiteSpace(videoId))
        {
            throw new InvalidOperationException("Unable to extract the YouTube video id from the input.");
        }

        return new ParsedLiveRoom(
            PlatformType,
            videoId,
            trimmedInput,
            BuildWatchUrl(videoId));
    }

    public async Task<LiveStatusSnapshot> GetLiveStatusAsync(string roomId, CancellationToken cancellationToken = default)
    {
        var page = await GetWatchPageAsync(roomId, cancellationToken);
        var playerResponse = GetPlayerResponse(page.Body);

        var videoDetails = playerResponse.RootElement.TryGetProperty("videoDetails", out var detailsElement)
            ? detailsElement
            : default;
        var microformat = TryGetNested(playerResponse.RootElement, out var microformatElement, "microformat", "playerMicroformatRenderer")
            ? microformatElement
            : default;
        var thumbnails = PlatformAdapterUtilities.FindFirstObject(videoDetails, "thumbnail");

        var isLive = GetBoolean(videoDetails, "isLive") ||
                     GetBoolean(videoDetails, "isLiveContent") ||
                     GetBoolean(microformat, "isLiveNow") ||
                     page.Body.Contains("\"isLiveNow\":true", StringComparison.OrdinalIgnoreCase);
        var title = PlatformAdapterUtilities.FindFirstString(videoDetails, "title") ??
                    PlatformAdapterUtilities.ExtractMetaContent(page.Body, "og:title", "twitter:title");
        var anchorName = PlatformAdapterUtilities.FindFirstString(videoDetails, "author") ??
                         PlatformAdapterUtilities.FindFirstString(microformat, "ownerChannelName");
        var coverUrl = SelectBestThumbnail(thumbnails) ??
                       PlatformAdapterUtilities.ExtractMetaContent(page.Body, "og:image", "twitter:image");
        var anchorId = PlatformAdapterUtilities.FindFirstString(videoDetails, "channelId");

        return new LiveStatusSnapshot(
            isLive,
            title,
            anchorName,
            anchorId,
            AvatarUrl: null,
            CoverUrl: coverUrl,
            isLive ? 1 : 0,
            isLive ? "live" : "offline");
    }

    public async Task<StreamUrlResult> GetStreamUrlAsync(
        string roomId,
        string? preferredQuality = null,
        CancellationToken cancellationToken = default)
    {
        var page = await GetWatchPageAsync(roomId, cancellationToken);
        var playerResponse = GetPlayerResponse(page.Body);
        var streamingData = playerResponse.RootElement.TryGetProperty("streamingData", out var element)
            ? element
            : throw new InvalidOperationException("YouTube page did not expose a streamingData payload.");

        var hlsManifestUrl = PlatformAdapterUtilities.FindFirstString(streamingData, "hlsManifestUrl");
        var dashManifestUrl = PlatformAdapterUtilities.FindFirstString(streamingData, "dashManifestUrl");
        var selectedUrl = !string.IsNullOrWhiteSpace(hlsManifestUrl) ? hlsManifestUrl : dashManifestUrl;
        if (string.IsNullOrWhiteSpace(selectedUrl))
        {
            throw new InvalidOperationException("YouTube did not return a playable live stream URL.");
        }

        var selectedProtocol = PlatformAdapterUtilities.InferProtocolFromUrl(selectedUrl);
        var selectedQuality = new StreamQualityOption("origin", "Origin", selectedUrl, selectedProtocol, 100);
        var inputHeaders = await _requestService.BuildStreamInputHeadersAsync(
            PlatformType,
            BuildWatchUrl(roomId),
            cancellationToken: cancellationToken);
        return new StreamUrlResult(
            selectedQuality.QualityKey,
            selectedQuality.Protocol,
            selectedQuality.Url,
            inputHeaders,
            [selectedQuality]);
    }

    private Task<PlatformHttpResponse> GetWatchPageAsync(string roomId, CancellationToken cancellationToken)
    {
        return _requestService.GetStringAsync(
            PlatformType,
            BuildWatchUrl(roomId),
            referer: "https://www.youtube.com/",
            cancellationToken: cancellationToken);
    }

    private static JsonDocument GetPlayerResponse(string html)
    {
        var payload = PlatformAdapterUtilities.ExtractJsonObjectAfterMarker(html, "var ytInitialPlayerResponse = ") ??
                      PlatformAdapterUtilities.ExtractJsonObjectAfterMarker(html, "ytInitialPlayerResponse = ") ??
                      PlatformAdapterUtilities.ExtractJsonObjectAfterMarker(html, "\"playerResponse\":");
        var document = PlatformAdapterUtilities.TryParseJson(payload);
        if (document is null)
        {
            throw new InvalidOperationException("Unable to parse the YouTube player response.");
        }

        return document;
    }

    private static string BuildWatchUrl(string videoId) => $"https://www.youtube.com/watch?v={videoId}";

    private static string? ExtractVideoId(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var trimmedInput = input.Trim();
        if (VideoIdRegex.IsMatch(trimmedInput))
        {
            return trimmedInput;
        }

        if (Uri.TryCreate(trimmedInput, UriKind.Absolute, out var uri))
        {
            if (uri.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
            {
                var pathSegment = PlatformAdapterUtilities.ExtractFirstPathSegment(uri);
                if (!string.IsNullOrWhiteSpace(pathSegment) && VideoIdRegex.IsMatch(pathSegment))
                {
                    return pathSegment;
                }
            }

            var query = QueryHelpers.ParseQuery(uri.Query);
            var fromQuery = query.TryGetValue("v", out var videoIdValue)
                ? videoIdValue.ToString()
                : null;
            if (!string.IsNullOrWhiteSpace(fromQuery) && VideoIdRegex.IsMatch(fromQuery))
            {
                return fromQuery;
            }
        }

        var match = Regex.Match(trimmedInput, @"[?&]v=(?<id>[A-Za-z0-9_-]{11})", RegexOptions.CultureInvariant);
        if (match.Success)
        {
            return match.Groups["id"].Value;
        }

        match = Regex.Match(trimmedInput, @"/(?<id>[A-Za-z0-9_-]{11})(?:[/?#]|$)", RegexOptions.CultureInvariant);
        return match.Success ? match.Groups["id"].Value : null;
    }

    private static string? SelectBestThumbnail(JsonElement? thumbnailElement)
    {
        if (!thumbnailElement.HasValue || thumbnailElement.Value.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        if (thumbnailElement.Value.ValueKind == JsonValueKind.Object &&
            thumbnailElement.Value.TryGetProperty("thumbnails", out var thumbnails) &&
            thumbnails.ValueKind == JsonValueKind.Array)
        {
            return thumbnails.EnumerateArray()
                .Select(static item => PlatformAdapterUtilities.FindFirstString(item, "url"))
                .Where(static item => !string.IsNullOrWhiteSpace(item))
                .LastOrDefault();
        }

        return PlatformAdapterUtilities.FindFirstString(thumbnailElement.Value, "url");
    }

    private static bool TryGetNested(JsonElement element, out JsonElement value, params string[] path)
    {
        value = element;
        foreach (var segment in path)
        {
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(segment, out value))
            {
                return false;
            }
        }

        return true;
    }

    private static bool GetBoolean(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(propertyName, out var property))
        {
            return false;
        }

        return property.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => bool.TryParse(property.GetString(), out var value) && value,
            _ => false
        };
    }
}
