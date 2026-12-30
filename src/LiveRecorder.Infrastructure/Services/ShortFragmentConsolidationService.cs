using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class ShortFragmentConsolidationService
{
    internal const double MinimumStandaloneDurationSeconds = 5;
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(20);
    private readonly LiveRecorderDbContext _dbContext;
    private readonly ISystemSettingsService _settingsService;
    private readonly IVideoMetadataService _metadataService;
    private readonly ILogger<ShortFragmentConsolidationService> _logger;

    public ShortFragmentConsolidationService(
        LiveRecorderDbContext dbContext,
        ISystemSettingsService settingsService,
        IVideoMetadataService metadataService,
        ILogger<ShortFragmentConsolidationService> logger)
    {
        _dbContext = dbContext;
        _settingsService = settingsService;
        _metadataService = metadataService;
        _logger = logger;
    }

    public async Task<FragmentDispatchDecision> PrepareDispatchAsync(Guid recordTaskId, CancellationToken cancellationToken)
    {
        var task = await _dbContext.RecordTasks
            .Include(item => item.RecordSession)
            .Include(item => item.Result)
            .FirstOrDefaultAsync(item => item.Id == recordTaskId, cancellationToken);
        if (task?.RecordSession is null || task.Result is null)
        {
            return FragmentDispatchDecision.Wait("录制结果仍在写入。", TimeSpan.FromSeconds(2));
        }

        if (task.IsHiddenArtifactSource)
        {
            return FragmentDispatchDecision.Skip("该分片已并入相邻分片。", task.MergedIntoRecordTaskId);
        }

        var tasks = await _dbContext.RecordTasks
            .Include(item => item.Result)
            .Include(item => item.UploadJob)
            .Where(item => item.RecordSessionId == task.RecordSessionId && !item.IsHiddenArtifactSource)
            .OrderBy(item => item.SegmentIndex)
            .ThenBy(item => item.CreatedAt)
            .ToListAsync(cancellationToken);
        var index = tasks.FindIndex(item => item.Id == recordTaskId);
        if (index < 0)
        {
            return FragmentDispatchDecision.Skip("该分片已被恢复流程收纳。", task.MergedIntoRecordTaskId);
        }

        var next = index + 1 < tasks.Count ? tasks[index + 1] : null;
        if (next is not null && IsActive(next.Status))
        {
            var runtime = next.StartedAt.HasValue ? DateTimeOffset.UtcNow - next.StartedAt.Value : TimeSpan.Zero;
            if (runtime < TimeSpan.FromSeconds(MinimumStandaloneDurationSeconds) || IsShort(task))
            {
                return FragmentDispatchDecision.Wait("等待下一分片完成短片判定。", TimeSpan.FromSeconds(2));
            }
        }
        else if (next is null && IsActive(task.RecordSession.Status))
        {
            return FragmentDispatchDecision.Wait("等待下一分片，避免短片被提前上传。", TimeSpan.FromSeconds(2));
        }

        var group = ResolveMergeGroup(tasks, index);
        if (group.Count == 1 && !IsShort(task))
        {
            return FragmentDispatchDecision.Ready;
        }

        var totalDuration = group.Sum(item => item.Result?.DurationSeconds ?? 0);
        var target = group.FirstOrDefault(item => !IsShort(item));
        if (target is null)
        {
            if (IsActive(task.RecordSession.Status))
            {
                return FragmentDispatchDecision.Wait("短分片正在等待相邻有效分片。", TimeSpan.FromSeconds(2));
            }

            if (totalDuration < MinimumStandaloneDurationSeconds)
            {
                await MoveRecoveryOnlyAsync(group, cancellationToken);
                return FragmentDispatchDecision.Skip("本次会话仅产生不足 5 秒的可读媒体，已转存到恢复目录。", null);
            }

            target = group[^1];
        }

        var merged = await MergeAsync(task.RecordSession, target, group, cancellationToken);
        return merged
            ? target.Id == task.Id
                ? FragmentDispatchDecision.Ready
                : FragmentDispatchDecision.Skip("该分片已并入相邻分片。", target.Id)
            : FragmentDispatchDecision.Wait("短分片合并失败，原文件已保留，将自动重试。", TimeSpan.FromMinutes(1));
    }

    private static List<RecordTask> ResolveMergeGroup(IReadOnlyList<RecordTask> tasks, int index)
    {
        var durations = tasks
            .Select(item => IsReadableTerminal(item) && IsMergeEligible(item.Result!.UploadStatus, item.UploadJob is not null)
                ? item.Result.DurationSeconds
                : null)
            .ToArray();
        var (start, end) = ResolveMergeWindow(durations, index);
        return tasks
            .Skip(start)
            .Take(end - start + 1)
            .Where(item => IsReadableTerminal(item) && IsMergeEligible(item.Result!.UploadStatus, item.UploadJob is not null))
            .ToList();
    }

    internal static bool IsMergeEligible(RecordArtifactUploadStatus uploadStatus, bool hasUploadJob) =>
        uploadStatus == RecordArtifactUploadStatus.NotUploaded && !hasUploadJob;

    internal static (int Start, int End) ResolveMergeWindow(IReadOnlyList<double?> durations, int index)
    {
        if (durations.Count == 0 || index < 0 || index >= durations.Count) return (-1, -1);
        var start = index;
        var end = index;
        while (start > 0 && durations[start - 1] is > 0 and < MinimumStandaloneDurationSeconds) start--;
        while (end + 1 < durations.Count && durations[end + 1] is > 0 and < MinimumStandaloneDurationSeconds) end++;
        if (durations[index] is > 0 and < MinimumStandaloneDurationSeconds)
        {
            if (start > 0 && durations[start - 1] is >= MinimumStandaloneDurationSeconds) start--;
            else if (end + 1 < durations.Count && durations[end + 1] is >= MinimumStandaloneDurationSeconds) end++;
        }
        return (start, end);
    }

    private async Task<bool> MergeAsync(
        RecordSession session,
        RecordTask target,
        IReadOnlyList<RecordTask> group,
        CancellationToken cancellationToken)
    {
        var sources = group.Select(item => item.Result!.FilePath).Where(File.Exists).ToArray();
        if (sources.Length != group.Count || sources.Length < 2) return false;

        var mergeId = $"{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
        var directory = Path.GetDirectoryName(Path.GetFullPath(target.Result!.FilePath))!;
        var extension = Path.GetExtension(target.Result.FilePath);
        if (string.IsNullOrWhiteSpace(extension))
        {
            extension = session.OutputFormat == RecordOutputFormat.Ts ? ".ts" : ".mp4";
        }

        var isTsOutput = string.Equals(extension, ".ts", StringComparison.OrdinalIgnoreCase) ||
                         session.OutputFormat == RecordOutputFormat.Ts;
        var mergedPath = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(target.Result.FilePath)}-merged-{mergeId[..14]}{extension}");
        var stagingPath = mergedPath + ".partial" + extension;
        var mergedDanmakuPathTarget = Path.ChangeExtension(mergedPath, ".xml");
        var stagingDanmakuPath = mergedDanmakuPathTarget + ".partial.xml";
        var recoveryDirectory = Path.Combine(directory, ".liverecorder-recovery", session.Id.ToString("N"), mergeId);
        var movedMergedVideo = false;
        var movedMergedDanmaku = false;
        var dbCommitted = false;

        try
        {
            Directory.CreateDirectory(recoveryDirectory);

            var manifest = new MergeRecoveryManifest(
                mergeId,
                session.Id,
                target.Id,
                "staging",
                mergedPath,
                recoveryDirectory,
                group.Select(item => new MergeRecoverySource(item.Id, item.Result!.FilePath, item.Result.DanmakuFilePath, item.Result.DurationSeconds ?? 0)).ToArray(),
                DateTimeOffset.UtcNow);
            await WriteManifestAsync(recoveryDirectory, manifest, cancellationToken);

            var settings = await _settingsService.GetAsync(cancellationToken);
            var concatFile = Path.Combine(recoveryDirectory, "concat.txt");
            await File.WriteAllLinesAsync(concatFile, sources.Select(path => $"file '{EscapeConcatPath(Path.GetFullPath(path))}'"), cancellationToken);

            string[] copyArgs = isTsOutput
                ? ["-hide_banner", "-loglevel", "warning", "-f", "concat", "-safe", "0", "-i", concatFile, "-map", "0", "-c", "copy", "-f", "mpegts", "-y", stagingPath]
                : ["-hide_banner", "-loglevel", "warning", "-f", "concat", "-safe", "0", "-i", concatFile, "-map", "0", "-c", "copy", "-movflags", "+faststart", "-f", "mp4", "-y", stagingPath];
            var copied = await RunFfmpegAsync(settings.FfmpegPath, copyArgs, cancellationToken);
            if (!copied)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string[] transcodeArgs = isTsOutput
                    ? ["-hide_banner", "-loglevel", "warning", "-f", "concat", "-safe", "0", "-i", concatFile, "-map", "0:v:0", "-map", "0:a?", "-c:v", "libx264", "-preset", "fast", "-crf", "20", "-c:a", "aac", "-b:a", "192k", "-f", "mpegts", "-y", stagingPath]
                    : ["-hide_banner", "-loglevel", "warning", "-f", "concat", "-safe", "0", "-i", concatFile, "-map", "0:v:0", "-map", "0:a?", "-c:v", "libx264", "-preset", "fast", "-crf", "20", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", "-f", "mp4", "-y", stagingPath];
                copied = await RunFfmpegAsync(settings.FfmpegPath, transcodeArgs, cancellationToken);
            }

            var metadata = copied ? await _metadataService.ExtractMetadataAsync(stagingPath, cancellationToken) : null;
            if (metadata?.DurationSeconds is null or <= 0 || string.IsNullOrWhiteSpace(metadata.VideoCodec))
            {
                TryDeleteFileQuietly(stagingPath);
                TryDeleteDirectoryQuietly(recoveryDirectory);
                TryPruneEmptyParentDirectory(Path.GetDirectoryName(recoveryDirectory));
                return false;
            }

            var hasMergedDanmaku = await MergeDanmakuToStagingAsync(group, target, stagingDanmakuPath, cancellationToken);

            foreach (var source in group)
            {
                CopyToRecovery(source.Result!.FilePath, recoveryDirectory);
                CopyToRecovery(source.Result.DanmakuFilePath, recoveryDirectory);
            }

            File.Move(stagingPath, mergedPath, overwrite: false);
            movedMergedVideo = true;

            string? mergedDanmakuPath = null;
            if (hasMergedDanmaku && File.Exists(stagingDanmakuPath))
            {
                File.Move(stagingDanmakuPath, mergedDanmakuPathTarget, overwrite: true);
                movedMergedDanmaku = true;
                mergedDanmakuPath = mergedDanmakuPathTarget;
            }

            var now = DateTimeOffset.UtcNow;
            target.Result.Update(
                mergedPath,
                new FileInfo(mergedPath).Length,
                metadata.DurationSeconds,
                mergedDanmakuPath,
                group.Sum(item => item.Result!.DanmakuMessageCount),
                RecordTaskStatus.Completed,
                null);
            target.MarkCompleted(now, metadata.DurationSeconds);

            foreach (var source in group.Where(item => item.Id != target.Id))
            {
                source.MarkMergedSource(target.Id, now);
                var dispatch = await _dbContext.RecordCompletionDispatches.FirstOrDefaultAsync(item => item.RecordTaskId == source.Id, cancellationToken);
                dispatch?.MarkSkipped($"Merged into {target.Id}", now);
            }

            if (!await _dbContext.RecordCompletionDispatches.AnyAsync(item => item.RecordTaskId == target.Id, cancellationToken))
            {
                await _dbContext.RecordCompletionDispatches.AddAsync(new RecordCompletionDispatch(target.Id, now), cancellationToken);
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
            dbCommitted = true;

            foreach (var source in manifest.Sources)
            {
                try { DeleteOriginal(source.VideoPath, mergedPath); } catch (Exception ex) { _logger.LogWarning(ex, "Failed to delete merged original video {Path}", source.VideoPath); }
                try { DeleteOriginal(source.DanmakuPath, mergedDanmakuPath); } catch (Exception ex) { _logger.LogWarning(ex, "Failed to delete merged original danmaku {Path}", source.DanmakuPath); }
            }

            await WriteManifestAsync(recoveryDirectory, manifest with { Phase = "completed" }, cancellationToken);
            return true;
        }
        catch
        {
            if (!dbCommitted)
            {
                TryDeleteFileQuietly(stagingPath);
                TryDeleteFileQuietly(stagingDanmakuPath);
                if (movedMergedVideo)
                {
                    TryDeleteFileQuietly(mergedPath);
                }

                if (movedMergedDanmaku)
                {
                    TryDeleteFileQuietly(mergedDanmakuPathTarget);
                }

                TryDeleteDirectoryQuietly(recoveryDirectory);
                TryPruneEmptyParentDirectory(Path.GetDirectoryName(recoveryDirectory));
            }

            throw;
        }
    }

    private static void TryDeleteFileQuietly(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDirectoryQuietly(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
    }

    private static void TryPruneEmptyParentDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path, recursive: false);
                var grandParent = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(grandParent) &&
                    string.Equals(Path.GetFileName(grandParent), ".liverecorder-recovery", StringComparison.OrdinalIgnoreCase) &&
                    Directory.Exists(grandParent) &&
                    !Directory.EnumerateFileSystemEntries(grandParent).Any())
                {
                    Directory.Delete(grandParent, recursive: false);
                }
            }
        }
        catch { }
    }

    private async Task MoveRecoveryOnlyAsync(IReadOnlyList<RecordTask> group, CancellationToken cancellationToken)
    {
        if (group.Count == 0) return;
        var sessionId = group[0].RecordSessionId;
        var mergeId = $"recovery-only-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
        var directory = Path.GetDirectoryName(Path.GetFullPath(group[0].Result!.FilePath))!;
        var recoveryDirectory = Path.Combine(directory, ".liverecorder-recovery", sessionId.ToString("N"), mergeId);
        Directory.CreateDirectory(recoveryDirectory);
        var manifest = new MergeRecoveryManifest(
            mergeId,
            sessionId,
            group[0].Id,
            "staging",
            string.Empty,
            recoveryDirectory,
            group.Select(item => new MergeRecoverySource(item.Id, item.Result!.FilePath, item.Result.DanmakuFilePath, item.Result.DurationSeconds ?? 0)).ToArray(),
            DateTimeOffset.UtcNow);
        await WriteManifestAsync(recoveryDirectory, manifest, cancellationToken);
        foreach (var item in group)
        {
            CopyToRecovery(item.Result!.FilePath, recoveryDirectory);
            CopyToRecovery(item.Result.DanmakuFilePath, recoveryDirectory);
            item.MarkRecoveryOnly(DateTimeOffset.UtcNow);
            var dispatch = await _dbContext.RecordCompletionDispatches.FirstOrDefaultAsync(d => d.RecordTaskId == item.Id, cancellationToken);
            dispatch?.MarkSkipped("Recovery-only short fragment", DateTimeOffset.UtcNow);
        }
        await _dbContext.SaveChangesAsync(cancellationToken);
        foreach (var item in group)
        {
            DeleteOriginal(item.Result!.FilePath, null);
            DeleteOriginal(item.Result.DanmakuFilePath, null);
        }
        await WriteManifestAsync(recoveryDirectory, manifest with { Phase = "completed" }, cancellationToken);
    }

    private async Task<bool> MergeDanmakuToStagingAsync(
        IReadOnlyList<RecordTask> group,
        RecordTask target,
        string stagingDanmakuPath,
        CancellationToken cancellationToken)
    {
        var available = group.Where(item => !string.IsNullOrWhiteSpace(item.Result?.DanmakuFilePath) && File.Exists(item.Result.DanmakuFilePath)).ToList();
        if (available.Count == 0) return false;

        var root = new XElement("i",
            new XAttribute("recordSessionId", target.RecordSessionId),
            new XAttribute("recordTaskId", target.Id),
            new XAttribute("merged", true));
        var cumulative = 0d;
        var mergedAny = false;
        foreach (var item in group)
        {
            if (!string.IsNullOrWhiteSpace(item.Result?.DanmakuFilePath) && File.Exists(item.Result.DanmakuFilePath))
            {
                var source = await TryLoadDanmakuDocumentResilientAsync(item.Result.DanmakuFilePath, cancellationToken);
                if (source?.Root is not null)
                {
                    mergedAny = true;
                    foreach (var element in source.Root.Elements())
                    {
                        root.Add(AdjustDanmakuElementOffsets(element, cumulative));
                    }
                }
            }
            cumulative += item.Result?.DurationSeconds ?? 0;
        }

        if (!mergedAny) return false;

        await using var stream = File.Create(stagingDanmakuPath);
        await new XDocument(new XDeclaration("1.0", "UTF-8", null), root).SaveAsync(stream, SaveOptions.None, cancellationToken);
        return true;
    }

    internal async Task<XDocument?> TryLoadDanmakuDocumentResilientAsync(string xmlPath, CancellationToken cancellationToken)
    {
        try
        {
            await using var sourceStream = File.OpenRead(xmlPath);
            return await XDocument.LoadAsync(sourceStream, LoadOptions.None, cancellationToken);
        }
        catch (System.Xml.XmlException ex)
        {
            _logger.LogWarning(ex, "Attempting resilient recovery of malformed danmaku XML {Path}", xmlPath);
            try
            {
                var raw = await File.ReadAllTextAsync(xmlPath, System.Text.Encoding.UTF8, cancellationToken);
                var repaired = RepairTruncatedDanmakuXmlText(raw);
                if (repaired is null)
                {
                    return null;
                }

                return XDocument.Parse(repaired, LoadOptions.None);
            }
            catch (Exception repairEx)
            {
                _logger.LogWarning(repairEx, "Skipping unrecoverable danmaku XML {Path} during merge", xmlPath);
                return null;
            }
        }
    }

    internal static string? RepairTruncatedDanmakuXmlText(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var cleaned = new System.Text.StringBuilder(raw.Length + 16);
        foreach (var ch in raw)
        {
            if (System.Xml.XmlConvert.IsXmlChar(ch))
            {
                cleaned.Append(ch);
            }
        }

        var text = cleaned.ToString().TrimEnd();
        if (!text.Contains("<i", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (text.EndsWith("</i>", StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        var lastClose = text.LastIndexOf('>');
        if (lastClose < 0)
        {
            return null;
        }

        text = text[..(lastClose + 1)];
        if (!text.EndsWith("</i>", StringComparison.OrdinalIgnoreCase))
        {
            text += "\n</i>";
        }

        return text;
    }

    internal static XElement AdjustDanmakuElementOffsets(XElement element, double cumulativeSeconds)
    {
        var clone = new XElement(element);
        if (clone.Name.LocalName == "d" && clone.Attribute("p") is { } p)
        {
            var parts = p.Value.Split(',');
            if (parts.Length > 0 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var offset))
            {
                parts[0] = (offset + cumulativeSeconds).ToString("F1", CultureInfo.InvariantCulture);
                p.Value = string.Join(',', parts);
            }
        }
        else if (clone.Attribute("offset") is { } offsetAttribute &&
                 double.TryParse(offsetAttribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var offset))
        {
            offsetAttribute.Value = (offset + cumulativeSeconds).ToString("F1", CultureInfo.InvariantCulture);
        }
        return clone;
    }

    private async Task<bool> RunFfmpegAsync(string path, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = new ProcessStartInfo(path) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true } };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        try
        {
            process.Start();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ProcessTimeout);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            await Task.WhenAll(stderr, stdout);
            if (process.ExitCode == 0) return true;
            _logger.LogWarning("Short fragment merge ffmpeg failed: {Error}", await stderr);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                    process.WaitForExit(3000);
                }
            }
            catch { }
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Short fragment merge process failed");
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                    process.WaitForExit(3000);
                }
            }
            catch { }
        }
        return false;
    }

    private static bool IsShort(RecordTask task) =>
        IsReadableTerminal(task) && task.Result!.DurationSeconds!.Value < MinimumStandaloneDurationSeconds;
    private static bool IsReadableTerminal(RecordTask task) =>
        task.Status is RecordTaskStatus.Completed or RecordTaskStatus.Stopped &&
        task.Result?.DurationSeconds is > 0 && File.Exists(task.Result.FilePath);
    private static bool IsActive(RecordTaskStatus status) => status is RecordTaskStatus.Pending or RecordTaskStatus.Starting or RecordTaskStatus.Running or RecordTaskStatus.Stopping or RecordTaskStatus.Processing;
    private static bool IsActive(RecordSessionStatus status) => status is RecordSessionStatus.Pending or RecordSessionStatus.Starting or RecordSessionStatus.Running or RecordSessionStatus.Stopping;
    private static string EscapeConcatPath(string path) => path.Replace("'", "'\\''", StringComparison.Ordinal);
    private static void CopyToRecovery(string? source, string directory)
    {
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source)) return;
        var destination = Path.Combine(directory, Path.GetFileName(source));
        if (!File.Exists(destination)) File.Copy(source, destination);
    }
    private static void DeleteOriginal(string? source, string? preserved)
    {
        if (string.IsNullOrWhiteSpace(source) || string.Equals(Path.GetFullPath(source), preserved is null ? null : Path.GetFullPath(preserved), StringComparison.OrdinalIgnoreCase)) return;
        if (File.Exists(source)) File.Delete(source);
    }
    private static async Task WriteManifestAsync(string directory, MergeRecoveryManifest manifest, CancellationToken cancellationToken)
    {
        var path = Path.Combine(directory, "manifest.json");
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), cancellationToken);
        File.Move(temp, path, true);
    }
}

public sealed record FragmentDispatchDecision(bool CanDispatch, bool SkipDispatch, string? Reason, TimeSpan RetryDelay, Guid? MergedIntoRecordTaskId)
{
    public static readonly FragmentDispatchDecision Ready = new(true, false, null, TimeSpan.Zero, null);
    public static FragmentDispatchDecision Wait(string reason, TimeSpan delay) => new(false, false, reason, delay, null);
    public static FragmentDispatchDecision Skip(string reason, Guid? target) => new(false, true, reason, TimeSpan.Zero, target);
}

internal sealed record MergeRecoveryManifest(string MergeId, Guid RecordSessionId, Guid TargetRecordTaskId, string Phase, string MergedPath, string RecoveryDirectory, IReadOnlyList<MergeRecoverySource> Sources, DateTimeOffset CreatedAt);
internal sealed record MergeRecoverySource(Guid RecordTaskId, string VideoPath, string? DanmakuPath, double DurationSeconds);
