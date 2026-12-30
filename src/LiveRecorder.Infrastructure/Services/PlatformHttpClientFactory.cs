using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using LiveRecorder.Application.Common;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace LiveRecorder.Infrastructure.Services;

public sealed class PlatformHttpClientFactory : IDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ProxySettingsCacheTtl = TimeSpan.FromSeconds(5);

    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ConcurrentDictionary<HandlerCacheKey, SocketsHttpHandler> _handlers = new();
    private readonly SemaphoreSlim _settingsGate = new(1, 1);
    private CachedSettings? _cachedSettings;

    public PlatformHttpClientFactory(IServiceScopeFactory serviceScopeFactory)
    {
        _serviceScopeFactory = serviceScopeFactory;
    }

    public async Task<HttpClient> CreateAsync(
        LivePlatformType platform,
        bool forceDirectConnection,
        CancellationToken cancellationToken = default)
    {
        string? proxyUrl = null;
        if (!forceDirectConnection)
        {
            var settings = await GetCachedSettingsAsync(cancellationToken);
            proxyUrl = ResolveProxyUrl(platform, settings);
        }

        var cacheKey = new HandlerCacheKey(platform, proxyUrl ?? string.Empty);
        var handler = _handlers.GetOrAdd(cacheKey, static key => CreateHandler(key.Platform, key.ProxyUrl));

        return new HttpClient(handler, disposeHandler: false)
        {
            Timeout = DefaultTimeout,
            DefaultRequestVersion = HttpVersion.Version11,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
    }

    public void Dispose()
    {
        foreach (var entry in _handlers)
        {
            if (_handlers.TryRemove(entry.Key, out var handler))
            {
                handler.Dispose();
            }
        }

        _settingsGate.Dispose();
    }

    private async Task<SystemSettingsDto> GetCachedSettingsAsync(CancellationToken cancellationToken)
    {
        var cached = Volatile.Read(ref _cachedSettings);
        var now = DateTimeOffset.UtcNow;
        if (cached is not null && now < cached.ExpiresAt)
        {
            return cached.Settings;
        }

        await _settingsGate.WaitAsync(cancellationToken);
        try
        {
            cached = _cachedSettings;
            now = DateTimeOffset.UtcNow;
            if (cached is not null && now < cached.ExpiresAt)
            {
                return cached.Settings;
            }

            using var scope = _serviceScopeFactory.CreateScope();
            var systemSettingsService = scope.ServiceProvider.GetRequiredService<ISystemSettingsService>();
            var settings = await systemSettingsService.GetAsync(cancellationToken);
            Volatile.Write(ref _cachedSettings, new CachedSettings(settings, DateTimeOffset.UtcNow.Add(ProxySettingsCacheTtl)));
            return settings;
        }
        finally
        {
            _settingsGate.Release();
        }
    }

    private static SocketsHttpHandler CreateHandler(LivePlatformType platform, string proxyUrl)
    {
        IWebProxy? proxy = null;
        if (!string.IsNullOrEmpty(proxyUrl))
        {
            proxy = new WebProxy(new Uri(proxyUrl, UriKind.Absolute));
        }

        return new SocketsHttpHandler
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
    }

    private static string? ResolveProxyUrl(LivePlatformType platform, SystemSettingsDto settings)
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

        return proxyUri.AbsoluteUri;
    }

    private readonly record struct HandlerCacheKey(LivePlatformType Platform, string ProxyUrl);

    private sealed record CachedSettings(SystemSettingsDto Settings, DateTimeOffset ExpiresAt);
}
