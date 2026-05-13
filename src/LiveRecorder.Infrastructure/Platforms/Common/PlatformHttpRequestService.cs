using System.Net;
using System.Text;
using System.Text.Json;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Services;

namespace LiveRecorder.Infrastructure.Platforms.Common;

public sealed class PlatformHttpRequestService
{
    private readonly PlatformHttpClientFactory _platformHttpClientFactory;
    private readonly ISystemSettingsService _systemSettingsService;

    public PlatformHttpRequestService(
        PlatformHttpClientFactory platformHttpClientFactory,
        ISystemSettingsService systemSettingsService)
    {
        _platformHttpClientFactory = platformHttpClientFactory;
        _systemSettingsService = systemSettingsService;
    }

    public async Task<PlatformHttpResponse> GetStringAsync(
        LivePlatformType platform,
        string requestUri,
        string? referer = null,
        IReadOnlyDictionary<string, string>? additionalHeaders = null,
        bool forceDirectConnection = false,
        CancellationToken cancellationToken = default)
    {
        var profile = await GetProfileAsync(platform, referer, cancellationToken);
        using var client = await _platformHttpClientFactory.CreateAsync(platform, forceDirectConnection, cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        ApplyHeaders(request, profile, additionalHeaders);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();
        return new PlatformHttpResponse(response.RequestMessage?.RequestUri, response.StatusCode, body);
    }

    public async Task<JsonDocument> GetJsonAsync(
        LivePlatformType platform,
        string requestUri,
        string? referer = null,
        IReadOnlyDictionary<string, string>? additionalHeaders = null,
        bool forceDirectConnection = false,
        CancellationToken cancellationToken = default)
    {
        var response = await GetStringAsync(
            platform,
            requestUri,
            referer,
            additionalHeaders,
            forceDirectConnection,
            cancellationToken);
        return JsonDocument.Parse(response.Body);
    }

    public async Task<PlatformHttpResponse> SendJsonAsync(
        LivePlatformType platform,
        string requestUri,
        object payload,
        string? referer = null,
        IReadOnlyDictionary<string, string>? additionalHeaders = null,
        bool forceDirectConnection = false,
        CancellationToken cancellationToken = default)
    {
        var profile = await GetProfileAsync(platform, referer, cancellationToken);
        using var client = await _platformHttpClientFactory.CreateAsync(platform, forceDirectConnection, cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(payload),
                Encoding.UTF8,
                "application/json")
        };
        ApplyHeaders(request, profile, additionalHeaders);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();
        return new PlatformHttpResponse(response.RequestMessage?.RequestUri, response.StatusCode, body);
    }

    public async Task<PlatformRequestProfile> GetProfileAsync(
        LivePlatformType platform,
        string? referer = null,
        CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        var platformSettings = settings.GetPlatformRequestSettings(platform);
        return new PlatformRequestProfile(
            platformSettings.UserAgent,
            string.IsNullOrWhiteSpace(referer) ? platformSettings.Referer : referer.Trim(),
            platformSettings.Cookie);
    }

    public async Task<StreamInputHeaders> BuildStreamInputHeadersAsync(
        LivePlatformType platform,
        string? referer = null,
        IReadOnlyDictionary<string, string>? additionalHeaders = null,
        CancellationToken cancellationToken = default)
    {
        var profile = await GetProfileAsync(platform, referer, cancellationToken);
        return new StreamInputHeaders(
            profile.UserAgent,
            profile.Referer,
            string.IsNullOrWhiteSpace(profile.Cookie) ? null : profile.Cookie,
            additionalHeaders);
    }

    public static void ApplyHeaders(
        HttpRequestMessage request,
        PlatformRequestProfile profile,
        IReadOnlyDictionary<string, string>? additionalHeaders = null)
    {
        request.Headers.Accept.Clear();
        request.Headers.Accept.ParseAdd("*/*");
        request.Headers.AcceptLanguage.Clear();
        request.Headers.AcceptLanguage.ParseAdd("zh-CN,zh;q=0.9,en;q=0.8");
        request.Headers.TryAddWithoutValidation("User-Agent", profile.UserAgent);

        if (!string.IsNullOrWhiteSpace(profile.Referer))
        {
            request.Headers.Referrer = new Uri(profile.Referer);
        }

        if (!string.IsNullOrWhiteSpace(profile.Cookie))
        {
            request.Headers.TryAddWithoutValidation("Cookie", profile.Cookie);
        }

        if (additionalHeaders is null)
        {
            return;
        }

        foreach (var (key, value) in additionalHeaders)
        {
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            if (!request.Headers.TryAddWithoutValidation(key, value) && request.Content is not null)
            {
                request.Content.Headers.TryAddWithoutValidation(key, value);
            }
        }
    }
}

public sealed record PlatformRequestProfile(
    string UserAgent,
    string Referer,
    string Cookie);

public sealed record PlatformHttpResponse(
    Uri? FinalUri,
    HttpStatusCode StatusCode,
    string Body);
