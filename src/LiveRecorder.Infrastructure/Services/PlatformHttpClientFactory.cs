using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using LiveRecorder.Application.Common;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace LiveRecorder.Infrastructure.Services;

public sealed class PlatformHttpClientFactory
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(10);

    private readonly IServiceScopeFactory _serviceScopeFactory;

    public PlatformHttpClientFactory(IServiceScopeFactory serviceScopeFactory)
    {
        _serviceScopeFactory = serviceScopeFactory;
    }

    public async Task<HttpClient> CreateAsync(
        LivePlatformType platform,
        bool forceDirectConnection,
        CancellationToken cancellationToken = default)
    {
        using var scope = _serviceScopeFactory.CreateScope();
        var systemSettingsService = scope.ServiceProvider.GetRequiredService<ISystemSettingsService>();
        var settings = await systemSettingsService.GetAsync(cancellationToken);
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
        if (!LivePlatformCatalog.TryGet(platform, out _))
        {
            return null;
        }

        var proxySettings = settings.GetPlatformRequestSettings(platform).Proxy;

        if (!proxySettings.Enabled || string.IsNullOrWhiteSpace(proxySettings.ProxyUrl))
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
