using System.Security.Claims;
using System.Text.Json;

namespace LiveRecorder.Infrastructure.Security;

/// <summary>
/// Reads claims by configurable path, supporting nested JSON claims such as Keycloak's
/// <c>realm_access.roles</c> and both array and delimited string group values.
/// </summary>
internal static class OAuthClaimReader
{
    public static string? ReadString(IEnumerable<Claim> claims, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var values = ReadValues(claims, path);
        return values.FirstOrDefault(static item => !string.IsNullOrWhiteSpace(item));
    }

    public static IReadOnlyList<string> ReadValues(IEnumerable<Claim> claims, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return [];
        }

        var claimList = claims as IList<Claim> ?? claims.ToList();
        var trimmedPath = path.Trim();
        var results = new List<string>();

        foreach (var claim in claimList)
        {
            if (string.Equals(claim.Type, trimmedPath, StringComparison.OrdinalIgnoreCase))
            {
                AddValue(results, claim.Value);
                continue;
            }

            if (!trimmedPath.Contains('.'))
            {
                continue;
            }

            var segments = trimmedPath.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (segments.Length < 2 ||
                !string.Equals(claim.Type, segments[0], StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var nested = NavigateJson(claim.Value, segments.Skip(1).ToArray());
            if (nested is not null)
            {
                AddValue(results, nested);
            }
        }

        return results
            .Select(static item => item.Trim())
            .Where(static item => item.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string? NavigateJson(string? json, IReadOnlyList<string> segments)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var current = document.RootElement;
            foreach (var segment in segments)
            {
                if (current.ValueKind != JsonValueKind.Object ||
                    !current.TryGetProperty(segment, out var next))
                {
                    return null;
                }

                current = next;
            }

            return current.ValueKind == JsonValueKind.Array
                ? string.Join(',', current.EnumerateArray().Select(static item => item.ToString()))
                : current.ToString();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void AddValue(List<string> results, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        // Group claims are commonly a JSON array or a space/comma separated string.
        var trimmed = value.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
        {
            try
            {
                using var document = JsonDocument.Parse(trimmed);
                if (document.RootElement.ValueKind == JsonValueKind.Array)
                {
                    results.AddRange(document.RootElement.EnumerateArray().Select(static item => item.ToString()));
                    return;
                }
            }
            catch (JsonException)
            {
                // Fall through to delimiter splitting.
            }
        }

        if (trimmed.Contains(','))
        {
            results.AddRange(trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            return;
        }

        results.Add(trimmed);
    }
}
