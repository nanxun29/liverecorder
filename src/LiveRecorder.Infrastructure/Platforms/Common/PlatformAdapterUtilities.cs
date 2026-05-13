using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiveRecorder.Application.Abstractions.Platforms;

namespace LiveRecorder.Infrastructure.Platforms.Common;

internal static class PlatformAdapterUtilities
{
    private static readonly Regex MetaTagRegex = new(
        "<meta[^>]+(?:property|name)=[\"'](?<name>[^\"']+)[\"'][^>]+content=[\"'](?<content>[^\"']+)[\"'][^>]*>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex UrlRegex = new(
        @"https?:\\?/\\?/[^""'<>\\\s]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string? ExtractMetaContent(string html, params string[] names)
    {
        foreach (Match match in MetaTagRegex.Matches(html))
        {
            var name = WebUtility.HtmlDecode(match.Groups["name"].Value);
            if (names.Any(candidate => string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase)))
            {
                return WebUtility.HtmlDecode(match.Groups["content"].Value);
            }
        }

        return null;
    }

    public static string DecodeEscapedPayload(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var normalized = value
            .Replace("\\u002F", "/", StringComparison.OrdinalIgnoreCase)
            .Replace("\\/", "/", StringComparison.Ordinal)
            .Replace("&amp;", "&", StringComparison.OrdinalIgnoreCase);

        try
        {
            return Regex.Unescape(normalized);
        }
        catch
        {
            return normalized;
        }
    }

    public static List<string> ExtractPlayableUrls(string html, params string[] requiredFragments)
    {
        var urls = UrlRegex.Matches(html)
            .Select(static match => DecodeEscapedPayload(match.Value))
            .Where(url => requiredFragments.Length == 0 ||
                          requiredFragments.Any(fragment => url.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return urls;
    }

    public static string? ExtractJsonObjectAfterMarker(string html, string marker)
    {
        var markerIndex = html.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            return null;
        }

        var objectStart = html.IndexOf('{', markerIndex + marker.Length);
        if (objectStart < 0)
        {
            return null;
        }

        return ExtractBalancedBlock(html, objectStart, '{', '}');
    }

    public static string? ExtractJsonArrayAfterMarker(string html, string marker)
    {
        var markerIndex = html.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            return null;
        }

        var arrayStart = html.IndexOf('[', markerIndex + marker.Length);
        if (arrayStart < 0)
        {
            return null;
        }

        return ExtractBalancedBlock(html, arrayStart, '[', ']');
    }

    public static string? ExtractScriptTagJsonById(string html, string id)
    {
        var pattern = $"""<script[^>]+id=["']{Regex.Escape(id)}["'][^>]*>(?<json>[\s\S]*?)</script>""";
        var match = Regex.Match(html, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? match.Groups["json"].Value.Trim() : null;
    }

    public static JsonDocument? TryParseJson(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(payload);
        }
        catch
        {
            return null;
        }
    }

    public static string? FindFirstString(JsonElement element, params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            var result = FindFirstString(element, propertyName);
            if (!string.IsNullOrWhiteSpace(result))
            {
                return result;
            }
        }

        return null;
    }

    public static string? FindFirstString(JsonElement element, string propertyName)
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

                var nested = FindFirstString(property.Value, propertyName);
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
                var nested = FindFirstString(item, propertyName);
                if (!string.IsNullOrWhiteSpace(nested))
                {
                    return nested;
                }
            }
        }

        return null;
    }

    public static int? FindFirstInt(JsonElement element, params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            var result = FindFirstInt(element, propertyName);
            if (result.HasValue)
            {
                return result;
            }
        }

        return null;
    }

    public static int? FindFirstInt(JsonElement element, string propertyName)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out var intValue))
                    {
                        return intValue;
                    }

                    if (property.Value.ValueKind == JsonValueKind.String &&
                        int.TryParse(property.Value.GetString(), out intValue))
                    {
                        return intValue;
                    }
                }

                var nested = FindFirstInt(property.Value, propertyName);
                if (nested.HasValue)
                {
                    return nested;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var nested = FindFirstInt(item, propertyName);
                if (nested.HasValue)
                {
                    return nested;
                }
            }
        }

        return null;
    }

    public static JsonElement? FindFirstObject(JsonElement element, string propertyName)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    return property.Value;
                }

                var nested = FindFirstObject(property.Value, propertyName);
                if (nested.HasValue)
                {
                    return nested;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var nested = FindFirstObject(item, propertyName);
                if (nested.HasValue)
                {
                    return nested;
                }
            }
        }

        return null;
    }

    public static StreamQualityOption SelectQuality(IReadOnlyList<StreamQualityOption> options, string? preferredQuality)
    {
        if (!string.IsNullOrWhiteSpace(preferredQuality))
        {
            var normalized = preferredQuality.Trim();
            var exact = options
                .Where(item =>
                    item.QualityKey.Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
                    item.QualityName.Equals(normalized, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(static item => item.Rank)
                .FirstOrDefault();
            if (exact is not null)
            {
                return exact;
            }
        }

        return options
            .OrderByDescending(static item => item.Rank)
            .First();
    }

    public static int GetQualityRank(string? qualityLabel)
    {
        if (string.IsNullOrWhiteSpace(qualityLabel))
        {
            return 50;
        }

        var normalized = qualityLabel.Trim().ToLowerInvariant();
        return normalized switch
        {
            "origin" or "source" or "raw" or "uhd" or "4k" => 100,
            "full_hd" or "fullhd" or "fhd" or "1080p" => 90,
            "hd" or "720p" => 80,
            "sd" or "540p" or "480p" => 70,
            "ld" or "360p" => 60,
            _ when normalized.Contains("origin", StringComparison.Ordinal) => 100,
            _ when normalized.Contains("1080", StringComparison.Ordinal) => 90,
            _ when normalized.Contains("720", StringComparison.Ordinal) => 80,
            _ when normalized.Contains("540", StringComparison.Ordinal) => 70,
            _ when normalized.Contains("480", StringComparison.Ordinal) => 70,
            _ when normalized.Contains("360", StringComparison.Ordinal) => 60,
            _ => 50
        };
    }

    public static string InferProtocolFromUrl(string url)
    {
        if (url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
        {
            return "hls";
        }

        if (url.Contains(".mpd", StringComparison.OrdinalIgnoreCase))
        {
            return "dash";
        }

        if (url.Contains(".flv", StringComparison.OrdinalIgnoreCase))
        {
            return "flv";
        }

        return "http";
    }

    public static string? ExtractFirstPathSegment(Uri uri, int index = 0)
    {
        return uri.Segments
            .Select(static item => item.Trim('/'))
            .Where(static item => !string.IsNullOrWhiteSpace(item))
            .Skip(index)
            .FirstOrDefault();
    }

    private static string? ExtractBalancedBlock(string html, int startIndex, char openChar, char closeChar)
    {
        var depth = 0;
        var inString = false;
        var escaped = false;

        for (var index = startIndex; index < html.Length; index++)
        {
            var character = html[index];

            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                    continue;
                }

                if (character == '\\')
                {
                    escaped = true;
                }
                else if (character == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (character == '"')
            {
                inString = true;
                continue;
            }

            if (character == openChar)
            {
                depth++;
            }
            else if (character == closeChar)
            {
                depth--;
                if (depth == 0)
                {
                    return html[startIndex..(index + 1)];
                }
            }
        }

        return null;
    }

    private static string? ReadScalarString(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetRawText(),
            JsonValueKind.True => bool.TrueString.ToLowerInvariant(),
            JsonValueKind.False => bool.FalseString.ToLowerInvariant(),
            _ => null
        };
    }
}
