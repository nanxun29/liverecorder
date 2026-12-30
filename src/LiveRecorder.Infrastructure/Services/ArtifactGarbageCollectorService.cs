using System.Text.Json;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.Recovery;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class ArtifactGarbageCollectorService
{
    internal static readonly TimeSpan AutoSweepGracePeriod = TimeSpan.FromHours(1);
    internal static readonly TimeSpan RecoveryBackupRetention = TimeSpan.FromDays(7);
    private const int MaxReturnedItems = 500;

    private static readonly string[] MediaExtensions = [".mp4", ".ts", ".mkv", ".flv", ".xml"];
    private static readonly string[] VideoExtensions = [".mp4", ".ts", ".mkv", ".flv"];

    private readonly LiveRecorderDbContext _dbContext;
    private readonly ISystemSettingsService _settingsService;
    private readonly IFfmpegService _ffmpegService;
    private readonly ILogger<ArtifactGarbageCollectorService> _logger;

    public ArtifactGarbageCollectorService(
        LiveRecorderDbContext dbContext,
        ISystemSettingsService settingsService,
        IFfmpegService ffmpegService,
        ILogger<ArtifactGarbageCollectorService> logger)
    {
        _dbContext = dbContext;
        _settingsService = settingsService;
        _ffmpegService = ffmpegService;
        _logger = logger;
    }

    public async Task<SafeArtifactGcResultDto> RunSafeCleanupAsync(
        CancellationToken cancellationToken = default,
        TimeSpan? gracePeriodOverride = null,
        TimeSpan? recoveryRetentionOverride = null)
    {
        var settings = await _settingsService.GetAsync(cancellationToken);
        var outputRoot = ResolveOutputRoot(settings.OutputRoot);
        var gracePeriod = gracePeriodOverride ?? AutoSweepGracePeriod;
        var recoveryRetention = recoveryRetentionOverride ?? RecoveryBackupRetention;
        var now = DateTimeOffset.UtcNow;

        var deletedTempFiles = 0;
        var deletedSystemTempLogs = 0;
        var deletedOrphanThumbnails = 0;
        var deletedExpiredRecoveryDirs = 0;
        var deletedEmptyDirectories = 0;
        long freedBytes = 0;

        // 1. Sweep orphaned event-script temp logs in OS temp directory.
        (deletedSystemTempLogs, var tempLogBytes) = SweepSystemTempScriptLogs(now - gracePeriod, cancellationToken);
        freedBytes += tempLogBytes;

        if (!Directory.Exists(outputRoot))
        {
            return new SafeArtifactGcResultDto
            {
                DeletedSystemTempLogs = deletedSystemTempLogs,
                FreedBytes = freedBytes
            };
        }

        var activeSessionIds = await GetActiveSessionIdKeysAsync(cancellationToken);

        // 2. Sweep internal temp files under OutputRoot (older than grace period).
        var tempCutoff = now - gracePeriod;
        foreach (var filePath in SafeEnumerateFiles(outputRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsInternalTempFile(filePath, outputRoot))
            {
                continue;
            }

            if (TryDeleteOldFile(filePath, tempCutoff, out var size))
            {
                deletedTempFiles++;
                freedBytes += size;
            }
        }

        // 3. Sweep expired .liverecorder-recovery directories (>7d by default).
        var recoveryCutoff = now - recoveryRetention;
        (deletedExpiredRecoveryDirs, var recoveryBytes) = SweepExpiredRecoveryDirectories(
            outputRoot,
            activeSessionIds,
            recoveryCutoff,
            cancellationToken);
        freedBytes += recoveryBytes;

        // 4. Sweep orphan thumbnails in {outputRoot}/.thumbnails/*.jpg.
        var expectedThumbs = BuildExpectedThumbnailNames(outputRoot);
        var thumbDir = Path.Combine(outputRoot, ".thumbnails");
        if (Directory.Exists(thumbDir))
        {
            foreach (var thumbFile in SafeEnumerateFiles(thumbDir))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fileName = Path.GetFileName(thumbFile);
                if (fileName.EndsWith(".tmp.jpg", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryDeleteOldFile(thumbFile, tempCutoff, out var tmpSize))
                    {
                        deletedTempFiles++;
                        freedBytes += tmpSize;
                    }
                    continue;
                }

                if (!fileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                    expectedThumbs.Contains(fileName))
                {
                    continue;
                }

                if (TryDeleteOldFile(thumbFile, tempCutoff, out var thumbSize))
                {
                    deletedOrphanThumbnails++;
                    freedBytes += thumbSize;
                }
            }
        }

        // 5. Prune empty directories bottom-up (never deleting outputRoot itself).
        deletedEmptyDirectories = PruneAllEmptyDirectories(outputRoot, now - TimeSpan.FromMinutes(5), cancellationToken);

        if (deletedTempFiles > 0 || deletedSystemTempLogs > 0 || deletedOrphanThumbnails > 0 ||
            deletedExpiredRecoveryDirs > 0 || deletedEmptyDirectories > 0)
        {
            _logger.LogInformation(
                "Safe artifact GC finished under {OutputRoot}: tempFiles={TempFiles}, tempLogs={TempLogs}, orphanThumbs={OrphanThumbs}, expiredRecovery={ExpiredRecovery}, emptyDirs={EmptyDirs}, freedBytes={FreedBytes}",
                outputRoot,
                deletedTempFiles,
                deletedSystemTempLogs,
                deletedOrphanThumbnails,
                deletedExpiredRecoveryDirs,
                deletedEmptyDirectories,
                freedBytes);
        }

        return new SafeArtifactGcResultDto
        {
            DeletedTempFiles = deletedTempFiles,
            DeletedSystemTempLogs = deletedSystemTempLogs,
            DeletedOrphanThumbnails = deletedOrphanThumbnails,
            DeletedExpiredRecoveryDirs = deletedExpiredRecoveryDirs,
            DeletedEmptyDirectories = deletedEmptyDirectories,
            FreedBytes = freedBytes
        };
    }

    public async Task<OrphanArtifactScanResultDto> ScanOrphanArtifactsAsync(
        CancellationToken cancellationToken = default,
        TimeSpan? mediaGracePeriodOverride = null)
    {
        var settings = await _settingsService.GetAsync(cancellationToken);
        var outputRoot = ResolveOutputRoot(settings.OutputRoot);
        var now = DateTimeOffset.UtcNow;
        var mediaCutoff = now - (mediaGracePeriodOverride ?? AutoSweepGracePeriod);

        if (!Directory.Exists(outputRoot))
        {
            return new OrphanArtifactScanResultDto
            {
                OutputRoot = outputRoot,
                ScannedAt = now
            };
        }

        var referencedPaths = await LoadReferencedDiskPathsAsync(outputRoot, cancellationToken);
        var expectedThumbs = BuildExpectedThumbnailNames(outputRoot);
        var activeSessionKeys = await GetActiveSessionIdKeysAsync(cancellationToken);

        var categoryCounts = new Dictionary<string, (int Count, long Bytes)>(StringComparer.Ordinal)
        {
            [OrphanArtifactCategories.TempFiles] = (0, 0),
            [OrphanArtifactCategories.RecoveryBackups] = (0, 0),
            [OrphanArtifactCategories.OrphanThumbnails] = (0, 0),
            [OrphanArtifactCategories.OrphanMediaFiles] = (0, 0)
        };

        var items = new List<OrphanArtifactItemDto>();
        var totalFileCount = 0;
        long totalBytes = 0;
        var truncated = false;

        foreach (var filePath in SafeEnumerateFiles(outputRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();
            FileInfo info;
            try
            {
                info = new FileInfo(filePath);
                if (!info.Exists || info.LinkTarget is not null)
                {
                    continue;
                }
            }
            catch
            {
                continue;
            }

            var relativePath = Path.GetRelativePath(outputRoot, filePath).Replace('\\', '/');
            var category = ClassifyOrphanFile(filePath, relativePath, info, outputRoot, referencedPaths, expectedThumbs, activeSessionKeys, mediaCutoff);
            if (category is null)
            {
                continue;
            }

            var length = info.Length;
            totalFileCount++;
            totalBytes += length;
            var current = categoryCounts[category];
            categoryCounts[category] = (current.Count + 1, current.Bytes + length);

            if (items.Count < MaxReturnedItems)
            {
                items.Add(new OrphanArtifactItemDto
                {
                    RelativePath = relativePath,
                    Category = category,
                    SizeBytes = length,
                    LastModifiedAt = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)
                });
            }
            else
            {
                truncated = true;
            }
        }

        var emptyDirCount = CountEmptyDirectories(outputRoot, cancellationToken);
        var summaries = categoryCounts
            .Select(kvp => new OrphanArtifactCategorySummaryDto
            {
                Category = kvp.Key,
                Count = kvp.Value.Count,
                TotalBytes = kvp.Value.Bytes
            })
            .ToArray();

        return new OrphanArtifactScanResultDto
        {
            OutputRoot = outputRoot,
            ScannedAt = now,
            TotalFileCount = totalFileCount,
            TotalBytes = totalBytes,
            EmptyDirectoryCount = emptyDirCount,
            Categories = summaries,
            Items = items
                .OrderByDescending(static item => item.SizeBytes)
                .ThenBy(static item => item.RelativePath, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            Truncated = truncated
        };
    }

    public async Task<OrphanArtifactCleanupResultDto> CleanupOrphanArtifactsAsync(
        OrphanArtifactCleanupRequest request,
        CancellationToken cancellationToken = default,
        TimeSpan? mediaGracePeriodOverride = null)
    {
        var settings = await _settingsService.GetAsync(cancellationToken);
        var outputRoot = ResolveOutputRoot(settings.OutputRoot);
        var warnings = new List<string>();

        if (!Directory.Exists(outputRoot))
        {
            return new OrphanArtifactCleanupResultDto();
        }

        var now = DateTimeOffset.UtcNow;
        var mediaCutoff = now - (mediaGracePeriodOverride ?? AutoSweepGracePeriod);
        var referencedPaths = await LoadReferencedDiskPathsAsync(outputRoot, cancellationToken);
        var expectedThumbs = BuildExpectedThumbnailNames(outputRoot);
        var activeSessionKeys = await GetActiveSessionIdKeysAsync(cancellationToken);

        var selectedCategories = new HashSet<string>(
            (request.Categories ?? []).Where(static c => !string.IsNullOrWhiteSpace(c)),
            StringComparer.OrdinalIgnoreCase);
        var selectedRelativePaths = new HashSet<string>(
            (request.RelativePaths ?? []).Where(static p => !string.IsNullOrWhiteSpace(p))
                .Select(static p => p.Replace('\\', '/').TrimStart('/')),
            StringComparer.OrdinalIgnoreCase);

        var targets = new List<string>();
        if (selectedCategories.Count > 0)
        {
            foreach (var filePath in SafeEnumerateFiles(outputRoot))
            {
                cancellationToken.ThrowIfCancellationRequested();
                FileInfo info;
                try
                {
                    info = new FileInfo(filePath);
                    if (!info.Exists || info.LinkTarget is not null)
                    {
                        continue;
                    }
                }
                catch
                {
                    continue;
                }

                var relativePath = Path.GetRelativePath(outputRoot, filePath).Replace('\\', '/');
                var category = ClassifyOrphanFile(filePath, relativePath, info, outputRoot, referencedPaths, expectedThumbs, activeSessionKeys, mediaCutoff);
                if (category is not null && selectedCategories.Contains(category))
                {
                    targets.Add(filePath);
                }
            }
        }

        foreach (var relPath in selectedRelativePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (relPath.Contains("..", StringComparison.Ordinal))
            {
                warnings.Add($"跳过不安全路径: {relPath}");
                continue;
            }

            var fullPath = Path.GetFullPath(Path.Combine(outputRoot, relPath));
            if (!IsInsideRoot(fullPath, outputRoot) || !File.Exists(fullPath))
            {
                continue;
            }

            FileInfo info;
            try
            {
                info = new FileInfo(fullPath);
                if (info.LinkTarget is not null)
                {
                    warnings.Add($"跳过符号链接: {relPath}");
                    continue;
                }
            }
            catch
            {
                continue;
            }

            var normalizedRel = Path.GetRelativePath(outputRoot, fullPath).Replace('\\', '/');
            var category = ClassifyOrphanFile(fullPath, normalizedRel, info, outputRoot, referencedPaths, expectedThumbs, activeSessionKeys, mediaCutoff);
            if (category is null)
            {
                warnings.Add($"文件当前仍被录制记录或活动会话引用，已跳过: {normalizedRel}");
                continue;
            }

            targets.Add(fullPath);
        }

        var deletedFileCount = 0;
        long freedBytes = 0;
        foreach (var targetPath in targets.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var info = new FileInfo(targetPath);
                if (!info.Exists || info.LinkTarget is not null)
                {
                    continue;
                }

                var size = info.Length;
                File.Delete(targetPath);
                deletedFileCount++;
                freedBytes += size;
            }
            catch (Exception ex)
            {
                warnings.Add($"删除失败 ({Path.GetFileName(targetPath)}): {ex.Message}");
            }
        }

        var deletedDirCount = 0;
        if (request.PruneEmptyDirectories || selectedCategories.Contains(OrphanArtifactCategories.EmptyDirectories))
        {
            deletedDirCount = PruneAllEmptyDirectories(outputRoot, DateTimeOffset.MaxValue, cancellationToken);
        }

        return new OrphanArtifactCleanupResultDto
        {
            DeletedFileCount = deletedFileCount,
            FreedBytes = freedBytes,
            DeletedDirectoryCount = deletedDirCount,
            Warnings = warnings
        };
    }

    internal static bool IsInternalTempFile(string filePath, string outputRoot)
    {
        var fileName = Path.GetFileName(filePath);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        if (fileName.EndsWith(".remux.mp4", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".repairing", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".repairing.mp4", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".repairing.ts", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".ffconcat", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".tmp.jpg", StringComparison.OrdinalIgnoreCase) ||
            fileName.Contains(".segments.json.", StringComparison.OrdinalIgnoreCase) && fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
            fileName.Contains(".partial.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static string? ClassifyOrphanFile(
        string fullPath,
        string relativePath,
        FileInfo info,
        string outputRoot,
        HashSet<string> referencedPaths,
        HashSet<string> expectedThumbs,
        HashSet<string> activeSessionKeys,
        DateTimeOffset mediaCutoff)
    {
        if (IsInternalTempFile(fullPath, outputRoot))
        {
            return OrphanArtifactCategories.TempFiles;
        }

        if (IsUnderSegment(relativePath, ".liverecorder-recovery"))
        {
            if (IsActiveSessionRecoveryPath(relativePath, activeSessionKeys))
            {
                return null;
            }

            return OrphanArtifactCategories.RecoveryBackups;
        }

        if (IsUnderSegment(relativePath, ".thumbnails"))
        {
            var fileName = Path.GetFileName(fullPath);
            if (fileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) && !expectedThumbs.Contains(fileName))
            {
                return OrphanArtifactCategories.OrphanThumbnails;
            }

            return null;
        }

        var ext = Path.GetExtension(fullPath);
        if (MediaExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            var normalized = Path.GetFullPath(fullPath);
            if (referencedPaths.Contains(normalized))
            {
                return null;
            }

            // Respect grace period so brand-new recordings/transcodes are never misclassified as orphans.
            if (new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero) > mediaCutoff)
            {
                return null;
            }

            return OrphanArtifactCategories.OrphanMediaFiles;
        }

        return null;
    }

    private async Task<HashSet<string>> LoadReferencedDiskPathsAsync(string outputRoot, CancellationToken cancellationToken)
    {
        var paths = new HashSet<string>(
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal);

        var taskOutputPaths = await _dbContext.RecordTasks
            .AsNoTracking()
            .Select(static t => t.OutputFilePath)
            .ToListAsync(cancellationToken);
        var resultPaths = await _dbContext.RecordResults
            .AsNoTracking()
            .Select(static r => new { r.FilePath, r.DanmakuFilePath })
            .ToListAsync(cancellationToken);

        foreach (var path in taskOutputPaths)
        {
            AddPathAndCompanionArtifacts(paths, path);
        }

        foreach (var item in resultPaths)
        {
            AddPathAndCompanionArtifacts(paths, item.FilePath);
            AddPathAndCompanionArtifacts(paths, item.DanmakuFilePath);
        }

        return paths;
    }

    private static void AddPathAndCompanionArtifacts(HashSet<string> paths, string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return;
        }

        string abs;
        try
        {
            abs = Path.IsPathRooted(rawPath)
                ? Path.GetFullPath(rawPath)
                : Path.GetFullPath(rawPath, AppContext.BaseDirectory);
        }
        catch
        {
            return;
        }

        paths.Add(abs);

        // Protect sibling danmaku xml if video is referenced.
        var xmlSibling = Path.ChangeExtension(abs, ".xml");
        if (!string.IsNullOrWhiteSpace(xmlSibling))
        {
            paths.Add(xmlSibling);
        }

        // Protect intermediate recording .ts and segments listed in .segments.json for live/pending transcode tasks.
        var tsCandidate = Path.ChangeExtension(abs, ".recording.ts");
        if (!string.IsNullOrWhiteSpace(tsCandidate))
        {
            paths.Add(tsCandidate);
        }

        var manifestPath = Path.ChangeExtension(abs, ".segments.json");
        if (!string.IsNullOrWhiteSpace(manifestPath) && File.Exists(manifestPath))
        {
            paths.Add(manifestPath);
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var elem in doc.RootElement.EnumerateArray())
                    {
                        var seg = elem.ValueKind == JsonValueKind.String ? elem.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(seg))
                        {
                            paths.Add(Path.GetFullPath(seg));
                        }
                    }
                }
            }
            catch
            {
                // Best-effort manifest parse.
            }
        }
    }

    private async Task<HashSet<string>> GetActiveSessionIdKeysAsync(CancellationToken cancellationToken)
    {
        var activeIds = await _dbContext.RecordSessions
            .AsNoTracking()
            .Where(static s =>
                s.Status == RecordSessionStatus.Pending ||
                s.Status == RecordSessionStatus.Starting ||
                s.Status == RecordSessionStatus.Running ||
                s.Status == RecordSessionStatus.Stopping)
            .Select(static s => s.Id)
            .ToListAsync(cancellationToken);

        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in activeIds)
        {
            result.Add(id.ToString("N"));
        }

        foreach (var runningId in activeIds.Where(id => _ffmpegService.IsRunning(id)))
        {
            result.Add(runningId.ToString("N"));
        }

        return result;
    }

    private static HashSet<string> BuildExpectedThumbnailNames(string outputRoot)
    {
        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var filePath in SafeEnumerateFiles(outputRoot))
        {
            var rel = Path.GetRelativePath(outputRoot, filePath).Replace('\\', '/');
            if (IsUnderSegment(rel, ".thumbnails") || IsUnderSegment(rel, ".liverecorder-recovery"))
            {
                continue;
            }

            var ext = Path.GetExtension(filePath);
            if (!VideoExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var safe = rel.TrimStart('/').Replace('/', '_');
            expected.Add($"{safe}.jpg");
        }

        return expected;
    }

    private static (int Count, long Bytes) SweepSystemTempScriptLogs(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        var deleted = 0;
        long bytes = 0;
        try
        {
            var tempRoot = Path.GetTempPath();
            if (!Directory.Exists(tempRoot))
            {
                return (0, 0);
            }

            foreach (var path in Directory.EnumerateFiles(tempRoot, "live-recorder-script-log-*.txt", SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (TryDeleteOldFile(path, cutoff, out var size))
                {
                    deleted++;
                    bytes += size;
                }
            }
        }
        catch
        {
            // Ignore temp directory enumeration failures.
        }

        return (deleted, bytes);
    }

    private static (int Count, long Bytes) SweepExpiredRecoveryDirectories(
        string outputRoot,
        HashSet<string> activeSessionKeys,
        DateTimeOffset cutoff,
        CancellationToken cancellationToken)
    {
        var deletedDirs = 0;
        long freedBytes = 0;

        foreach (var recoveryRoot in SafeEnumerateDirectories(outputRoot, ".liverecorder-recovery"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            IEnumerable<string> sessionDirs;
            try
            {
                sessionDirs = Directory.EnumerateDirectories(recoveryRoot).ToArray();
            }
            catch
            {
                continue;
            }

            foreach (var sessionDir in sessionDirs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sessionKey = Path.GetFileName(sessionDir);
                if (activeSessionKeys.Contains(sessionKey))
                {
                    continue;
                }

                IEnumerable<string> mergeDirs;
                try
                {
                    mergeDirs = Directory.EnumerateDirectories(sessionDir).ToArray();
                }
                catch
                {
                    continue;
                }

                foreach (var mergeDir in mergeDirs)
                {
                    var latestWrite = GetLatestWriteTimeUtc(mergeDir);
                    if (latestWrite > cutoff)
                    {
                        continue;
                    }

                    var size = ComputeDirectorySize(mergeDir);
                    try
                    {
                        Directory.Delete(mergeDir, recursive: true);
                        deletedDirs++;
                        freedBytes += size;
                    }
                    catch
                    {
                        // Best-effort delete.
                    }
                }

                TryDeleteDirectoryIfEmpty(sessionDir);
            }

            TryDeleteDirectoryIfEmpty(recoveryRoot);
        }

        return (deletedDirs, freedBytes);
    }

    private static int CountEmptyDirectories(string outputRoot, CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var dir in SafeEnumerateAllDirectoriesBottomUp(outputRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(dir, outputRoot, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                if (!Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    count++;
                }
            }
            catch
            {
                // Ignore inaccessible dirs.
            }
        }

        return count;
    }

    internal static int PruneAllEmptyDirectories(string outputRoot, DateTimeOffset maxLastWriteUtc, CancellationToken cancellationToken)
    {
        var deleted = 0;
        foreach (var dir in SafeEnumerateAllDirectoriesBottomUp(outputRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(dir, outputRoot, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                var info = new DirectoryInfo(dir);
                if (!info.Exists || info.LinkTarget is not null)
                {
                    continue;
                }

                if (new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero) > maxLastWriteUtc)
                {
                    continue;
                }

                if (!Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    Directory.Delete(dir, recursive: false);
                    deleted++;
                }
            }
            catch
            {
                // Ignore concurrent writes or permissions errors.
            }
        }

        return deleted;
    }

    private static bool TryDeleteOldFile(string path, DateTimeOffset cutoff, out long size)
    {
        size = 0;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.LinkTarget is not null)
            {
                return false;
            }

            if (new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero) > cutoff)
            {
                return false;
            }

            size = info.Length;
            File.Delete(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsUnderSegment(string relativePath, string segmentName)
    {
        var parts = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(part => string.Equals(part, segmentName, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsActiveSessionRecoveryPath(string relativePath, HashSet<string> activeSessionKeys)
    {
        var parts = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (string.Equals(parts[i], ".liverecorder-recovery", StringComparison.OrdinalIgnoreCase))
            {
                return activeSessionKeys.Contains(parts[i + 1]);
            }
        }

        return false;
    }

    private static string ResolveOutputRoot(string outputRoot) =>
        Path.GetFullPath(
            string.IsNullOrWhiteSpace(outputRoot) ? "recordings" : outputRoot,
            AppContext.BaseDirectory)
        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool IsInsideRoot(string fullPath, string root)
    {
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return fullPath.StartsWith(root + Path.DirectorySeparatorChar, comparison);
    }

    private static IEnumerable<string> SafeEnumerateFiles(string root)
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
                files = Directory.GetFiles(dir);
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

    private static IEnumerable<string> SafeEnumerateDirectories(string root, string targetName)
    {
        foreach (var dir in SafeEnumerateAllDirectoriesBottomUp(root))
        {
            if (string.Equals(Path.GetFileName(dir), targetName, StringComparison.OrdinalIgnoreCase))
            {
                yield return dir;
            }
        }
    }

    private static List<string> SafeEnumerateAllDirectoriesBottomUp(string root)
    {
        var visited = new List<string>();
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            string[] subdirs;
            try
            {
                subdirs = Directory.GetDirectories(dir);
            }
            catch
            {
                continue;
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

                visited.Add(sd);
                stack.Push(sd);
            }
        }

        // Deepest paths first so bottom-up pruning removes nested empty folders in a single pass.
        visited.Sort(static (a, b) => b.Length.CompareTo(a.Length));
        return visited;
    }

    private static DateTimeOffset GetLatestWriteTimeUtc(string directory)
    {
        DateTimeOffset? latestFile = null;
        foreach (var file in SafeEnumerateFiles(directory))
        {
            try
            {
                var wt = new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero);
                if (!latestFile.HasValue || wt > latestFile.Value)
                {
                    latestFile = wt;
                }
            }
            catch
            {
                // Ignore.
            }
        }

        return latestFile ?? new DateTimeOffset(Directory.GetLastWriteTimeUtc(directory), TimeSpan.Zero);
    }

    private static long ComputeDirectorySize(string directory)
    {
        long total = 0;
        foreach (var file in SafeEnumerateFiles(directory))
        {
            try
            {
                total += new FileInfo(file).Length;
            }
            catch
            {
                // Ignore.
            }
        }

        return total;
    }

    private static void TryDeleteDirectoryIfEmpty(string directory)
    {
        try
        {
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory, recursive: false);
            }
        }
        catch
        {
            // Ignore.
        }
    }
}
