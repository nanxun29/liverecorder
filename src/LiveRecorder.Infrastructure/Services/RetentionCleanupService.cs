using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiveRecorder.Infrastructure.Services;

public sealed class RetentionCleanupService
{
    private readonly LiveRecorderDbContext _dbContext;
    private readonly ISystemSettingsService _systemSettingsService;
    private readonly ISystemLogService _systemLogService;

    public RetentionCleanupService(
        LiveRecorderDbContext dbContext,
        ISystemSettingsService systemSettingsService,
        ISystemLogService systemLogService)
    {
        _dbContext = dbContext;
        _systemSettingsService = systemSettingsService;
        _systemLogService = systemLogService;
    }

    public async Task<RetentionCleanupResultDto> RunAsync(
        bool ignoreEnabledSetting = false,
        CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (!settings.EnableRetentionCleanup && !ignoreEnabledSetting)
        {
            return CreateEmptyResult();
        }

        var warnings = new List<string>();
        var deletedFilePaths = new List<string>();
        var deletedDanmakuPaths = new List<string>();
        var deletedTaskIds = new HashSet<Guid>();
        var deletedSessionIds = new HashSet<Guid>();
        var deletedResultIds = new HashSet<Guid>();
        var deletedLogIds = new HashSet<Guid>();
        var cutoff = DateTimeOffset.UtcNow.AddDays(-Math.Max(1, settings.RetentionDays));

        var staleTasks = await _dbContext.RecordTasks
            .Include(item => item.LiveRoom)
            .Include(item => item.RecordSession)
            .Include(item => item.Result)
            .Where(item => item.CreatedAt < cutoff &&
                           item.Status != RecordTaskStatus.Starting &&
                           item.Status != RecordTaskStatus.Running &&
                           item.Status != RecordTaskStatus.Stopping &&
                           item.Status != RecordTaskStatus.Processing)
            .ToListAsync(cancellationToken);

        foreach (var task in staleTasks)
        {
            if (settings.RetentionDeleteFiles)
            {
                TryDeleteRecordOutput(task, warnings, deletedFilePaths, deletedDanmakuPaths);
            }

            var taskLogs = await _dbContext.SystemLogEntries
                .Where(item => item.RecordTaskId == task.Id)
                .ToListAsync(cancellationToken);
            foreach (var log in taskLogs)
            {
                deletedLogIds.Add(log.Id);
            }

            if (task.Result is not null)
            {
                deletedResultIds.Add(task.Result.Id);
                _dbContext.RecordResults.Remove(task.Result);
            }

            if (taskLogs.Count > 0)
            {
                _dbContext.SystemLogEntries.RemoveRange(taskLogs);
            }

            deletedTaskIds.Add(task.Id);
            _dbContext.RecordTasks.Remove(task);
        }

        if (deletedTaskIds.Count > 0 || deletedResultIds.Count > 0 || deletedLogIds.Count > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var staleSessions = await _dbContext.RecordSessions
            .Include(item => item.RecordTasks)
            .Where(item => item.CreatedAt < cutoff &&
                           item.Status != RecordSessionStatus.Starting &&
                           item.Status != RecordSessionStatus.Running &&
                           item.Status != RecordSessionStatus.Stopping)
            .ToListAsync(cancellationToken);

        foreach (var session in staleSessions.Where(static item => item.RecordTasks.Count == 0))
        {
            var sessionLogs = await _dbContext.SystemLogEntries
                .Where(item => item.RecordSessionId == session.Id)
                .ToListAsync(cancellationToken);
            foreach (var log in sessionLogs)
            {
                deletedLogIds.Add(log.Id);
            }

            if (sessionLogs.Count > 0)
            {
                _dbContext.SystemLogEntries.RemoveRange(sessionLogs);
            }

            deletedSessionIds.Add(session.Id);
            _dbContext.RecordSessions.Remove(session);
        }

        var staleGlobalLogs = await _dbContext.SystemLogEntries
            .Where(item => item.CreatedAt < cutoff)
            .ToListAsync(cancellationToken);
        foreach (var log in staleGlobalLogs)
        {
            deletedLogIds.Add(log.Id);
        }

        if (staleGlobalLogs.Count > 0)
        {
            _dbContext.SystemLogEntries.RemoveRange(staleGlobalLogs);
        }

        if (deletedSessionIds.Count > 0 || staleGlobalLogs.Count > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var result = new RetentionCleanupResultDto
        {
            DeletedSessionCount = deletedSessionIds.Count,
            DeletedTaskCount = deletedTaskIds.Count,
            DeletedResultCount = deletedResultIds.Count,
            DeletedLogCount = deletedLogIds.Count,
            DeletedFileCount = deletedFilePaths.Count,
            DeletedDanmakuFileCount = deletedDanmakuPaths.Count,
            Warnings = warnings
        };

        if (deletedSessionIds.Count > 0 ||
            deletedTaskIds.Count > 0 ||
            deletedResultIds.Count > 0 ||
            deletedLogIds.Count > 0 ||
            deletedFilePaths.Count > 0 ||
            deletedDanmakuPaths.Count > 0 ||
            warnings.Count > 0)
        {
            await _systemLogService.WriteAsync(
                SystemLogLevel.Info,
                "Retention",
                "Retention cleanup completed.",
                $"sessions={result.DeletedSessionCount}; tasks={result.DeletedTaskCount}; results={result.DeletedResultCount}; logs={result.DeletedLogCount}; video-files={result.DeletedFileCount}; danmaku-files={result.DeletedDanmakuFileCount}; warnings={warnings.Count}",
                cancellationToken: cancellationToken);
        }

        return result;
    }

    private static RetentionCleanupResultDto CreateEmptyResult() => new()
    {
        DeletedSessionCount = 0,
        DeletedTaskCount = 0,
        DeletedResultCount = 0,
        DeletedLogCount = 0,
        DeletedFileCount = 0,
        DeletedDanmakuFileCount = 0,
        Warnings = []
    };

    private static void TryDeleteRecordOutput(
        RecordTask recordTask,
        List<string> warnings,
        List<string> deletedFilePaths,
        List<string> deletedDanmakuPaths)
    {
        var outputPath = recordTask.Result?.FilePath ?? recordTask.OutputFilePath;
        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            TryDeletePath(outputPath, warnings, deletedFilePaths, $"output for task {recordTask.Id}");
            TryDeleteIntermediateRecordingArtifacts(outputPath, recordTask.OutputFormat, warnings, deletedFilePaths, recordTask.Id);
        }

        var danmakuPath = recordTask.Result?.DanmakuFilePath;
        if (!string.IsNullOrWhiteSpace(danmakuPath))
        {
            TryDeletePath(danmakuPath, warnings, deletedDanmakuPaths, $"danmaku for task {recordTask.Id}");
        }
    }

    private static void TryDeleteIntermediateRecordingArtifacts(
        string finalOutputPath,
        RecordOutputFormat outputFormat,
        List<string> warnings,
        List<string> deletedFilePaths,
        Guid recordTaskId)
    {
        if (outputFormat != RecordOutputFormat.Mp4)
        {
            return;
        }

        var absoluteFinalPath = Path.IsPathRooted(finalOutputPath)
            ? finalOutputPath
            : Path.GetFullPath(finalOutputPath, AppContext.BaseDirectory);

        var intermediateCandidates = new[]
        {
            Path.ChangeExtension(absoluteFinalPath, ".ts"),
            Path.Combine(
                Path.GetDirectoryName(absoluteFinalPath) ?? string.Empty,
                $"{Path.GetFileNameWithoutExtension(absoluteFinalPath)}.recording.ts")
        };

        foreach (var candidate in intermediateCandidates
                     .Where(static path => !string.IsNullOrWhiteSpace(path))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(candidate, absoluteFinalPath, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate))
            {
                continue;
            }

            TryDeletePath(candidate, warnings, deletedFilePaths, $"intermediate output for task {recordTaskId}");
        }
    }

    private static void TryDeletePath(
        string path,
        List<string> warnings,
        List<string> deletedPaths,
        string label)
    {
        var absolutePath = Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(path, AppContext.BaseDirectory);

        try
        {
            if (IsUnsafeDeletionTarget(absolutePath))
            {
                warnings.Add($"Skipped deleting suspicious path: {absolutePath}");
                return;
            }

            if (File.Exists(absolutePath))
            {
                File.Delete(absolutePath);
                deletedPaths.Add(absolutePath);
                return;
            }

            if (Directory.Exists(absolutePath))
            {
                Directory.Delete(absolutePath, true);
                deletedPaths.Add(absolutePath);
                return;
            }

            warnings.Add($"Path not found for {label}: {absolutePath}");
        }
        catch (Exception ex)
        {
            warnings.Add($"Failed to delete {label}: {ex.Message}");
        }
    }

    private static bool IsUnsafeDeletionTarget(string absolutePath)
    {
        var normalized = absolutePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var root = Path.GetPathRoot(normalized)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.IsNullOrWhiteSpace(normalized) ||
               normalized.Length < 4 ||
               string.Equals(normalized, root, StringComparison.OrdinalIgnoreCase);
    }
}
