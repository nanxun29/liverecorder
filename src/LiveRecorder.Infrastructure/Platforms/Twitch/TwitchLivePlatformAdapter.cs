using System.Text.Json;
using System.Text.RegularExpressions;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Platforms.Common;

namespace LiveRecorder.Infrastructure.Platforms.Twitch;

public sealed class TwitchLivePlatformAdapter : ILivePlatformAdapter
{
    private const string ClientId = "kimne78kx3ncx6brgo4mv6wki5h1ko";

    private static readonly Regex LoginRegex = new(
        @"^(?<login>[A-Za-z0-9_]{3,25})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly PlatformHttpRequestService _requestService;

    public TwitchLivePlatformAdapter(PlatformHttpRequestService requestService)
    {
        _requestService = requestService;
    }

    public LivePlatformType PlatformType => LivePlatformType.Twitch;

    public bool CanHandle(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        return input.Contains("twitch.tv", StringComparison.OrdinalIgnoreCase) ||
               LoginRegex.IsMatch(input.Trim());
    }

    public async Task<ParsedLiveRoom> ParseRoomAsync(string input, CancellationToken cancellationToken = default)
    {
        var login = ExtractLogin(input);
        if (string.IsNullOrWhiteSpace(login))
        {
            var response = await _requestService.GetStringAsync(
                PlatformType,
                input.Trim(),
                referer: "https://www.twitch.tv/",
                cancellationToken: cancellationToken);
            login = ExtractLogin(response.FinalUri?.AbsoluteUri);
        }

        if (string.IsNullOrWhiteSpace(login))
        {
            throw new InvalidOperationException("Unable to extract the Twitch channel login from the input.");
        }

        return new ParsedLiveRoom(
            PlatformType,
            login,
            input.Trim(),
            BuildChannelUrl(login));
    }

    public async Task<LiveStatusSnapshot> GetLiveStatusAsync(string roomId, CancellationToken cancellationToken = default)
    {
        var payload = await ExecuteGraphQlAsync(
            operationName: "StreamMetadata",
            query: """
query StreamMetadata($login: String!) {
  user(login: $login) {
    id
    login
    displayName
    profileImageURL(width: 300)
    stream {
      id
      type
      title
      previewImageURL(width: 1920, height: 1080)
    }
  }
}
""",
            variables: new { login = roomId },
            cancellationToken);

        var user = payload.RootElement.TryGetProperty("data", out var dataElement) &&
                   dataElement.TryGetProperty("user", out var userElement)
            ? userElement
            : default;
        if (user.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException($"Twitch channel '{roomId}' was not found.");
        }

        var stream = user.TryGetProperty("stream", out var streamElement) ? streamElement : default;
        var isLive = stream.ValueKind == JsonValueKind.Object &&
                     stream.TryGetProperty("type", out var typeElement) &&
                     string.Equals(typeElement.GetString(), "live", StringComparison.OrdinalIgnoreCase);

        return new LiveStatusSnapshot(
            isLive,
            isLive ? PlatformAdapterUtilities.FindFirstString(stream, "title") : null,
            PlatformAdapterUtilities.FindFirstString(user, "displayName"),
            PlatformAdapterUtilities.FindFirstString(user, "id"),
            PlatformAdapterUtilities.FindFirstString(user, "profileImageURL"),
            isLive ? PlatformAdapterUtilities.FindFirstString(stream, "previewImageURL") : null,
            isLive ? 1 : 0,
            isLive ? "live" : "offline");
    }

    public async Task<StreamUrlResult> GetStreamUrlAsync(
        string roomId,
        string? preferredQuality = null,
        CancellationToken cancellationToken = default)
    {
        var payload = await ExecuteGraphQlAsync(
            operationName: "PlaybackAccessToken",
            query: """
query PlaybackAccessToken($login: String!) {
  streamPlaybackAccessToken(
    channelName: $login
    params: {
      platform: "web"
      playerBackend: "mediaplayer"
      playerType: "site"
    }
  ) {
    value
    signature
  }
}
""",
            variables: new { login = roomId },
            cancellationToken);

        if (!payload.RootElement.TryGetProperty("data", out var dataElement) ||
            !dataElement.TryGetProperty("streamPlaybackAccessToken", out var tokenElement))
        {
            throw new InvalidOperationException("Twitch did not return a playback access token.");
        }

        var token = PlatformAdapterUtilities.FindFirstString(tokenElement, "value");
        var signature = PlatformAdapterUtilities.FindFirstString(tokenElement, "signature");
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(signature))
        {
            throw new InvalidOperationException("Twitch returned an empty playback access token.");
        }

        var url = $"https://usher.ttvnw.net/api/channel/hls/{roomId}.m3u8" +
                  $"?allow_source=true&allow_audio_only=true&fast_bread=true&player_backend=mediaplayer" +
                  $"&playlist_include_framerate=true&reassignments_supported=true" +
                  $"&sig={Uri.EscapeDataString(signature)}&token={Uri.EscapeDataString(token)}";

        var selected = new StreamQualityOption("origin", "Origin", url, "hls", 100);
        var inputHeaders = await _requestService.BuildStreamInputHeadersAsync(
            PlatformType,
            BuildChannelUrl(roomId),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Client-Id"] = ClientId,
                ["Origin"] = "https://www.twitch.tv"
            },
            cancellationToken);
        return new StreamUrlResult(
            selected.QualityKey,
            selected.Protocol,
            selected.Url,
            inputHeaders,
            [selected]);
    }

    private async Task<JsonDocument> ExecuteGraphQlAsync(
        string operationName,
        string query,
        object variables,
        CancellationToken cancellationToken)
    {
        var response = await _requestService.SendJsonAsync(
            PlatformType,
            "https://gql.twitch.tv/gql",
            new
            {
                operationName,
                query,
                variables
            },
            referer: "https://www.twitch.tv/",
            additionalHeaders: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Client-Id"] = ClientId
            },
            cancellationToken: cancellationToken);
        return JsonDocument.Parse(response.Body);
    }

    private static string BuildChannelUrl(string login) => $"https://www.twitch.tv/{login}";

    private static string? ExtractLogin(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var trimmedInput = input.Trim().Trim('/');
        var directMatch = LoginRegex.Match(trimmedInput);
        if (directMatch.Success)
        {
            return directMatch.Groups["login"].Value.ToLowerInvariant();
        }

        if (!Uri.TryCreate(trimmedInput, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (!uri.Host.Contains("twitch.tv", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var login = PlatformAdapterUtilities.ExtractFirstPathSegment(uri);
        if (string.IsNullOrWhiteSpace(login))
        {
            return null;
        }

        if (string.Equals(login, "directory", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(login, "videos", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return login.ToLowerInvariant();
    }
}
