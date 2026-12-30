using System.Text;
using System.Text.Json;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

/// <summary>
/// Runs once after startup (independent of background polling toggle) to converge
/// crash/restart residue: orphan active sessions, stuck direct uploads, unclosed
/// danmaku XML files, staging merge rollbacks, and an initial safe artifact GC sweep.
/// </summary>
public sealed class StartupArtifactRecoveryHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IFfmpegService _ffmpegService;
    private readonly ILogger<StartupArtifactRecoveryHostedService> _logger;

    public StartupArtifactRecoveryHostedService(
        IServiceScopeFactory serviceScopeFactory,
        IFfmpegService ffmpegService,
        ILogger<StartupArtifactRecoveryHostedService> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _ffmpegService = ffmpegService;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var completed = false;
        while (!stoppingToken.IsCancellationRequested && !completed)
        {
            try
            {
                if (DatabaseCircuitBreaker.IsOpen)
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
                    continue;
                }

                await RunStartupPassAsync(stoppingToken);
                completed = true;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (DatabaseCircuitOpenException)
            {
                await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Startup artifact recovery pass failed; will retry in 15 seconds.");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        // Run an initial safe GC sweep 30 seconds after startup reconciliation finishes.
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            using var gcScope = _serviceScopeFactory.CreateScope();
            var gc = gcScope.ServiceProvider.GetRequiredService<ArtifactGarbageCollectorService>();
            await gc.RunSafeCleanupAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Application shutting down.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Initial startup safe artifact GC sweep failed.");
        }
    }

    internal async Task RunStartupPassAsync(CancellationToken cancellationToken)
    {
        using var scope = _serviceScopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
        var settingsService = scope.ServiceProvider.GetRequiredService<ISystemSettingsService>();

        // 1. Reconcile ALL active-status RecordSessions regardless of polling toggle or room enabled state.
        var activeSessionIds = await dbContext.RecordSessions
            .AsNoTracking()
            .Where(static s =>
                s.Status == RecordSessionStatus.Pending ||
                s.Status == RecordSessionStatus.Starting ||
                s.Status == RecordSessionStatus.Running ||
                s.Status == RecordSessionStatus.Stopping)
            .Select(static s => s.Id)
            .ToListAsync(cancellationToken);

        foreach (var sessionId in activeSessionIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await _ffmpegService.TryReconcileInactiveSessionAsync(sessionId, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to reconcile inactive session {SessionId} during startup.", sessionId);
            }
        }

        // 2. Auto-resume any restart-interrupted finalizations (Processing without [cancelled]/[artifact-repair]).
        try
        {
            await _ffmpegService.ResumePausedFinalizationsAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to resume paused finalizations during startup.");
        }

        // 3. Reset non-OpenList (WebDAV/S3) uploads stuck in Uploading across restart.
        var stuckDirectUploads = await dbContext.RecordResults
            .Include(static r => r.RecordTask)
            .ThenInclude(static t => t!.UploadJob)
            .Where(static r =>
                r.UploadStatus == RecordArtifactUploadStatus.Uploading &&
                r.RecordTask != null &&
                r.RecordTask.UploadJob == null)
            .ToListAsync(cancellationToken);

        if (stuckDirectUploads.Count > 0)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var result in stuckDirectUploads)
            {
                result.MarkUploadFailed(result.LastUploadProvider ?? "Direct", "应用重启中断，请重试上传。", now);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Reset {Count} restart-interrupted direct upload(s) to Failed.", stuckDirectUploads.Count);
        }

        // 4. Repair unclosed danmaku XML files & converge .liverecorder-recovery staging/completed manifests.
        var settings = await settingsService.GetAsync(cancellationToken);
        var outputRoot = Path.GetFullPath(
            string.IsNullOrWhiteSpace(settings.OutputRoot) ? "recordings" : settings.OutputRoot,
            AppContext.BaseDirectory);

        if (Directory.Exists(outputRoot))
        {
            var repairedXmlCount = await RepairUnclosedDanmakuXmlFilesAsync(outputRoot, cancellationToken);
            var (rolledBackStaging, finalizedCompleted) = await ReconcileMergeRecoveryManifestsAsync(outputRoot, cancellationToken);
            if (activeSessionIds.Count > 0 || repairedXmlCount > 0 || rolledBackStaging > 0 || finalizedCompleted > 0)
            {
                _logger.LogInformation(
                    "Startup artifact recovery pass completed: activeSessions={ActiveSessions}, repairedXml={RepairedXml}, rolledBackMerges={RolledBackMerges}, finalizedMerges={FinalizedMerges}",
                    activeSessionIds.Count,
                    repairedXmlCount,
                    rolledBackStaging,
                    finalizedCompleted);
            }
        }
    }

    internal static async Task<int> RepairUnclosedDanmakuXmlFilesAsync(string outputRoot, CancellationToken cancellationToken)
    {
        var repaired = 0;
        var cutoff = DateTimeOffset.UtcNow.AddSeconds(-30);
        foreach (var xmlPath in EnumerateFilesSafe(outputRoot, "*.xml"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var info = new FileInfo(xmlPath);
                if (!info.Exists || info.Length == 0 || info.LinkTarget is not null)
                {
                    continue;
                }

                if (new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero) > cutoff)
                {
                    continue;
                }

                // Read head + tail safely without loading giant files into memory.
                var head = await ReadHeadTextAsync(xmlPath, 512, cancellationToken);
                if (!head.Contains("<i", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var tail = await ReadTailTextAsync(xmlPath, 256, cancellationToken);
                if (tail.Contains("</i>", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // If truncated mid-tag (e.g. "<d p=..."), trim incomplete trailing line back to last '>'.
                await using var stream = new FileStream(xmlPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                var scanBytes = (int)Math.Min(stream.Length, 4096);
                stream.Seek(-scanBytes, SeekOrigin.End);
                var buffer = new byte[scanBytes];
                var read = await stream.ReadAsync(buffer.AsMemory(0, scanBytes), cancellationToken);
                var tailSegment = Encoding.UTF8.GetString(buffer, 0, read);
                var lastClose = tailSegment.LastIndexOf('>');
                if (lastClose >= 0 && lastClose < tailSegment.Length - 1)
                {
                    var trailingGarbageBytes = Encoding.UTF8.GetByteCount(tailSegment[(lastClose + 1)..]);
                    stream.SetLength(stream.Length - trailingGarbageBytes);
                }

                stream.Seek(0, SeekOrigin.End);
                var closingBytes = Encoding.UTF8.GetBytes("\n</i>\n");
                await stream.WriteAsync(closingBytes, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                repaired++;
            }
            catch
            {
                // Best-effort repair; leave untouched if file is locked or unreadable.
            }
        }

        return repaired;
    }

    internal static async Task<(int RolledBackStaging, int FinalizedCompleted)> ReconcileMergeRecoveryManifestsAsync(
        string outputRoot,
        CancellationToken cancellationToken)
    {
        var rolledBack = 0;
        var finalized = 0;

        foreach (var manifestPath in EnumerateFilesSafe(outputRoot, "manifest.json"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!manifestPath.Contains(".liverecorder-recovery", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                var json = await File.ReadAllTextAsync(manifestPath, cancellationToken);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                var state = root.TryGetProperty("state", out var stateEl) ? stateEl.GetString() : null;
                var mergeDir = Path.GetDirectoryName(manifestPath);
                if (string.IsNullOrWhiteSpace(mergeDir))
                {
                    continue;
                }

                if (string.Equals(state, "staging", StringComparison.OrdinalIgnoreCase))
                {
                    // Crash happened before merge committed to DB: delete any .partial staging file and the staging recovery dir.
                    if (root.TryGetProperty("mergedPath", out var mergedPathEl) && mergedPathEl.GetString() is { Length: > 0 } mergedPath)
                    {
                        var ext = Path.GetExtension(mergedPath);
                        TryDeleteFileQuietly(mergedPath + ".partial" + ext);
                        TryDeleteFileQuietly(Path.ChangeExtension(mergedPath, ".xml") + ".partial.xml");
                    }

                    Directory.Delete(mergeDir, recursive: true);
                    rolledBack++;
                }
                else if (string.Equals(state, "completed", StringComparison.OrdinalIgnoreCase))
                {
                    // Merge committed to DB; ensure leftover original source files (whose copies exist in recovery dir) are removed.
                    var mergedPath = root.TryGetProperty("mergedPath", out var mp) ? mp.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(mergedPath) && File.Exists(mergedPath) &&
                        root.TryGetProperty("sources", out var sourcesEl) && sourcesEl.ValueKind == JsonValueKind.Array)
                    {
                        var cleanedAny = false;
                        foreach (var src in sourcesEl.EnumerateArray())
                        {
                            if (src.TryGetProperty("videoPath", out var vp) && vp.GetString() is { Length: > 0 } videoPath &&
                                !string.Equals(videoPath, mergedPath, StringComparison.OrdinalIgnoreCase) &&
                                File.Exists(videoPath))
                            {
                                TryDeleteFileQuietly(videoPath);
                                cleanedAny = true;
                            }

                            if (src.TryGetProperty("danmakuPath", out var dp) && dp.GetString() is { Length: > 0 } danmakuPath &&
                                File.Exists(danmakuPath))
                            {
                                TryDeleteFileQuietly(danmakuPath);
                                cleanedAny = true;
                            }
                        }

                        if (cleanedAny)
                        {
                            finalized++;
                        }
                    }
                }
            }
            catch
            {
                // Ignore malformed or locked manifests.
            }
        }

        return (rolledBack, finalized);
    }

    private static async Task<string> ReadHeadTextAsync(string path, int maxBytes, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var len = (int)Math.Min(stream.Length, maxBytes);
        var buf = new byte[len];
        var read = await stream.ReadAsync(buf.AsMemory(0, len), cancellationToken);
        return Encoding.UTF8.GetString(buf, 0, read);
    }

    private static async Task<string> ReadTailTextAsync(string path, int maxBytes, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var len = (int)Math.Min(stream.Length, maxBytes);
        stream.Seek(-len, SeekOrigin.End);
        var buf = new byte[len];
        var read = await stream.ReadAsync(buf.AsMemory(0, len), cancellationToken);
        return Encoding.UTF8.GetString(buf, 0, read);
    }

    private static IEnumerable<string> EnumerateFilesSafe(string root, string searchPattern)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            string[] files;
            string[] subdirs;
            try
            {
                files = Directory.GetFiles(dir, searchPattern);
                subdirs = Directory.GetDirectories(dir);
            }
            catch
            {
                continue;
            }

            foreach (var f in files)
            {
                yield return f;
            }

            foreach (var sd in subdirs)
            {
                try
                {
                    if (new DirectoryInfo(sd).LinkTarget is not null)
                    {
                        continue;
                    }
                }
                catch
                {
                    continue;
                }

                stack.Push(sd);
            }
        }
    }

    private static void TryDeleteFileQuietly(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore.
        }
    }
}
