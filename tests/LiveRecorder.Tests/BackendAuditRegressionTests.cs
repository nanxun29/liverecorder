using System.Net;
using System.Text;
using System.Text.Json;
using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Models.Auth;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Application.Services;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using LiveRecorder.Infrastructure.Persistence.Repositories;
using LiveRecorder.Infrastructure.Security;
using LiveRecorder.Infrastructure.Services;
using LiveRecorder.WebApi.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace LiveRecorder.Tests;

public sealed class BackendAuditRegressionTests
{
    [Fact]
    public void OAuthService_cache_keys_do_not_collide_for_same_authority()
    {
        const string authority = "https://idp.example.com/realms/main/";
        var discoveryKey = OAuthService.DiscoveryCacheKey(authority);
        var oidcManagerKey = OAuthService.OidcConfigManagerCacheKey(authority);

        Assert.NotEqual(discoveryKey, oidcManagerKey);
    }

    [Theory]
    [InlineData("/dashboard", "/dashboard")]
    [InlineData("/live-rooms?tab=active", "/live-rooms?tab=active")]
    [InlineData("//evil.com/phish", null)]
    [InlineData("/\\evil.com/phish", null)]
    [InlineData("https://evil.com", null)]
    [InlineData("/bad\r\nheader", null)]
    [InlineData("/bad\0null", null)]
    [InlineData("   ", null)]
    public void OAuthService_NormalizeReturnUrl_rejects_open_redirects_and_control_chars(string input, string? expected)
    {
        Assert.Equal(expected, OAuthService.NormalizeReturnUrl(input));
    }

    [Fact]
    public async Task OAuthStateStore_TakeState_is_atomic_single_use_under_concurrency()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var store = new OAuthStateStore(cache);
        store.SaveState("state-1", new OAuthStatePayload { CodeVerifier = "v", Nonce = "n" });

        var results = await Task.WhenAll(
            Enumerable.Range(0, 16)
                .Select(_ => Task.Run(() => store.TakeState("state-1"))));

        Assert.Equal(1, results.Count(static item => item is not null));
    }

    [Theory]
    [InlineData(ApiKeyScope.Admin, "POST", "/api/auth/change-password/", false)]
    [InlineData(ApiKeyScope.Read, "GET", "/api/settings/", false)]
    [InlineData(ApiKeyScope.Operate, "GET", "/api/settings/", false)]
    [InlineData(ApiKeyScope.Operate, "GET", "/api/settings/export/", false)]
    [InlineData(ApiKeyScope.Operate, "POST", "/api/record-sessions/delete/", false)]
    [InlineData(ApiKeyScope.Admin, "GET", "/api/settings/", true)]
    public void ApiKeyAuthorizationPolicy_normalizes_trailing_slashes_and_enforces_settings_admin_scope(
        ApiKeyScope scope,
        string method,
        string path,
        bool expectedAllowed)
    {
        var allowed = ApiKeyAuthorizationPolicy.IsAllowed(scope, method, new PathString(path), out _);
        Assert.Equal(expectedAllowed, allowed);
    }

    [Fact]
    public void RecordUploadJob_HasArtifactDrift_allows_conflict_suffixed_target_paths()
    {
        var taskId = Guid.Parse("12345678-1234-1234-1234-123456789abc");
        var shortId = taskId.ToString("N")[..8];
        var now = DateTimeOffset.UtcNow;

        var job = new RecordUploadJob(
            recordTaskId: taskId,
            providerEndpoint: "https://openlist.example.com",
            sourceVideoPath: "/src/video.mp4",
            targetVideoPath: $"/dst/video_{shortId}.mp4",
            videoSizeBytes: 1024,
            sourceDanmakuPath: "/src/video.xml",
            targetDanmakuPath: $"/dst/video_{shortId}.xml",
            danmakuSizeBytes: 256,
            deleteLocalFilesAfterUpload: false,
            requestedAt: now);

        var drifted = job.HasArtifactDrift(
            providerEndpoint: "https://openlist.example.com",
            sourceVideoPath: "/src/video.mp4",
            targetVideoPath: "/dst/video.mp4",
            videoSizeBytes: 1024,
            sourceDanmakuPath: "/src/video.xml",
            targetDanmakuPath: "/dst/video.xml",
            danmakuSizeBytes: 256);

        Assert.False(drifted);
    }

    [Fact]
    public void DanmakuService_ParseDanmakuXml_reads_all_consecutive_chat_and_event_nodes_and_decodes_entities()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"danmaku-test-{Guid.NewGuid():N}.xml");
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("""<?xml version="1.0" encoding="UTF-8"?>""");
            sb.AppendLine("<i roomId=\"100\">");
            for (var i = 1; i <= 10; i++)
            {
                sb.AppendLine($"""  <d p="{i}.0,1,25,16777215,170000000{i},0,10{i},0" user="u{i}" type="chat">msg &amp; &lt;{i}&gt;</d>""");
                sb.AppendLine($"""  <event type="gift" ts="170000000{i}" offset="{i}.5" user="g{i}" userId="20{i}" content="rose" giftName="Rose" count="{i}" />""");
            }
            sb.AppendLine("</i>");
            File.WriteAllText(tempFile, sb.ToString(), new UTF8Encoding(false));

            var events = DanmakuService.ParseDanmakuXml(tempFile);

            Assert.Equal(20, events.Count);
            Assert.Equal(10, events.Count(static e => e.Type == "chat"));
            Assert.Equal(10, events.Count(static e => e.Type == "gift"));
            Assert.Equal("msg & <1>", events[0].Content);
            Assert.Equal("msg & <10>", events[18].Content);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void SessionDanmakuXmlRecorder_strips_illegal_xml_control_chars_and_preserves_surrogate_pairs_on_truncation()
    {
        // Build a string where char 511 is a high surrogate (emoji = 2 UTF-16 chars).
        var payloadWithBoundaryEmoji = new string('a', 511) + "🎉" + "tail";
        var compacted = SessionDanmakuXmlRecorder.CompactRawPayload(payloadWithBoundaryEmoji);
        Assert.Equal(511, compacted.Length);
        Assert.False(char.IsHighSurrogate(compacted[^1]));

        var escaped = SessionDanmakuXmlRecorder.EscapeXmlText("ok\u0000\u000B\u001F🎉&<>");
        Assert.DoesNotContain('\u0000', escaped);
        Assert.DoesNotContain('\u000B', escaped);
        Assert.DoesNotContain('\u001F', escaped);
        Assert.Contains("🎉", escaped);
        Assert.Contains("&amp;&lt;&gt;", escaped);
    }

    [Fact]
    public void FfmpegVideoMetadataService_ParseFfprobeOutput_handles_json_string_and_number_values()
    {
        const string json = """
        {
          "format": {
            "duration": "123.456",
            "bit_rate": "2500000"
          },
          "streams": [
            {
              "codec_type": "video",
              "codec_name": "h264",
              "width": "1920",
              "height": 1080,
              "r_frame_rate": "60000/1001"
            },
            {
              "codec_type": "audio",
              "codec_name": "aac"
            }
          ]
        }
        """;

        var metadata = FfmpegVideoMetadataService.ParseFfprobeOutput(json);

        Assert.NotNull(metadata);
        Assert.Equal(123.456, metadata!.DurationSeconds!.Value, 3);
        Assert.Equal(2500000L, metadata.BitRate);
        Assert.Equal(1920, metadata.Width);
        Assert.Equal(1080, metadata.Height);
        Assert.Equal("h264", metadata.VideoCodec);
        Assert.Equal("aac", metadata.AudioCodec);
    }

    [Fact]
    public void RecordService_TryDeletePath_rejects_outside_root_and_directories()
    {
        var root = Path.Combine(Path.GetTempPath(), $"lr-del-root-{Guid.NewGuid():N}");
        var outsideFile = Path.Combine(Path.GetTempPath(), $"lr-outside-{Guid.NewGuid():N}.mp4");
        var subDir = Path.Combine(root, "subdir");
        var insideFile = Path.Combine(subDir, "clip.mp4");

        Directory.CreateDirectory(subDir);
        File.WriteAllText(outsideFile, "outside");
        File.WriteAllText(insideFile, "inside");

        try
        {
            var warnings = new List<string>();
            var deleted = new List<string>();

            // Outside allowedOutputRoot must be refused
            RecordService.TryDeletePath(outsideFile, warnings, deleted, "outside", root);
            Assert.True(File.Exists(outsideFile));
            Assert.Empty(deleted);
            Assert.NotEmpty(warnings);

            // Directory path inside allowedOutputRoot must be refused
            warnings.Clear();
            RecordService.TryDeletePath(subDir, warnings, deleted, "dir", root);
            Assert.True(Directory.Exists(subDir));
            Assert.Empty(deleted);
            Assert.NotEmpty(warnings);

            // Regular file inside allowedOutputRoot is deleted
            warnings.Clear();
            RecordService.TryDeletePath(insideFile, warnings, deleted, "inside", root);
            Assert.False(File.Exists(insideFile));
            Assert.Single(deleted);
        }
        finally
        {
            if (File.Exists(outsideFile)) File.Delete(outsideFile);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExceptionHandlingMiddleware_maps_db_wrapped_invalid_operation_to_503_and_hides_500_details()
    {
        // Case 1: InvalidOperationException wrapping NpgsqlException -> 503 (not 400)
        var dbContext = new DefaultHttpContext();
        dbContext.Response.Body = new MemoryStream();
        var dbMiddleware = new ExceptionHandlingMiddleware(
            _ => throw new InvalidOperationException("transient wrapper", new NpgsqlException("connection refused")),
            NullLogger<ExceptionHandlingMiddleware>.Instance);

        await dbMiddleware.InvokeAsync(dbContext);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, dbContext.Response.StatusCode);

        // Case 2: UnauthorizedAccessException -> 403
        var authContext = new DefaultHttpContext();
        authContext.Response.Body = new MemoryStream();
        var authMiddleware = new ExceptionHandlingMiddleware(
            _ => throw new UnauthorizedAccessException("forbidden"),
            NullLogger<ExceptionHandlingMiddleware>.Instance);

        await authMiddleware.InvokeAsync(authContext);
        Assert.Equal(StatusCodes.Status403Forbidden, authContext.Response.StatusCode);

        // Case 3: Unhandled 500 hides raw exception message
        var errContext = new DefaultHttpContext();
        errContext.Response.Body = new MemoryStream();
        var errMiddleware = new ExceptionHandlingMiddleware(
            _ => throw new Exception("secret_db_password=hunter2"),
            NullLogger<ExceptionHandlingMiddleware>.Instance);

        await errMiddleware.InvokeAsync(errContext);
        Assert.Equal(StatusCodes.Status500InternalServerError, errContext.Response.StatusCode);
        errContext.Response.Body.Position = 0;
        var bodyText = await new StreamReader(errContext.Response.Body).ReadToEndAsync();
        Assert.DoesNotContain("hunter2", bodyText);
        Assert.Contains("Internal Server Error", bodyText);
    }

    [Fact]
    public async Task OpenListClient_TestConnectionAsync_failure_does_not_trip_production_health_state()
    {
        var healthState = new OpenListUploadHealthState();
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("""{"code":429,"message":"too many requests"}""", Encoding.UTF8, "application/json")
        });
        var client = new OpenListClient(new SingleClientFactory(handler), healthState);

        await Assert.ThrowsAsync<OpenListApiException>(() => client.TestConnectionAsync(new OpenListConnectionRequest
        {
            BaseUrl = "https://openlist.example.com",
            Username = "admin",
            Password = "wrong"
        }));

        var snapshot = healthState.GetSnapshot();
        Assert.False(snapshot.IsPaused);
        Assert.Null(snapshot.RetryAt);
    }

    [Fact]
    public void S3_BuildRequestAndCanonicalUri_preserves_reverse_proxy_subpath_and_rfc3986_encodes_segments()
    {
        var settings = new S3UploadSettingsDto
        {
            Endpoint = "https://proxy.example.com/minio/s3/",
            Bucket = "recordings",
            ForcePathStyle = true
        };

        var (requestUri, canonicalUri) = S3RecordArtifactUploader.BuildRequestAndCanonicalUri(
            settings,
            "folder/anchor (test)!*'live.mp4");

        Assert.Equal("/minio/s3/recordings/folder/anchor%20%28test%29%21%2A%27live.mp4", canonicalUri);
        Assert.Equal("https://proxy.example.com/minio/s3/recordings/folder/anchor%20%28test%29%21%2A%27live.mp4", requestUri.AbsoluteUri);
    }

    [Fact]
    public async Task BandwidthStatisticsService_GetDailySummaryAsync_sums_peak_bytes_across_multiple_tasks()
    {
        var options = new DbContextOptionsBuilder<LiveRecorderDbContext>()
            .UseInMemoryDatabase($"bw-summary-{Guid.NewGuid()}")
            .Options;
        await using var dbContext = new LiveRecorderDbContext(options);

        var session1 = Guid.NewGuid();
        var task1 = Guid.NewGuid();
        var task2 = Guid.NewGuid();
        var day = new DateTimeOffset(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);

        const long oneMb = 1024L * 1024L;
        dbContext.SystemLogEntries.AddRange(
            new SystemLogEntry(SystemLogLevel.Info, "Bandwidth", "bandwidth_sample", $$"""{"bytesDownloaded":{{oneMb}},"bitrateKbps":100}""", liveRoomId: null, recordSessionId: session1, recordTaskId: task1, createdAt: day),
            new SystemLogEntry(SystemLogLevel.Info, "Bandwidth", "bandwidth_sample", $$"""{"bytesDownloaded":{{2 * oneMb}},"bitrateKbps":200}""", liveRoomId: null, recordSessionId: session1, recordTaskId: task1, createdAt: day.AddSeconds(5)),
            new SystemLogEntry(SystemLogLevel.Info, "Bandwidth", "bandwidth_sample", $$"""{"bytesDownloaded":{{4 * oneMb}},"bitrateKbps":300}""", liveRoomId: null, recordSessionId: session1, recordTaskId: task2, createdAt: day.AddSeconds(10)));
        await dbContext.SaveChangesAsync();

        var service = new BandwidthStatisticsService(new SystemLogRepository(dbContext));
        var summary = await service.GetDailySummaryAsync(new DateOnly(2026, 6, 15), utcOffsetMinutes: 0);

        Assert.NotNull(summary);
        Assert.Equal(6.0, summary!.TotalTrafficMB, 3);
        Assert.Equal(300.0, summary.PeakBitrateKbps);
    }

    [Fact]
    public void WebhookNotificationService_BuildRequestBody_is_single_pass_and_prevents_second_order_injection()
    {
        var payload = new Dictionary<string, object?>();
        var variables = new Dictionary<string, object?>
        {
            ["summary"] = "Title contains {{detail}} literal",
            ["detail"] = "SECRET_SHOULD_NOT_EXPAND"
        };

        var json = WebhookNotificationService.BuildRequestBody(
            """{"title": "{{summary}}", "nested": "prefix {{summary}}"}""",
            payload,
            variables);

        using var doc = JsonDocument.Parse(json);
        Assert.Equal("Title contains {{detail}} literal", doc.RootElement.GetProperty("title").GetString());
        Assert.Equal("prefix Title contains {{detail}} literal", doc.RootElement.GetProperty("nested").GetString());
    }

    [Fact]
    public async Task SystemSettingsService_UpdateAsync_handles_null_strings_and_nested_dtos_without_nre()
    {
        var options = new DbContextOptionsBuilder<LiveRecorderDbContext>()
            .UseInMemoryDatabase($"settings-null-{Guid.NewGuid()}")
            .Options;
        await using var dbContext = new LiveRecorderDbContext(options);

        var service = new SystemSettingsService(new AppSettingRepository(dbContext), dbContext);
        var request = new UpdateSystemSettingsRequest
        {
            FfmpegPath = null!,
            OutputRoot = null!,
            OutputDirectoryTemplate = null!,
            OutputFileNameTemplate = null!,
            DefaultQuality = null!,
            WebDavUpload = null!,
            S3Upload = null!,
            OpenListUpload = null!,
            PlatformRequestSettings = null!
        };

        var updated = await service.UpdateAsync(request);
        Assert.NotNull(updated);
        Assert.Equal("ffmpeg", updated.FfmpegPath);
        Assert.NotEmpty(updated.OutputRoot);
    }

    [Fact]
    public void CleanupOperation_AppendWarnings_caps_distinct_warnings_at_max_limit()
    {
        var op = new CleanupOperation(CleanupOperationKind.Selected, deleteFiles: true, filtersJson: "{}", DateTimeOffset.UtcNow);
        op.SetTotalSessionCount(200);
        var warnings = Enumerable.Range(1, 150).Select(i => $"Warning #{i}").ToList();
        op.ApplyBatchProgress(150, 0, 0, 0, 0, 0, 0, warnings);

        var stored = op.GetWarnings();
        Assert.Equal(CleanupOperation.MaxWarnings, stored.Count);
        Assert.Contains("Additional warnings were omitted", stored[^1]);
    }

    [Fact]
    public void LiveRoomPollingBackgroundService_RequiresOfflineConfirmation_only_when_transitioning_from_live()
    {
        Assert.True(LiveRoomPollingBackgroundService.RequiresOfflineConfirmation(LiveRoomAvailabilityStatus.Live, isLive: false));
        Assert.False(LiveRoomPollingBackgroundService.RequiresOfflineConfirmation(LiveRoomAvailabilityStatus.Offline, isLive: false));
        Assert.False(LiveRoomPollingBackgroundService.RequiresOfflineConfirmation(LiveRoomAvailabilityStatus.Unknown, isLive: false));
        Assert.False(LiveRoomPollingBackgroundService.RequiresOfflineConfirmation(LiveRoomAvailabilityStatus.Live, isLive: true));
    }

    [Fact]
    public async Task RecoveryService_AcceptRecordingArtifactAsync_writes_skipped_completion_dispatch_for_short_artifact()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"lr-short-accept-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(tempFile, new byte[1024]);

        try
        {
            var options = new DbContextOptionsBuilder<LiveRecorderDbContext>()
                .UseInMemoryDatabase($"recovery-accept-{Guid.NewGuid()}")
                .Options;
            await using var dbContext = new LiveRecorderDbContext(options);

            var now = DateTimeOffset.UtcNow;
            var room = new LiveRoom(
                LivePlatformType.Bilibili,
                "998877",
                "https://live.bilibili.com/998877",
                "https://live.bilibili.com/998877",
                now);
            var session = new RecordSession(
                room.Id,
                "origin",
                RecordOutputFormat.Mp4,
                RecordSaveMode.SingleFile,
                now);
            var task = new RecordTask(
                room.Id,
                session.Id,
                1,
                "origin",
                RecordOutputFormat.Mp4,
                now);
            task.MarkFailed("short fragment", now);
            var result = new RecordResult(
                task.Id,
                tempFile,
                1024,
                3.2,
                danmakuFilePath: null,
                danmakuMessageCount: 0,
                finalStatus: RecordTaskStatus.Failed,
                errorMessage: "short fragment",
                createdAt: now);

            dbContext.LiveRooms.Add(room);
            dbContext.RecordSessions.Add(session);
            dbContext.RecordTasks.Add(task);
            dbContext.RecordResults.Add(result);
            await dbContext.SaveChangesAsync();

            var recoveryService = new RecoveryService(
                dbContext,
                systemSettingsService: null!,
                storageGuardService: null!,
                ffmpegService: null!,
                recordService: null!,
                new StubVideoMetadataService(new VideoMetadata(3.2, 1920, 1080, "h264", "aac", 30, 2000000)),
                new NoOpLogService());

            var action = await recoveryService.AcceptRecordingArtifactAsync(task.Id, confirmShortArtifact: true);

            Assert.Equal(1, action.SuccessCount);
            var dispatch = await dbContext.RecordCompletionDispatches.SingleOrDefaultAsync(item => item.RecordTaskId == task.Id);
            Assert.NotNull(dispatch);
            Assert.NotNull(dispatch!.CompletedAt);
            Assert.True(dispatch.ScriptDispatched);
            Assert.True(dispatch.UploadDispatched);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    private sealed class StubVideoMetadataService : IVideoMetadataService
    {
        private readonly VideoMetadata? _metadata;

        public StubVideoMetadataService(VideoMetadata? metadata) => _metadata = metadata;

        public Task<VideoMetadata?> ExtractMetadataAsync(string filePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(_metadata);

        public Task<string?> GenerateThumbnailAsync(string filePath, string outputDir, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    private sealed class NoOpLogService : ISystemLogService
    {
        public Task WriteAsync(
            SystemLogLevel level,
            string category,
            string message,
            string? detail = null,
            Guid? liveRoomId = null,
            Guid? recordSessionId = null,
            Guid? recordTaskId = null,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<LiveRecorder.Application.Models.Logs.SystemLogDto>> ListAsync(
            Guid? liveRoomId = null,
            Guid? recordSessionId = null,
            Guid? recordTaskId = null,
            SystemLogLevel? level = null,
            string? content = null,
            int take = 200,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LiveRecorder.Application.Models.Logs.SystemLogDto>>([]);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_responder(request));
    }

    private sealed class SingleClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public SingleClientFactory(HttpMessageHandler handler)
        {
            _handler = handler;
        }

        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }
}
