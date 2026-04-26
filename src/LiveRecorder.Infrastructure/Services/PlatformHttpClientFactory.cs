using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Infrastructure.Services;

public sealed class PlatformHttpClientFactory
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(10);

    private readonly ISystemSettingsService _systemSettingsService;

    public PlatformHttpClientFactory(ISystemSettingsService systemSettingsService)
    {
        _systemSettingsService = systemSettingsService;
    }

    public async Task<HttpClient> CreateAsync(
        LivePlatformType platform,
        bool forceDirectConnection,
        CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        var proxy = forceDirectConnection ? null : BuildProxy(platform, settings);
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            PooledConnectionLifetime = platform == LivePlatformType.Douyin
                ? TimeSpan.FromMinutes(2)
                : TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
            MaxConnectionsPerServer = 8,
            ConnectTimeout = DefaultConnectTimeout,
            UseCookies = false,
            UseProxy = proxy is not null,
            Proxy = proxy,
            SslOptions = new SslClientAuthenticationOptions
            {
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }
        };

        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = DefaultTimeout,
            DefaultRequestVersion = HttpVersion.Version11,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
    }

    private static IWebProxy? BuildProxy(LivePlatformType platform, SystemSettingsDto settings)
    {
        var proxySettings = platform switch
        {
            LivePlatformType.Douyin => settings.DouyinProxy,
            LivePlatformType.Bilibili => settings.BilibiliProxy,
            LivePlatformType.Huya => settings.HuyaProxy,
            _ => null
        };

        if (proxySettings is null || !proxySettings.Enabled || string.IsNullOrWhiteSpace(proxySettings.ProxyUrl))
        {
            return null;
        }

        if (!Uri.TryCreate(proxySettings.ProxyUrl.Trim(), UriKind.Absolute, out var proxyUri) ||
            (proxyUri.Scheme != Uri.UriSchemeHttp && proxyUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException($"The configured proxy URL for {platform} is invalid: {proxySettings.ProxyUrl}");
        }

        return new WebProxy(proxyUri);
    }
}
