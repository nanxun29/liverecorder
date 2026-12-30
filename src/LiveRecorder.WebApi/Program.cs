using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using LiveRecorder.Application.Abstractions.Auth;
using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Notifications;
using LiveRecorder.Application.Abstractions.Operations;
using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Abstractions.Scripting;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Abstractions.Storage;
using LiveRecorder.Application.Models.Reports;
using LiveRecorder.Application.Services;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using LiveRecorder.Infrastructure.Persistence.Repositories;
using LiveRecorder.Infrastructure.Platforms.Bilibili;
using LiveRecorder.Infrastructure.Platforms.Bilibili.Danmaku;
using LiveRecorder.Infrastructure.Platforms.Common;
using LiveRecorder.Infrastructure.Platforms.Douyu;
using LiveRecorder.Infrastructure.Platforms.Douyin;
using LiveRecorder.Infrastructure.Platforms.Douyin.Danmaku;
using LiveRecorder.Infrastructure.Platforms.Douyin.Signing;
using LiveRecorder.Infrastructure.Platforms.Huya;
using LiveRecorder.Infrastructure.Platforms.Kuaishou;
using LiveRecorder.Infrastructure.Platforms.Migu;
using LiveRecorder.Infrastructure.Platforms.PandaTV;
using LiveRecorder.Infrastructure.Platforms.TikTok;
using LiveRecorder.Infrastructure.Platforms.Twitch;
using LiveRecorder.Infrastructure.Platforms.Xiaohongshu;
using LiveRecorder.Infrastructure.Platforms.YouTube;
using LiveRecorder.Infrastructure.Services;
using LiveRecorder.Infrastructure.Security;
using LiveRecorder.Infrastructure.Services.Operations;
using LiveRecorder.Infrastructure.Services.Operations.Handlers;
using LiveRecorder.WebApi.Middleware;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Extensions;
using Microsoft.OpenApi.Models;
using Npgsql;
using Swashbuckle.AspNetCore.Swagger;

var builder = WebApplication.CreateBuilder(args);
builder.Host.ConfigureHostOptions(options => options.ShutdownTimeout = TimeSpan.FromSeconds(45));
var resetRecordingData = args.Contains("--reset-recording-data", StringComparer.OrdinalIgnoreCase);
var migrateSqlitePath = GetOptionValue(args, "--migrate-sqlite");
var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:5173"];

builder.Services.AddControllers();
builder.Services.AddMemoryCache();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Live Recorder API",
        Version = "v1",
        Description = "Multi-platform live recording service"
    });

    options.SwaggerDoc("ai", new OpenApiInfo
    {
        Title = "Live Recorder AI API",
        Version = "v1",
        Description = "面向第三方 AI（OpenAI Custom GPT Actions / Dify / Coze / 自动化 Agent）的直播录制管理 OpenAPI 规范。\n\n" +
                      "鉴权方式：在请求头携带 `X-API-Key: lr_live_...` 或 `Authorization: Bearer lr_live_...`。\n" +
                      "权限范围：`Read`（仅查询）、`Operate`（管理直播间/录制/转码/上传/恢复）、`Admin`（含系统设置）。\n" +
                      "异步长任务：返回 HTTP 202 Accepted 时，响应体为 `OperationJobDto`，可通过 `GET /api/operations/{id}` 轮询状态与结果。"
    });

    options.DocInclusionPredicate((docName, apiDesc) =>
    {
        if (string.Equals(docName, "v1", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.Equals(docName, "ai", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var path = "/" + (apiDesc.RelativePath ?? string.Empty).TrimStart('/');
        if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (path.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase) &&
            !path.Equals("/api/auth/me", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (path.StartsWith("/api/openapi/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/media/", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("/stream", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("/export", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/api/settings/import", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    });

    options.CustomOperationIds(apiDesc =>
    {
        var controller = apiDesc.ActionDescriptor.RouteValues.TryGetValue("controller", out var c) ? c : "Api";
        var action = apiDesc.ActionDescriptor.RouteValues.TryGetValue("action", out var a) ? a : apiDesc.HttpMethod ?? "Call";
        return $"{controller}_{action}";
    });

    foreach (var xmlFile in new[] { "LiveRecorder.WebApi.xml", "LiveRecorder.Application.xml" })
    {
        var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
        if (File.Exists(xmlPath))
        {
            options.IncludeXmlComments(xmlPath, includeControllerXmlComments: true);
        }
    }

    options.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        In = ParameterLocation.Header,
        Description = "在系统设置 -> API 密钥中创建的密钥，格式：lr_live_...",
        Name = "X-API-Key",
        Type = SecuritySchemeType.ApiKey
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        In = ParameterLocation.Header,
        Description = "输入会话令牌或 API 密钥：Bearer {token_or_api_key}",
        Name = "Authorization",
        Type = SecuritySchemeType.ApiKey
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "ApiKey"
                }
            },
            Array.Empty<string>()
        },
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("frontend", policy =>
    {
        policy.WithOrigins(corsOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

builder.Services.AddHttpClient("douyin", client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
    client.DefaultRequestVersion = HttpVersion.Version11;
    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
})
.ConfigurePrimaryHttpMessageHandler(() => CreateDouyinHttpHandler(useProxy: true));

builder.Services.AddHttpClient("douyin-direct", client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
    client.DefaultRequestVersion = HttpVersion.Version11;
    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
})
.ConfigurePrimaryHttpMessageHandler(() => CreateDouyinHttpHandler(useProxy: false));

builder.Services.AddHttpClient("bilibili", client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
    client.DefaultRequestVersion = HttpVersion.Version11;
    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
})
.ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler
{
    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
    PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
    MaxConnectionsPerServer = 8,
    ConnectTimeout = TimeSpan.FromSeconds(10),
    UseCookies = false,
    SslOptions = new SslClientAuthenticationOptions
    {
        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
    }
});

builder.Services.AddHttpClient("openlist", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestVersion = HttpVersion.Version11;
    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
})
.ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler
{
    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
    PooledConnectionLifetime = TimeSpan.FromMinutes(10),
    PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
    MaxConnectionsPerServer = 4,
    ConnectTimeout = TimeSpan.FromSeconds(10),
    UseCookies = false
});

// OIDC discovery / token / userinfo calls. Redirects are never followed automatically so a malicious
// endpoint cannot turn the token exchange into an open redirect.
builder.Services.AddHttpClient("oauth", client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
    client.DefaultRequestVersion = HttpVersion.Version11;
    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
})
.ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler
{
    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
    PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    AllowAutoRedirect = false,
    ConnectTimeout = TimeSpan.FromSeconds(10),
    UseCookies = false
});

builder.Services.AddHttpClient("upload", client =>
{
    client.Timeout = Timeout.InfiniteTimeSpan;
    client.DefaultRequestVersion = HttpVersion.Version11;
    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
})
.ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler
{
    PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
    MaxConnectionsPerServer = 8,
    ConnectTimeout = TimeSpan.FromSeconds(15),
    UseCookies = false
});

builder.Services.AddHttpClient("webhook", client =>
{
    client.Timeout = Timeout.InfiniteTimeSpan;
    client.DefaultRequestVersion = HttpVersion.Version11;
    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
})
.ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler
{
    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
    PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
    AllowAutoRedirect = false,
    ConnectTimeout = TimeSpan.FromSeconds(10),
    UseCookies = false
});

var defaultConnection = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is required.");

var connectionStringBuilder = new NpgsqlConnectionStringBuilder(defaultConnection);
if (connectionStringBuilder.Timeout <= 0)
{
    connectionStringBuilder.Timeout = 15;
}

if (connectionStringBuilder.CommandTimeout <= 0)
{
    connectionStringBuilder.CommandTimeout = 120;
}

if (connectionStringBuilder.KeepAlive <= 0)
{
    connectionStringBuilder.KeepAlive = 30;
}

builder.Services.AddDbContext<LiveRecorderDbContext>(options =>
    options.UseNpgsql(connectionStringBuilder.ConnectionString, npgsql =>
    {
        npgsql.MigrationsAssembly(typeof(LiveRecorderDbContext).Assembly.FullName);
        npgsql.CommandTimeout(connectionStringBuilder.CommandTimeout);
        npgsql.ExecutionStrategy(dependencies =>
            new CircuitAwareExecutionStrategy(
                dependencies,
                maxRetryCount: 3,
                maxRetryDelay: TimeSpan.FromSeconds(15)));
    }));

builder.Services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<LiveRecorderDbContext>());
builder.Services.AddScoped<IAppSettingRepository, AppSettingRepository>();
builder.Services.AddScoped<ILiveRoomRepository, LiveRoomRepository>();
builder.Services.AddScoped<IRecordSessionRepository, RecordSessionRepository>();
builder.Services.AddScoped<IRecordTaskRepository, RecordTaskRepository>();
builder.Services.AddScoped<IRecordResultRepository, RecordResultRepository>();
builder.Services.AddScoped<IRecordingStartLock, PostgresRecordingStartLock>();
builder.Services.AddScoped<ISystemLogRepository, SystemLogRepository>();
builder.Services.AddScoped<IOperationsMetricsRepository, OperationsMetricsRepository>();
builder.Services.AddScoped<IUserAccountRepository, UserAccountRepository>();
builder.Services.AddScoped<IUserSessionRepository, UserSessionRepository>();
builder.Services.AddScoped<IApiKeyRepository, ApiKeyRepository>();

builder.Services.AddScoped<ISystemSettingsService, SystemSettingsService>();
builder.Services.AddScoped<ISystemLogService, SystemLogService>();
builder.Services.AddScoped<IEmailNotificationService, EmailNotificationService>();
builder.Services.AddScoped<IWebhookNotificationService, WebhookNotificationService>();
builder.Services.AddScoped<IEventScriptService, EventScriptService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<IAuthService>(provider => provider.GetRequiredService<AuthService>());
builder.Services.AddScoped<IApiKeyService, ApiKeyService>();
builder.Services.AddScoped<IOAuthService, OAuthService>();
builder.Services.AddSingleton<IOAuthStateStore, OAuthStateStore>();
builder.Services.AddScoped<LiveRoomService>();
builder.Services.AddScoped<LiveRoomStatusService>();
builder.Services.AddScoped<LiveRoomRecordingSettingsResolver>();
builder.Services.AddScoped<RecordService>();
builder.Services.AddScoped<RecordSessionService>();
builder.Services.AddScoped<TranscodeTaskService>();
builder.Services.AddScoped<MediaBrowserService>();
builder.Services.AddScoped<SessionAnalyticsService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<RecoveryService>();
builder.Services.AddScoped<RecordSessionCleanupResolver>();
builder.Services.AddScoped<CleanupOperationCoordinator>();
builder.Services.AddScoped<RetentionCleanupService>();
builder.Services.AddScoped<StoppedOrphanRecordSessionCleanupService>();
builder.Services.AddSingleton<PlatformHttpClientFactory>();
builder.Services.AddScoped<PlatformHttpRequestService>();
builder.Services.AddScoped<RecordUploadService>();
builder.Services.AddScoped<CompletionDispatchService>();
builder.Services.AddScoped<ShortFragmentConsolidationService>();
builder.Services.AddScoped<OpenListUploadQueueService>();
builder.Services.AddSingleton<OpenListUploadHealthState>();
builder.Services.AddSingleton<IOpenListClient, OpenListClient>();
builder.Services.AddScoped<IDanmakuService, DanmakuService>();
builder.Services.AddScoped<IVideoMetadataService, FfmpegVideoMetadataService>();
builder.Services.AddScoped<BandwidthStatisticsService>();
builder.Services.AddScoped<DatabaseInitializer>();
builder.Services.AddScoped<SqliteToPostgresMigrationService>();

// ── Background operation jobs (cancellable, never block a request) ────
builder.Services.AddSingleton<OperationCancellationRegistry>();
builder.Services.AddSingleton<OperationJobBroadcaster>();
builder.Services.AddScoped<OperationJobCoordinator>();
builder.Services.AddScoped<DailyReviewPushService>();
builder.Services.AddScoped<IOperationJobHandler, LiveRoomCreateOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, LiveRoomImportOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, LiveRoomRefreshOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, LiveRoomDeleteOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, RecordTaskStartOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, RecordTaskDeleteOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, RecordTaskDeleteMissingFilesOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, RecordTaskTranscodeOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, RecordTaskEventScriptOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, RecoveryRetryLiveRoomOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, RecoveryRetryLiveRoomsOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, RecoveryResumeFinalizationsOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, RecoveryResumeFinalizationOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, RecoveryRepairArtifactOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, RecoveryAcceptArtifactOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, MediaTranscodeOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, UploadSessionOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, UploadTaskOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, UploadBatchTasksOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, UploadRetryMatchingOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, DailyReportPushOperationHandler>();
builder.Services.AddScoped<IOperationJobHandler, SettingsTestEventScriptOperationHandler>();

builder.Services.AddSingleton<BilibiliWbiSigner>();
builder.Services.AddScoped<BilibiliHttpClient>();
builder.Services.AddScoped<DouyinHttpClient>();
builder.Services.AddSingleton<DouyinXBogusSigner>();
builder.Services.AddSingleton<DouyinLiveWsSignatureSigner>();
builder.Services.AddScoped<ILivePlatformAdapter, DouyinLivePlatformAdapter>();
builder.Services.AddScoped<ILivePlatformAdapter, BilibiliLivePlatformAdapter>();
builder.Services.AddScoped<ILivePlatformAdapter, HuyaLivePlatformAdapter>();
builder.Services.AddScoped<ILivePlatformAdapter, DouyuLivePlatformAdapter>();
builder.Services.AddScoped<ILivePlatformAdapter, KuaishouLivePlatformAdapter>();
builder.Services.AddScoped<ILivePlatformAdapter, TikTokLivePlatformAdapter>();
builder.Services.AddScoped<ILivePlatformAdapter, XiaohongshuLivePlatformAdapter>();
builder.Services.AddScoped<ILivePlatformAdapter, YouTubeLivePlatformAdapter>();
builder.Services.AddScoped<ILivePlatformAdapter, TwitchLivePlatformAdapter>();
builder.Services.AddScoped<ILivePlatformAdapter, PandaTvLivePlatformAdapter>();
builder.Services.AddScoped<ILivePlatformAdapter, MiguLivePlatformAdapter>();
builder.Services.AddScoped<ILivePlatformAdapterFactory, LivePlatformAdapterFactory>();
builder.Services.AddScoped<ILiveDanmakuAdapter, DouyinDanmakuAdapter>();
builder.Services.AddScoped<ILiveDanmakuAdapter, BilibiliDanmakuAdapter>();
builder.Services.AddScoped<ILiveDanmakuAdapterFactory, LiveDanmakuAdapterFactory>();

builder.Services.AddSingleton<IFfmpegService, FfmpegService>();
builder.Services.AddSingleton<IStorageCapacityProvider, DriveInfoStorageCapacityProvider>();
builder.Services.AddSingleton<IStorageGuardService, StorageGuardService>();
builder.Services.AddScoped<IRecordMediaService, RecordMediaService>();
builder.Services.AddSingleton<LiveRoomPollingBackgroundService>();
builder.Services.AddSingleton<ILiveRoomPollingSignal>(provider => provider.GetRequiredService<LiveRoomPollingBackgroundService>());
builder.Services.AddScoped<ArtifactGarbageCollectorService>();
builder.Services.AddHostedService<StartupArtifactRecoveryHostedService>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<LiveRoomPollingBackgroundService>());
builder.Services.AddHostedService<CleanupOperationBackgroundService>();
builder.Services.AddHostedService<OperationJobBackgroundService>();
builder.Services.AddHostedService<RetentionCleanupBackgroundService>();
builder.Services.AddHostedService<ArtifactGarbageCollectorBackgroundService>();
builder.Services.AddHostedService<OpenListUploadBackgroundService>();
builder.Services.AddHostedService<OpenListAutomaticRecoveryBackgroundService>();
builder.Services.AddHostedService<CompletionDispatchBackgroundService>();
builder.Services.AddHostedService<SystemLogRetentionBackgroundService>();
// Registered LAST so Generic Host stops it FIRST (reverse order) on SIGTERM,
// ensuring active FFmpeg recorders finish cleanly before background workers abort.
builder.Services.AddHostedService<FfmpegShutdownHostedService>();

var app = builder.Build();
var webRootPath = app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");
var hasBundledFrontend = File.Exists(Path.Combine(webRootPath, "index.html"));

app.UseMiddleware<ExceptionHandlingMiddleware>();
var swaggerEnabled = app.Environment.IsDevelopment() || builder.Configuration.GetValue<bool>("Swagger:Enabled");
if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Live Recorder API v1");
        options.SwaggerEndpoint("/api/openapi/ai.json", "Live Recorder AI API (OpenAI / Dify / Coze)");
    });
}
app.UseCors("frontend");
if (hasBundledFrontend)
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.UseMiddleware<ApiTokenAuthenticationMiddleware>();

if (!hasBundledFrontend && swaggerEnabled)
{
    app.MapGet("/", () => Results.Redirect("/swagger"));
}

app.MapGet("/api/openapi/ai.json", (HttpContext httpContext, ISwaggerProvider swaggerProvider) =>
{
    var document = swaggerProvider.GetSwagger("ai");
    var forwardedProto = httpContext.Request.Headers["X-Forwarded-Proto"].ToString();
    var forwardedHost = httpContext.Request.Headers["X-Forwarded-Host"].ToString();
    var scheme = string.IsNullOrWhiteSpace(forwardedProto)
        ? httpContext.Request.Scheme
        : forwardedProto.Split(',')[0].Trim();
    var host = !string.IsNullOrWhiteSpace(forwardedHost)
        ? forwardedHost.Split(',')[0].Trim()
        : httpContext.Request.Host.Value;
    if (!string.IsNullOrWhiteSpace(host))
    {
        document.Servers =
        [
            new OpenApiServer
            {
                Url = $"{scheme}://{host}".TrimEnd('/')
            }
        ];
    }

    var json = document.SerializeAsJson(OpenApiSpecVersion.OpenApi3_0);
    return Results.Content(json, "application/json; charset=utf-8");
}).ExcludeFromDescription();

app.MapControllers();

// ── Health check endpoints ────────────────────────────────────────────
// /health — liveness: is the process alive and responding?
app.MapGet("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTimeOffset.UtcNow }));

// /health/ready — readiness: can we reach the database?
app.MapGet("/health/ready", async (ILogger<Program> logger, CancellationToken cancellationToken) =>
{
    var readyResult = new HealthReadyResponse
    {
        Status = "ready",
        Timestamp = DateTimeOffset.UtcNow,
        Database = new DatabaseHealthStatus()
    };

    if (!DatabaseCircuitBreaker.TryAcquireExecutionPermit(out var isHalfOpenProbe))
    {
        readyResult.Status = "degraded";
        readyResult.Database = new DatabaseHealthStatus
        {
            Reachable = false,
            Reason = "Circuit breaker is open",
            ConsecutiveFailures = DatabaseCircuitBreaker.ConsecutiveFailures
        };
        return Results.Json(readyResult, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    try
    {
        // Lightweight probe: just test connectivity with a 2-second timeout
        await using var connection = new NpgsqlConnection(connectionStringBuilder.ConnectionString);
        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        probeCts.CancelAfter(TimeSpan.FromSeconds(2));

        await connection.OpenAsync(probeCts.Token);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT 1";
        await cmd.ExecuteScalarAsync(probeCts.Token);

        DatabaseCircuitBreaker.RecordSuccess();
        readyResult.Database = new DatabaseHealthStatus { Reachable = true };
        return Results.Ok(readyResult);
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        readyResult.Status = "unhealthy";
        readyResult.Database = new DatabaseHealthStatus
        {
            Reachable = false,
            Reason = "Readiness probe cancelled",
            ConsecutiveFailures = DatabaseCircuitBreaker.ConsecutiveFailures
        };
        return Results.Json(readyResult, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Database readiness probe failed");
        DatabaseCircuitBreaker.RecordFailure(ex is OperationCanceledException ? new TimeoutException("Database readiness probe timed out.", ex) : ex);
        readyResult.Status = "unhealthy";
        readyResult.Database = new DatabaseHealthStatus
        {
            Reachable = false,
            Reason = "Database connectivity probe failed",
            ConsecutiveFailures = DatabaseCircuitBreaker.ConsecutiveFailures
        };
        return Results.Json(readyResult, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    finally
    {
        if (isHalfOpenProbe)
        {
            DatabaseCircuitBreaker.ReleaseHalfOpenProbe();
        }
    }
});

app.MapGet("/api/operations/health", async (
    IOperationsMetricsRepository metricsRepository,
    ISystemSettingsService settingsService,
    IStorageGuardService storageGuardService,
    OpenListUploadHealthState uploadHealthState,
    CancellationToken cancellationToken) =>
{
    var metrics = await metricsRepository.GetAsync(cancellationToken);
    var settings = await settingsService.GetAsync(cancellationToken);
    var storage = storageGuardService.CheckCanStartOrResume(settings);
    var uploadQueue = uploadHealthState.GetSnapshot();
    var now = DateTimeOffset.UtcNow;
    var monitorOpenList = settings.EnableFileUpload &&
                          settings.EnableAutoUpload &&
                          settings.UploadTarget == UploadTargetType.OpenList;
    var workerHeartbeatStale = monitorOpenList &&
                               uploadQueue.LastWorkerIterationAt.HasValue &&
                               uploadQueue.LastWorkerIterationAt < now.AddMinutes(-5);
    var recoveryHeartbeatStale = monitorOpenList &&
                                 uploadQueue.LastRecoveryAt.HasValue &&
                                 uploadQueue.LastRecoveryAt < now.AddMinutes(-5);
    var degraded = storage.Tier == StorageTier.Red ||
                   metrics.StalledUploadCount > 0 ||
                   metrics.CleanupFailureCount > 0 ||
                   !string.IsNullOrWhiteSpace(uploadQueue.LastWorkerError) ||
                   !string.IsNullOrWhiteSpace(uploadQueue.LastRecoveryError) ||
                   workerHeartbeatStale ||
                   recoveryHeartbeatStale;
    return Results.Ok(new
    {
        status = degraded ? "degraded" : "healthy",
        timestamp = now,
        storage = new
        {
            tier = storage.Tier.ToString(),
            storage.FreePercent,
            storage.AvailableBytes,
            storage.Message
        },
        operations = metrics,
        uploadQueue
    });
});

using (var scope = app.Services.CreateScope())
{
    var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    await initializer.InitializeAsync(seedDefaults: migrateSqlitePath is null, cancellationToken: default);
}

if (!string.IsNullOrWhiteSpace(migrateSqlitePath))
{
    using var scope = app.Services.CreateScope();
    var migrator = scope.ServiceProvider.GetRequiredService<SqliteToPostgresMigrationService>();
    var report = await migrator.MigrateAsync(migrateSqlitePath);

    Console.WriteLine($"SQLite migration completed. Source={report.SourcePath}");
    foreach (var tableName in report.SourceCounts.Keys.OrderBy(static item => item, StringComparer.OrdinalIgnoreCase))
    {
        Console.WriteLine($"{tableName}: {report.SourceCounts[tableName]} -> {report.TargetCounts[tableName]}");
    }

    return;
}

if (resetRecordingData)
{
    using var scope = app.Services.CreateScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
    var before = await ReadRecordingDataCountsAsync(dbContext);

    var strategy = dbContext.Database.CreateExecutionStrategy();
    await strategy.ExecuteAsync(async () =>
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync();
        await dbContext.SystemLogEntries
            .Where(item => item.LiveRoomId != null || item.RecordSessionId != null || item.RecordTaskId != null)
            .ExecuteDeleteAsync();
        await dbContext.RecordResults.ExecuteDeleteAsync();
        await dbContext.RecordTasks.ExecuteDeleteAsync();
        await dbContext.RecordSessions.ExecuteDeleteAsync();
        await dbContext.LiveRooms.ExecuteDeleteAsync();
        await transaction.CommitAsync();
    });

    var after = await ReadRecordingDataCountsAsync(dbContext);
    Console.WriteLine("Recording data reset complete.");
    foreach (var key in before.Keys)
    {
        Console.WriteLine($"{key}: {before[key]} -> {after[key]}");
    }

    return;
}

if (hasBundledFrontend)
{
    app.MapFallbackToFile("index.html");
}

app.Run();

static async Task<Dictionary<string, long>> ReadRecordingDataCountsAsync(LiveRecorderDbContext dbContext)
{
    return new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
    {
        ["LiveRooms"] = await dbContext.LiveRooms.LongCountAsync(),
        ["RecordSessions"] = await dbContext.RecordSessions.LongCountAsync(),
        ["RecordTasks"] = await dbContext.RecordTasks.LongCountAsync(),
        ["RecordResults"] = await dbContext.RecordResults.LongCountAsync(),
        ["SystemLogEntries(Related)"] = await dbContext.SystemLogEntries.LongCountAsync(
            item => item.LiveRoomId != null || item.RecordSessionId != null || item.RecordTaskId != null)
    };
}

static SocketsHttpHandler CreateDouyinHttpHandler(bool useProxy)
{
    return new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
        MaxConnectionsPerServer = 8,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        UseCookies = false,
        UseProxy = useProxy,
        SslOptions = new SslClientAuthenticationOptions
        {
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
        }
    };
}

static string? GetOptionValue(string[] args, string optionName)
{
    for (var index = 0; index < args.Length - 1; index++)
    {
        if (string.Equals(args[index], optionName, StringComparison.OrdinalIgnoreCase))
        {
            return args[index + 1];
        }
    }

    return null;
}
