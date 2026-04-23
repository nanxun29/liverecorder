using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Platforms.Bilibili;

public sealed class BilibiliWbiSigner
{
    private static readonly byte[] KeyMap =
    [
        46, 47, 18, 2, 53, 8, 23, 32, 15, 50, 10, 31, 58, 3, 45, 35,
        27, 43, 5, 49, 33, 9, 42, 19, 29, 28, 14, 39, 12, 38, 41, 13,
        37, 48, 7, 16, 24, 55, 40, 61, 26, 17, 0, 1, 60, 51, 30, 4,
        22, 25, 54, 21, 56, 59, 6, 63, 57, 62, 11, 36, 20, 34, 44, 52
    ];

    private static readonly TimeSpan KeyRefreshInterval = TimeSpan.FromHours(4);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<BilibiliWbiSigner> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string? _key;
    private DateTimeOffset _lastUpdatedAt = DateTimeOffset.MinValue;

    public BilibiliWbiSigner(
        IHttpClientFactory httpClientFactory,
        ILogger<BilibiliWbiSigner> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<IReadOnlyList<KeyValuePair<string, string>>> SignAsync(
        IEnumerable<KeyValuePair<string, string?>> queryParameters,
        CancellationToken cancellationToken = default)
    {
        await EnsureKeyAsync(cancellationToken);
        var key = _key ?? throw new InvalidOperationException("Bilibili WBI key is not available.");
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();

        var sanitized = queryParameters
            .Select(static item => new KeyValuePair<string, string>(
                item.Key,
                SanitizeValue(item.Value)))
            .Append(new KeyValuePair<string, string>("wts", timestamp))
            .OrderBy(static item => item.Key, StringComparer.Ordinal)
            .ToArray();

        using var formContent = new FormUrlEncodedContent(sanitized);
        var encoded = await formContent.ReadAsStringAsync(cancellationToken);
        var hashBytes = MD5.HashData(Encoding.UTF8.GetBytes(encoded + key));
        var signature = Convert.ToHexString(hashBytes).ToLowerInvariant();

        return sanitized
            .Append(new KeyValuePair<string, string>("w_rid", signature))
            .ToArray();
    }

    private async Task EnsureKeyAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(_key) &&
            _lastUpdatedAt + KeyRefreshInterval > DateTimeOffset.UtcNow)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!string.IsNullOrWhiteSpace(_key) &&
                _lastUpdatedAt + KeyRefreshInterval > DateTimeOffset.UtcNow)
            {
                return;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.bilibili.com/x/web-interface/nav");
            BilibiliRequestDefaults.Apply(request);

            using var response = await _httpClientFactory
                .CreateClient(BilibiliRequestDefaults.ClientName)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = document.RootElement;
            var data = root.GetProperty("data");
            var wbiImg = data.GetProperty("wbi_img");
            var imgUrl = wbiImg.GetProperty("img_url").GetString();
            var subUrl = wbiImg.GetProperty("sub_url").GetString();

            if (string.IsNullOrWhiteSpace(imgUrl) || string.IsNullOrWhiteSpace(subUrl))
            {
                throw new InvalidOperationException("Bilibili WBI response did not include img/sub keys.");
            }

            _key = BuildKey(
                Path.GetFileNameWithoutExtension(imgUrl),
                Path.GetFileNameWithoutExtension(subUrl));
            _lastUpdatedAt = DateTimeOffset.UtcNow;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Refresh Bilibili WBI key failed.");
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string BuildKey(string img, string sub)
    {
        var full = img + sub;
        Span<char> buffer = stackalloc char[32];
        for (var index = 0; index < buffer.Length; index++)
        {
            buffer[index] = full[KeyMap[index]];
        }

        return new string(buffer);
    }

    private static string SanitizeValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return new string(value.Where(static ch => ch is not '!' and not '\'' and not '(' and not ')' and not '*').ToArray());
    }
}
