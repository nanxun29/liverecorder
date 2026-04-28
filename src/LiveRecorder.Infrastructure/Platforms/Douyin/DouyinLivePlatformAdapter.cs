using System.Text.Json;
using System.Text.RegularExpressions;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Infrastructure.Platforms.Douyin;

public sealed class DouyinLivePlatformAdapter : ILivePlatformAdapter
{
    private static readonly Regex RoomIdRegex = new(
        @"(?<id>\d{8,})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlTitleRegex = new(
        "\"roomStore\":{[\\s\\S]*?\"roomInfo\":{[\\s\\S]*?\"room\":{[\\s\\S]*?\"title\":\"(?<title>[\\s\\S]*?)\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlAnchorRegex = new(
        "\"roomStore\":{[\\s\\S]*?\"roomInfo\":{[\\s\\S]*?\"anchor\":{[\\s\\S]*?\"nickname\":\"(?<nickname>[\\s\\S]*?)\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly DouyinHttpClient _douyinHttpClient;

    public DouyinLivePlatformAdapter(DouyinHttpClient douyinHttpClient)
    {
        _douyinHttpClient = douyinHttpClient;
    }

    public LivePlatformType PlatformType => LivePlatformType.Douyin;

    public bool CanHandle(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        return input.Contains("douyin.com", StringComparison.OrdinalIgnoreCase) ||
               input.Contains("iesdouyin.com", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<ParsedLiveRoom> ParseRoomAsync(string input, CancellationToken cancellationToken = default)
    {
        var trimmedInput = input.Trim();
        if (RoomIdRegex.FullMatch(trimmedInput))
        {
            return new ParsedLiveRoom(PlatformType, trimmedInput, trimmedInput, $"https://live.douyin.com/{trimmedInput}");
        }

        var (finalUri, body) = await _douyinHttpClient.ResolvePageAsync(trimmedInput, cancellationToken);
        var roomId = ExtractRoomId(finalUri?.AbsoluteUri) ?? ExtractRoomId(body);
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new InvalidOperationException("Unable to extract the Douyin live room id from the input.");
        }

        var normalizedUrl = finalUri?.AbsoluteUri ?? $"https://live.douyin.com/{roomId}";
        return new ParsedLiveRoom(PlatformType, roomId, trimmedInput, normalizedUrl);
    }

    private static (string? Anchor, string? Title) TryExtractAnchorAndTitleFromHtml(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !TryGetProperty(root, "data", out var data))
        {
            return (null, null);
        }

        if (data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0)
        {
            data = data[0];
        }

        var json = data.ValueKind == JsonValueKind.String ? data.GetString() : data.GetRawText();
        if (string.IsNullOrWhiteSpace(json))
        {
            return (null, null);
        }
        
        var normalized = Regex.Replace(json, "\\\\{1,7}\"", "\"");
        
        var anchorMatch = HtmlAnchorRegex.Match(normalized);
        var titleMatch = HtmlTitleRegex.Match(normalized);

        return (
            anchorMatch.Success ? anchorMatch.Groups["nickname"].Value : null,
            titleMatch.Success ? titleMatch.Groups["title"].Value : null
        );
    }

    public async Task<LiveStatusSnapshot> GetLiveStatusAsync(string roomId, CancellationToken cancellationToken = default)
    {
        try
        {
            using var document = await _douyinHttpClient.GetRoomEnterAsync(roomId, cancellationToken);
            var room = GetRoomNode(document.RootElement);

            var statusCode = GetInt(room, "status") ?? GetInt(room, "live_status");
            var (anchorMatch, titleMatch) = TryExtractAnchorAndTitleFromHtml(document.RootElement);
            var title = titleMatch ?? GetString(room, "title");
            var anchorName = anchorMatch ?? GetNestedString(room, "owner", "nickname")
                             ?? GetNestedString(room, "anchor", "nickname")
                             ?? GetNestedString(room, "user", "nickname");
            var anchorId = GetAnchorId(room);
            var avatarUrl = GetAvatarUrl(room);
            var coverUrl = GetCoverUrl(room);

            var isLive = statusCode is 1 or 2 || GetInt(room, "live_status") is 1 or 2;
            var pageStatus = await TryDetectLiveStatusFromPageAsync(roomId, cancellationToken);
            if (pageStatus is 1 or 2)
            {
                isLive = true;
                statusCode ??= pageStatus;
            }

            return new LiveStatusSnapshot(isLive, title, anchorName, anchorId, avatarUrl, coverUrl, statusCode, statusCode?.ToString());
        }
        catch (Exception)
        {
            var pageStatus = await TryDetectLiveStatusFromPageAsync(roomId, cancellationToken);
            return new LiveStatusSnapshot(pageStatus is 1 or 2, null, null, null, null, null, pageStatus, pageStatus?.ToString());
        }
    }

    private async Task<int?> TryDetectLiveStatusFromPageAsync(string roomId, CancellationToken cancellationToken)
    {
        try
        {
            var (_, html) = await _douyinHttpClient.ResolvePageAsync(
                $"https://live.douyin.com/{roomId}",
                cancellationToken);

            return DouyinHttpClient.TryExtractLiveStatusIntFromHtml(html);
        }
        catch
        {
            return null;
        }
    }

    public async Task<StreamUrlResult> GetStreamUrlAsync(
        string roomId,
        string? preferredQuality = null,
        CancellationToken cancellationToken = default)
    {
        using var document = await _douyinHttpClient.GetRoomEnterAsync(roomId, cancellationToken);
        var room = GetRoomNode(document.RootElement);
        var streamRoot = TryGetProperty(room, "stream_url", out var streamUrl) ? streamUrl : room;

        var options = ParseStreamDataOptions(streamRoot);
        if (options.Count == 0)
        {
            options = ParseLegacyStreamOptions(streamRoot);
        }

        if (options.Count == 0)
        {
            throw new InvalidOperationException("Douyin did not return any playable stream URL.");
        }

        var ordered = options
            .DistinctBy(static item => $"{item.QualityKey}|{item.Protocol}|{item.Url}")
            .OrderByDescending(static item => item.Rank)
            .ThenBy(static item => item.Protocol.Equals("flv", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ToList();

        var selected = SelectOption(ordered, preferredQuality);
        var inputHeaders = await _douyinHttpClient.GetStreamInputHeadersAsync(roomId, cancellationToken);
        return new StreamUrlResult(
            selected.QualityKey,
            selected.Protocol,
            selected.Url,
            inputHeaders,
            ordered,
            InferVideoCodec(selected));
    }

    private static string? ExtractRoomId(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var liveUrlMatch = Regex.Match(text, @"live\.douyin\.com/(?<id>\d{8,})", RegexOptions.IgnoreCase);
        if (liveUrlMatch.Success)
        {
            return liveUrlMatch.Groups["id"].Value;
        }

        var roomIdFieldMatch = Regex.Match(text, @"room(?:_id|Id)\\?[""=: ]+\\?[""]?(?<id>\d{8,})", RegexOptions.IgnoreCase);
        if (roomIdFieldMatch.Success)
        {
            return roomIdFieldMatch.Groups["id"].Value;
        }

        var genericMatch = RoomIdRegex.Match(text);
        return genericMatch.Success ? genericMatch.Groups["id"].Value : null;
    }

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

    private static List<StreamQualityOption> ParseStreamDataOptions(JsonElement streamRoot)
    {
        if (!TryGetNested(streamRoot, out var streamDataElement, "live_core_sdk_data", "pull_data", "stream_data"))
        {
            return [];
        }

        var rawJson = streamDataElement.ValueKind == JsonValueKind.String
            ? streamDataElement.GetString()
            : streamDataElement.GetRawText();

        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return [];
        }

        using var document = JsonDocument.Parse(rawJson);
        if (!TryGetProperty(document.RootElement, "data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var result = new List<StreamQualityOption>();
        foreach (var qualityNode in data.EnumerateObject())
        {
            var qualityKey = qualityNode.Name;
            var rank = GetQualityRank(qualityKey);
            var flvUrl = GetNestedString(qualityNode.Value, "main", "flv");
            var hlsUrl = GetNestedString(qualityNode.Value, "main", "hls");

            if (!string.IsNullOrWhiteSpace(flvUrl))
            {
                result.Add(new StreamQualityOption(qualityKey, qualityKey, flvUrl, "flv", rank));
            }

            if (!string.IsNullOrWhiteSpace(hlsUrl))
            {
                result.Add(new StreamQualityOption(qualityKey, qualityKey, hlsUrl, "hls", rank));
            }
        }

        return result;
    }

    private static List<StreamQualityOption> ParseLegacyStreamOptions(JsonElement streamRoot)
    {
        var result = new List<StreamQualityOption>();

        if (TryGetProperty(streamRoot, "flv_pull_url", out var flvMap) && flvMap.ValueKind == JsonValueKind.Object)
        {
            foreach (var item in flvMap.EnumerateObject())
            {
                var url = item.Value.GetString();
                if (!string.IsNullOrWhiteSpace(url))
                {
                    result.Add(new StreamQualityOption(item.Name, item.Name, url, "flv", GetQualityRank(item.Name)));
                }
            }
        }

        if (TryGetProperty(streamRoot, "hls_pull_url_map", out var hlsMap) && hlsMap.ValueKind == JsonValueKind.Object)
        {
            foreach (var item in hlsMap.EnumerateObject())
            {
                var url = item.Value.GetString();
                if (!string.IsNullOrWhiteSpace(url))
                {
                    result.Add(new StreamQualityOption(item.Name, item.Name, url, "hls", GetQualityRank(item.Name)));
                }
            }
        }

        return result;
    }

    private static StreamQualityOption SelectOption(IReadOnlyList<StreamQualityOption> options, string? preferredQuality)
    {
        if (!string.IsNullOrWhiteSpace(preferredQuality))
        {
            var normalized = preferredQuality.Trim();
            var matched = options
                .Where(item =>
                    item.QualityKey.Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
                    item.QualityName.Equals(normalized, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(static item => item.Rank)
                .ThenBy(static item => item.Protocol.Equals("flv", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .FirstOrDefault();

            if (matched is not null)
            {
                return matched;
            }
        }

        return options[0];
    }

    private static string InferVideoCodec(StreamQualityOption selected)
    {
        if (selected.Url.Contains("h265", StringComparison.OrdinalIgnoreCase) ||
            selected.Url.Contains("hevc", StringComparison.OrdinalIgnoreCase))
        {
            return "hevc";
        }

        if (selected.Url.Contains("h264", StringComparison.OrdinalIgnoreCase) ||
            selected.Url.Contains("avc", StringComparison.OrdinalIgnoreCase))
        {
            return "h264";
        }

        // Douyin's default web FLV/HLS pull stream is normally AVC/H.264. Keep this
        // explicit so TS recording can safely convert AVC configuration to Annex B.
        return "h264";
    }

    private static int GetQualityRank(string quality)
    {
        if (quality.Equals("origin", StringComparison.OrdinalIgnoreCase))
        {
            return 100;
        }

        if (quality.Contains("full", StringComparison.OrdinalIgnoreCase) ||
            quality.Contains("uhd", StringComparison.OrdinalIgnoreCase))
        {
            return 90;
        }

        if (quality.Contains("hd", StringComparison.OrdinalIgnoreCase))
        {
            return 80;
        }

        if (quality.Contains("sd", StringComparison.OrdinalIgnoreCase))
        {
            return 70;
        }

        return 60;
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    private static bool TryGetNested(JsonElement element, out JsonElement value, params string[] path)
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

    private static int? GetInt(JsonElement element, string name)
    {
        if (!TryGetProperty(element, name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var intValue))
        {
            return intValue;
        }

        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out intValue))
        {
            return intValue;
        }

        return null;
    }

    private static string? GetString(JsonElement element, string name)
    {
        if (!TryGetProperty(element, name, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static string? GetNestedString(JsonElement element, params string[] path)
    {
        if (!TryGetNested(element, out var value, path))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static string? GetCoverUrl(JsonElement room)
    {
        if (!TryGetProperty(room, "cover", out var cover))
        {
            return null;
        }

        if (cover.ValueKind == JsonValueKind.String)
        {
            return cover.GetString();
        }

        if (cover.ValueKind == JsonValueKind.Object &&
            TryGetProperty(cover, "url_list", out var urlList) &&
            urlList.ValueKind == JsonValueKind.Array &&
            urlList.GetArrayLength() > 0 &&
            urlList[0].ValueKind == JsonValueKind.String)
        {
            return urlList[0].GetString();
        }

        return null;
    }

    private static string? GetAvatarUrl(JsonElement room)
    {
        return GetImageUrl(room, "owner", "avatar_thumb")
               ?? GetImageUrl(room, "owner", "avatar_medium")
               ?? GetImageUrl(room, "owner", "avatar_large")
               ?? GetImageUrl(room, "anchor", "avatar_thumb")
               ?? GetImageUrl(room, "anchor", "avatar_medium")
               ?? GetImageUrl(room, "anchor", "avatar_large")
               ?? GetImageUrl(room, "user", "avatar_thumb")
               ?? GetImageUrl(room, "user", "avatar_medium")
               ?? GetImageUrl(room, "user", "avatar_large");
    }

    private static string? GetAnchorId(JsonElement room)
    {
        return GetNestedScalarString(room, "owner", "id_str")
               ?? GetNestedScalarString(room, "owner", "web_rid")
               ?? GetNestedScalarString(room, "owner", "sec_uid")
               ?? GetNestedScalarString(room, "owner", "id")
               ?? GetNestedScalarString(room, "anchor", "id_str")
               ?? GetNestedScalarString(room, "anchor", "web_rid")
               ?? GetNestedScalarString(room, "anchor", "sec_uid")
               ?? GetNestedScalarString(room, "anchor", "id")
               ?? GetNestedScalarString(room, "user", "id_str")
               ?? GetNestedScalarString(room, "user", "sec_uid")
               ?? GetNestedScalarString(room, "user", "id");
    }

    private static string? GetImageUrl(JsonElement element, params string[] path)
    {
        if (!TryGetNested(element, out var value, path))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        if (value.ValueKind == JsonValueKind.Object &&
            TryGetProperty(value, "url_list", out var urlList) &&
            urlList.ValueKind == JsonValueKind.Array &&
            urlList.GetArrayLength() > 0 &&
            urlList[0].ValueKind == JsonValueKind.String)
        {
            return urlList[0].GetString();
        }

        return null;
    }

    private static string? GetNestedScalarString(JsonElement element, params string[] path)
    {
        if (!TryGetNested(element, out var value, path))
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
}

file static class RegexExtensions
{
    public static bool FullMatch(this Regex regex, string input)
    {
        var match = regex.Match(input);
        return match.Success && match.Index == 0 && match.Length == input.Length;
    }
}
