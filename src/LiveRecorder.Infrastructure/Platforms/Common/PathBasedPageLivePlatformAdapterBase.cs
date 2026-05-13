using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Infrastructure.Platforms.Common;

public abstract class PathBasedPageLivePlatformAdapterBase : ILivePlatformAdapter
{
    private readonly PlatformHttpRequestService _requestService;

    protected PathBasedPageLivePlatformAdapterBase(PlatformHttpRequestService requestService)
    {
        _requestService = requestService;
    }

    public abstract LivePlatformType PlatformType { get; }

    protected abstract IReadOnlyList<string> SupportedHosts { get; }

    protected abstract string PlatformRootUrl { get; }

    public bool CanHandle(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        if (TryExtractRoomId(input, out _))
        {
            return true;
        }

        return SupportedHosts.Any(host => input.Contains(host, StringComparison.OrdinalIgnoreCase));
    }

    public virtual async Task<ParsedLiveRoom> ParseRoomAsync(string input, CancellationToken cancellationToken = default)
    {
        if (TryExtractRoomId(input, out var roomId))
        {
            return new ParsedLiveRoom(PlatformType, roomId, input.Trim(), BuildPageUrl(roomId));
        }

        var response = await _requestService.GetStringAsync(
            PlatformType,
            input.Trim(),
            referer: PlatformRootUrl,
            cancellationToken: cancellationToken);
        roomId = response.FinalUri is not null && TryExtractRoomId(response.FinalUri.AbsoluteUri, out var resolvedRoomId)
            ? resolvedRoomId
            : TryExtractRoomId(response.Body, out var bodyRoomId)
                ? bodyRoomId
                : null;
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new InvalidOperationException($"Unable to extract the {PlatformType} room id from the input.");
        }

        return new ParsedLiveRoom(
            PlatformType,
            roomId,
            input.Trim(),
            response.FinalUri?.AbsoluteUri ?? BuildPageUrl(roomId));
    }

    public virtual async Task<LiveStatusSnapshot> GetLiveStatusAsync(string roomId, CancellationToken cancellationToken = default)
    {
        var pageUrl = BuildPageUrl(roomId);
        var response = await _requestService.GetStringAsync(
            PlatformType,
            pageUrl,
            referer: PlatformRootUrl,
            cancellationToken: cancellationToken);
        var options = ExtractStreamOptions(response.Body);
        var isLive = options.Count > 0;
        return new LiveStatusSnapshot(
            isLive,
            ExtractTitle(response.Body),
            ExtractAnchorName(response.Body),
            roomId,
            ExtractAvatarUrl(response.Body),
            ExtractCoverUrl(response.Body),
            isLive ? 1 : 0,
            isLive ? "live" : "offline");
    }

    public virtual async Task<StreamUrlResult> GetStreamUrlAsync(
        string roomId,
        string? preferredQuality = null,
        CancellationToken cancellationToken = default)
    {
        var pageUrl = BuildPageUrl(roomId);
        var response = await _requestService.GetStringAsync(
            PlatformType,
            pageUrl,
            referer: PlatformRootUrl,
            cancellationToken: cancellationToken);
        var options = ExtractStreamOptions(response.Body);
        if (options.Count == 0)
        {
            throw new InvalidOperationException($"{PlatformType} did not return any playable stream URL.");
        }

        var selected = PlatformAdapterUtilities.SelectQuality(options, preferredQuality);
        var inputHeaders = await _requestService.BuildStreamInputHeadersAsync(
            PlatformType,
            pageUrl,
            cancellationToken: cancellationToken);
        return new StreamUrlResult(
            selected.QualityKey,
            selected.Protocol,
            selected.Url,
            inputHeaders,
            options);
    }

    protected virtual string BuildPageUrl(string roomId) => $"{PlatformRootUrl.TrimEnd('/')}/{roomId.TrimStart('/')}";

    protected virtual string? ExtractTitle(string html) =>
        PlatformAdapterUtilities.ExtractMetaContent(html, "og:title", "twitter:title", "title");

    protected virtual string? ExtractAnchorName(string html) =>
        PlatformAdapterUtilities.ExtractMetaContent(html, "author", "profile:username");

    protected virtual string? ExtractAvatarUrl(string html) => null;

    protected virtual string? ExtractCoverUrl(string html) =>
        PlatformAdapterUtilities.ExtractMetaContent(html, "og:image", "twitter:image");

    protected virtual IReadOnlyList<StreamQualityOption> ExtractStreamOptions(string html)
    {
        var options = new List<StreamQualityOption>();
        foreach (var url in PlatformAdapterUtilities.ExtractPlayableUrls(html, ".m3u8"))
        {
            options.Add(new StreamQualityOption("origin", "Origin", url, "hls", 100));
        }

        foreach (var url in PlatformAdapterUtilities.ExtractPlayableUrls(html, ".flv"))
        {
            options.Add(new StreamQualityOption("origin", "Origin", url, "flv", 100));
        }

        return options
            .DistinctBy(static item => item.Url, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    protected virtual bool TryExtractRoomId(string input, out string roomId)
    {
        roomId = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        if (!Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!SupportedHosts.Any(host => uri.Host.Contains(host, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        roomId = uri.AbsolutePath.Trim('/');
        return !string.IsNullOrWhiteSpace(roomId);
    }
}
