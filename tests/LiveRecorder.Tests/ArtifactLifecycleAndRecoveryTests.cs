using System.Text.Json;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.Media;
using LiveRecorder.Application.Models.Recovery;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Application.Services;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using LiveRecorder.Infrastructure.Services;
using LiveRecorder.WebApi.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiveRecorder.Tests;

public sealed class ArtifactLifecycleAndRecoveryTests
{
    [Theory]
    [InlineData("/recordings/demo.recording.ts", "/recordings/demo.mp4")]
    [InlineData("/recordings/demo.ts", "/recordings/demo.mp4")]
    [InlineData("/recordings/demo.MP4", "/recordings/demo.mp4")]
    public void FfmpegService_ResolveTranscodeTargetPath_strips_recording_suffix(string source, string expected)
    {
        var actual = FfmpegService.ResolveTranscodeTargetPath(source);
        Assert.Equal(expected, actual, ignoreCase: true);
    }

    [Fact]
    public async Task MediaBrowserService_BrowseAsync_hides_internal_dotdirs_and_temp_artifacts()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, ".thumbnails"));
            Directory.CreateDirectory(Path.Combine(root, ".liverecorder-recovery", "session1"));
            Directory.CreateDirectory(Path.Combine(root, "AnchorA"));
            await File.WriteAllTextAsync(Path.Combine(root, "valid.mp4"), "video");
            await File.WriteAllTextAsync(Path.Combine(root, "valid.mp4.remux.mp4"), "temp");
            await File.WriteAllTextAsync(Path.Combine(root, "broken.mp4.repairing"), "temp");
            await File.WriteAllTextAsync(Path.Combine(root, ".concat.ffconcat"), "temp");
            await File.WriteAllTextAsync(Path.Combine(root, "seg.segments.json.123.tmp"), "temp");
            await File.WriteAllTextAsync(Path.Combine(root, "merged.mp4.partial.mp4"), "temp");
            await File.WriteAllTextAsync(Path.Combine(root, ".thumbnails", "valid.mp4.jpg"), "thumb");

            var settingsService = new StubSystemSettingsService(root);
            var service = new MediaBrowserService(settingsService, new StubFfmpegService(), new StubVideoMetadataService());

            var response = await service.BrowseAsync(null, includeMetadata: false);

            Assert.Equal(["AnchorA", "valid.mp4"], response.Items.Select(static i => i.Name).ToArray());
        }
        finally
        {
            TryDeleteDir(root);
        }
    }

    [Fact]
    public async Task StartupRecovery_RepairUnclosedDanmakuXml_closes_truncated_files_and_skips_valid_files()
    {
        var root = CreateTempDirectory();
        try
        {
            var truncatedPath = Path.Combine(root, "truncated.xml");
            var validPath = Path.Combine(root, "valid.xml");
            await File.WriteAllTextAsync(truncatedPath, "<?xml version=\"1.0\"?>\n<i>\n<d p=\"1,1,25,16777215,0,0,0,0\">hello</d>\n<d p=\"2,1");
            await File.WriteAllTextAsync(validPath, "<?xml version=\"1.0\"?>\n<i>\n<d p=\"1,1,25,16777215,0,0,0,0\">ok</d>\n</i>\n");

            var oldTime = DateTime.UtcNow.AddMinutes(-5);
            File.SetLastWriteTimeUtc(truncatedPath, oldTime);
            File.SetLastWriteTimeUtc(validPath, oldTime);

            var repaired = await StartupArtifactRecoveryHostedService.RepairUnclosedDanmakuXmlFilesAsync(root, CancellationToken.None);

            Assert.Equal(1, repaired);
            var repairedText = await File.ReadAllTextAsync(truncatedPath);
            Assert.Contains("</i>", repairedText);
            Assert.DoesNotContain("<d p=\"2,1", repairedText);
        }
        finally
        {
            TryDeleteDir(root);
        }
    }

    [Fact]
    public async Task StartupRecovery_ReconcileMergeRecoveryManifests_rolls_back_staging_and_finalizes_completed()
    {
        var root = CreateTempDirectory();
        try
        {
            // Staging merge leftover
            var stagingMerged = Path.Combine(root, "clip-merged.mp4");
            var stagingPartial = stagingMerged + ".partial.mp4";
            await File.WriteAllTextAsync(stagingPartial, "partial");
            var stagingDir = Path.Combine(root, ".liverecorder-recovery", "sess1", "merge1");
            Directory.CreateDirectory(stagingDir);
            await File.WriteAllTextAsync(
                Path.Combine(stagingDir, "manifest.json"),
                JsonSerializer.Serialize(new { state = "staging", mergedPath = stagingMerged }));

            // Completed merge with leftover original source
            var completedMerged = Path.Combine(root, "done-merged.mp4");
            var leftoverSource = Path.Combine(root, "done-part1.mp4");
            await File.WriteAllTextAsync(completedMerged, "merged");
            await File.WriteAllTextAsync(leftoverSource, "source");
            var completedDir = Path.Combine(root, ".liverecorder-recovery", "sess2", "merge2");
            Directory.CreateDirectory(completedDir);
            await File.WriteAllTextAsync(
                Path.Combine(completedDir, "manifest.json"),
                JsonSerializer.Serialize(new
                {
                    state = "completed",
                    mergedPath = completedMerged,
                    sources = new[] { new { videoPath = leftoverSource, danmakuPath = (string?)null } }
                }));

            var (rolledBack, finalized) = await StartupArtifactRecoveryHostedService.ReconcileMergeRecoveryManifestsAsync(root, CancellationToken.None);

            Assert.Equal(1, rolledBack);
            Assert.Equal(1, finalized);
            Assert.False(File.Exists(stagingPartial));
            Assert.False(Directory.Exists(stagingDir));
            Assert.True(File.Exists(completedMerged));
            Assert.False(File.Exists(leftoverSource));
            Assert.True(Directory.Exists(completedDir));
        }
        finally
        {
            TryDeleteDir(root);
        }
    }

    [Fact]
    public async Task ArtifactGarbageCollector_sweeps_safe_residue_and_scans_orphan_media_while_protecting_referenced_files()
    {
        var root = CreateTempDirectory();
        try
        {
            await using var db = CreateInMemoryDb();
            var now = DateTimeOffset.UtcNow;
            var room = new LiveRoom(LivePlatformType.Douyin, "https://live.douyin.com/123", "123", "https://live.douyin.com/123", now);
            var session = new RecordSession(room.Id, "origin", RecordOutputFormat.Mp4, RecordSaveMode.SingleFile, now);
            session.MarkCompleted(now);
            var referencedPath = Path.Combine(root, "Anchor", "referenced.mp4");
            Directory.CreateDirectory(Path.GetDirectoryName(referencedPath)!);
            await File.WriteAllTextAsync(referencedPath, "referenced-video-content");
            var task = new RecordTask(room.Id, session.Id, 1, "origin", RecordOutputFormat.Mp4, now);
            task.MarkCompleted(now, 120);
            var result = new RecordResult(task.Id, referencedPath, 24, 120, null, 0, RecordTaskStatus.Completed, null, now);

            db.LiveRooms.Add(room);
            db.RecordSessions.Add(session);
            db.RecordTasks.Add(task);
            db.RecordResults.Add(result);
            await db.SaveChangesAsync();

            // Create orphan media, temp file, orphan thumbnail, valid thumbnail, expired recovery dir, and empty dir
            var orphanMedia = Path.Combine(root, "Anchor", "unreferenced.mp4");
            var tempRemux = Path.Combine(root, "Anchor", "old.mp4.remux.mp4");
            var thumbDir = Path.Combine(root, ".thumbnails");
            Directory.CreateDirectory(thumbDir);
            var validThumb = Path.Combine(thumbDir, "Anchor_referenced.mp4.jpg");
            var orphanThumb = Path.Combine(thumbDir, "Anchor_deleted.mp4.jpg");
            var expiredRecoveryDir = Path.Combine(root, ".liverecorder-recovery", "oldsess", "merge1");
            Directory.CreateDirectory(expiredRecoveryDir);
            var expiredRecoveryFile = Path.Combine(expiredRecoveryDir, "backup.mp4");
            var emptyDir = Path.Combine(root, "EmptyRoom", "2026");
            Directory.CreateDirectory(emptyDir);

            await File.WriteAllTextAsync(orphanMedia, "orphan-video");
            await File.WriteAllTextAsync(tempRemux, "remux-temp");
            await File.WriteAllTextAsync(validThumb, "valid-thumb");
            await File.WriteAllTextAsync(orphanThumb, "orphan-thumb");
            await File.WriteAllTextAsync(expiredRecoveryFile, "old-backup");

            var oldUtc = DateTime.UtcNow.AddDays(-10);
            foreach (var p in new[] { orphanMedia, tempRemux, validThumb, orphanThumb, expiredRecoveryFile })
            {
                File.SetLastWriteTimeUtc(p, oldUtc);
            }
            Directory.SetLastWriteTimeUtc(emptyDir, oldUtc);

            var gc = new ArtifactGarbageCollectorService(
                db,
                new StubSystemSettingsService(root),
                new StubFfmpegService(),
                NullLogger<ArtifactGarbageCollectorService>.Instance);

            var gcResult = await gc.RunSafeCleanupAsync(CancellationToken.None);

            Assert.Equal(1, gcResult.DeletedTempFiles);
            Assert.Equal(1, gcResult.DeletedOrphanThumbnails);
            Assert.Equal(1, gcResult.DeletedExpiredRecoveryDirs);
            Assert.True(gcResult.DeletedEmptyDirectories >= 1);
            Assert.True(File.Exists(referencedPath));
            Assert.True(File.Exists(validThumb));
            Assert.True(File.Exists(orphanMedia)); // Auto GC does NOT delete unreferenced media without user action!

            // Manual scan should detect the orphan media file and NOT the DB-referenced file
            var scan = await gc.ScanOrphanArtifactsAsync(CancellationToken.None);
            Assert.Single(scan.Items);
            Assert.Equal("Anchor/unreferenced.mp4", scan.Items[0].RelativePath);
            Assert.Equal(OrphanArtifactCategories.OrphanMediaFiles, scan.Items[0].Category);

            // Manual cleanup deletes selected category
            var cleanup = await gc.CleanupOrphanArtifactsAsync(new OrphanArtifactCleanupRequest
            {
                Categories = [OrphanArtifactCategories.OrphanMediaFiles],
                PruneEmptyDirectories = true
            });
            Assert.Equal(1, cleanup.DeletedFileCount);
            Assert.False(File.Exists(orphanMedia));
            Assert.True(File.Exists(referencedPath));
        }
        finally
        {
            TryDeleteDir(root);
        }
    }

    [Fact]
    public void RecordService_IsUploadProtected_returns_true_when_pending_remote_cleanup_exists_even_if_failed()
    {
        var now = DateTimeOffset.UtcNow;
        var task = new RecordTask(Guid.NewGuid(), Guid.NewGuid(), 1, "origin", RecordOutputFormat.Mp4, now);
        var job = new RecordUploadJob(
            task.Id,
            "https://openlist.local",
            "/tmp/a.mp4",
            "/remote/a.mp4",
            1024,
            null,
            null,
            null,
            deleteLocalFilesAfterUpload: false,
            requestedAt: now);
        job.RefreshForArtifactDrift(
            "https://openlist.local",
            "/tmp/a-merged.mp4",
            "/remote/a-merged.mp4",
            2048,
            null,
            null,
            null,
            deleteLocalFilesAfterUpload: false,
            uploadedVideoPath: "/remote/a.mp4",
            uploadedDanmakuPath: null,
            requestedAt: now);
        job.MarkFailed("permanent failure", now);

        typeof(RecordTask).GetProperty(nameof(RecordTask.UploadJob))!.SetValue(task, job);

        Assert.True(RecordService.IsUploadProtected(task));
    }

    [Fact]
    public async Task MediaBrowserController_CreateTicket_and_StreamByTicket_serves_file_with_range_support()
    {
        var root = CreateTempDirectory();
        try
        {
            var videoPath = Path.Combine(root, "sample.mp4");
            await File.WriteAllTextAsync(videoPath, "fake-mp4-bytes");

            using var cache = new MemoryCache(new MemoryCacheOptions());
            var mediaService = new MediaBrowserService(new StubSystemSettingsService(root), new StubFfmpegService(), new StubVideoMetadataService());
            var controller = new MediaBrowserController(mediaService, null!, cache);

            var createResult = await controller.CreateTicket(new CreateMediaTicketRequest
            {
                RelativePath = "sample.mp4",
                Download = false
            });

            var ok = Assert.IsType<OkObjectResult>(createResult.Result);
            var dto = Assert.IsType<MediaTicketDto>(ok.Value);
            Assert.StartsWith("/api/media/stream/", dto.Url);

            var streamResult = Assert.IsType<PhysicalFileResult>(controller.StreamByTicket(dto.Ticket));
            Assert.Equal("video/mp4", streamResult.ContentType);
            Assert.True(streamResult.EnableRangeProcessing);

            Assert.IsType<NotFoundResult>(controller.StreamByTicket("invalid-ticket"));
        }
        finally
        {
            TryDeleteDir(root);
        }
    }

    private static LiveRecorderDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<LiveRecorderDbContext>()
            .UseInMemoryDatabase($"artifact-lifecycle-{Guid.NewGuid():N}")
            .Options;
        return new LiveRecorderDbContext(options);
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lr-artifact-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDeleteDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }

    private sealed class StubSystemSettingsService(string outputRoot) : ISystemSettingsService
    {
        public Task<SystemSettingsDto> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new SystemSettingsDto { OutputRoot = outputRoot });

        public Task<SystemSettingsDto> UpdateAsync(UpdateSystemSettingsRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubVideoMetadataService : IVideoMetadataService
    {
        public Task<VideoMetadata?> ExtractMetadataAsync(string filePath, CancellationToken cancellationToken = default) =>
            Task.FromResult<VideoMetadata?>(new VideoMetadata(60, 1920, 1080, "h264", "aac", 30, 2000000));

        public Task<string?> GenerateThumbnailAsync(string filePath, string outputDir, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    private sealed class StubFfmpegService : IFfmpegService
    {
        public bool IsRunning(Guid recordSessionId) => false;
        public Task StartAsync(RecordSession recordSession, RecordTask initialTask, LiveRecorder.Application.Abstractions.Platforms.StreamUrlResult streamUrlResult, RecordingExecutionSettings recordingSettings, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task CompleteAsync(Guid recordSessionId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(Guid recordSessionId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> StopAndWaitAsync(Guid recordSessionId, bool markAsCompletedOnExit, TimeSpan timeout, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> KillAndWaitAsync(Guid recordSessionId, TimeSpan timeout, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<int> StopAllAndWaitAsync(TimeSpan gracefulTimeout, TimeSpan forceKillTimeout, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<bool> TryReconcileInactiveSessionAsync(Guid recordSessionId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<int> RecoverOrphanedTerminalSessionTasksAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> RecoverStalePendingSessionsAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<bool> TryRecoverOrphanedTerminalTaskAsync(Guid recordTaskId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> StartManualFinalizeTaskAsync(Guid recordTaskId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> ExecuteManualFinalizeTaskAsync(Guid recordTaskId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> StartArtifactRepairAsync(Guid recordTaskId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> ExecuteArtifactRepairAsync(Guid recordTaskId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<int> ResumeArtifactRepairsAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> ResumePausedFinalizationsAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> ResumeRecoveringSessionsAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public IReadOnlyDictionary<Guid, RecordTaskRuntimeState> GetTaskRuntimeStates(IReadOnlyCollection<Guid> recordTaskIds) =>
            new Dictionary<Guid, RecordTaskRuntimeState>();
        public Task<TranscodeMediaFileResultDto> StartManualFinalizeFileAsync(string sourceFilePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TranscodeMediaFileResultDto { Success = false, Message = "stub" });
        public Task<TranscodeMediaFileResultDto> ExecuteManualFinalizeFileAsync(string sourceFilePath, Action<double?, string?>? onProgress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TranscodeMediaFileResultDto { Success = false, Message = "stub" });
    }
}
