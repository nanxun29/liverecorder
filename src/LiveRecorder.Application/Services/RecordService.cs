using System.Text.RegularExpressions;
using LiveRecorder.Application.Common;
using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Notifications;
using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Abstractions.Scripting;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Abstractions.Storage;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Services;

public sealed class RecordService
{
    private static readonly TimeSpan StartRecordingDebounceWindow = TimeSpan.FromSeconds(10);

    private readonly ILiveRoomRepository _liveRoomRepository;
    private readonly IRecordSessionRepository _recordSessionRepository;
    private readonly IRecordTaskRepository _recordTaskRepository;
    private readonly IRecordResultRepository _recordResultRepository;
    private readonly ISystemLogRepository _systemLogRepository;
    private readonly ILivePlatformAdapterFactory _livePlatformAdapterFactory;
    private readonly IRecordMediaService _recordMediaService;
    private readonly IFfmpegService _ffmpegService;
    private readonly ISystemSettingsService _systemSettingsService;
    private readonly ISystemLogService _systemLogService;
    private readonly IEmailNotificationService _emailNotificationService;
    private readonly IWebhookNotificationService _webhookNotificationService;
    private readonly IEventScriptService _eventScriptService;
    private readonly LiveRoomStatusService _liveRoomStatusService;
    private readonly LiveRoomRecordingSettingsResolver _liveRoomRecordingSettingsResolver;
    private readonly IStorageGuardService _storageGuardService;
    private readonly IRecordingStartLock _recordingStartLock;
    private readonly IUnitOfWork _unitOfWork;

    public RecordService(
        ILiveRoomRepository liveRoomRepository,
        IRecordSessionRepository recordSessionRepository,
        IRecordTaskRepository recordTaskRepository,
        IRecordResultRepository recordResultRepository,
        ISystemLogRepository systemLogRepository,
        ILivePlatformAdapterFactory livePlatformAdapterFactory,
        IRecordMediaService recordMediaService,
        IFfmpegService ffmpegService,
        ISystemSettingsService systemSettingsService,
        ISystemLogService systemLogService,
        IEmailNotificationService emailNotificationService,
        IWebhookNotificationService webhookNotificationService,
        IEventScriptService eventScriptService,
        LiveRoomStatusService liveRoomStatusService,
        LiveRoomRecordingSettingsResolver liveRoomRecordingSettingsResolver,
        IStorageGuardService storageGuardService,
        IRecordingStartLock recordingStartLock,
        IUnitOfWork unitOfWork)
    {
        _liveRoomRepository = liveRoomRepository;
        _recordSessionRepository = recordSessionRepository;
        _recordTaskRepository = recordTaskRepository;
        _recordResultRepository = recordResultRepository;
        _systemLogRepository = systemLogRepository;
        _livePlatformAdapterFactory = livePlatformAdapterFactory;
        _recordMediaService = recordMediaService;
        _ffmpegService = ffmpegService;
        _systemSettingsService = systemSettingsService;
        _systemLogService = systemLogService;
        _emailNotificationService = emailNotificationService;
        _webhookNotificationService = webhookNotificationService;
        _eventScriptService = eventScriptService;
        _liveRoomStatusService = liveRoomStatusService;
        _liveRoomRecordingSettingsResolver = liveRoomRecordingSettingsResolver;
        _storageGuardService = storageGuardService;
        _recordingStartLock = recordingStartLock;
        _unitOfWork = unitOfWork;
    }

    public async Task<IReadOnlyList<RecordTaskDto>> ListAsync(Guid? liveRoomId = null, CancellationToken cancellationToken = default)
    {
        var tasks = await _recordTaskRepository.ListAsync(liveRoomId, cancellationToken);
        var runtimeStates = _ffmpegService.GetTaskRuntimeStates(tasks.Select(static item => item.Id).ToArray());
        return tasks
            .OrderByDescending(static item => item.CreatedAt)
            .Select(item => RecordModelMapper.MapTask(
                item,
                runtimeStates.TryGetValue(item.Id, out var runtimeState) ? runtimeState : null))
            .ToList();
    }

    public async Task<RecordTaskDetailDto?> GetDetailAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var recordTask = await _recordTaskRepository.GetByIdAsync(id, cancellationToken);
        if (recordTask is null)
        {
            return null;
        }

        var recordResult = await _recordResultRepository.GetByTaskIdAsync(id, cancellationToken);
        var logs = await _systemLogService.ListAsync(
            recordSessionId: recordTask.RecordSessionId,
            recordTaskId: id,
            take: 300,
            cancellationToken: cancellationToken);
        var runtimeStates = _ffmpegService.GetTaskRuntimeStates([id]);

        return new RecordTaskDetailDto
        {
            Task = RecordModelMapper.MapTask(
                recordTask,
                runtimeStates.TryGetValue(id, out var runtimeState) ? runtimeState : null),
            Result = recordResult is null ? null : RecordModelMapper.MapResult(recordResult),
            Logs = logs
        };
    }

    public Task<RecordTaskDto> StartAsync(StartRecordTaskRequest request, CancellationToken cancellationToken = default) =>
        StartAsync(request, trackAutoStartDecision: false, cancellationToken);

    public async Task<RecordTaskDto> StartAsync(
        StartRecordTaskRequest request,
        bool trackAutoStartDecision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var liveRoom = await _liveRoomRepository.GetByIdAsync(request.LiveRoomId, cancellationToken)
            ?? throw new KeyNotFoundException("Live room was not found.");

        if (!liveRoom.IsEnabled && trackAutoStartDecision)
        {
            await UpdateAutoStartDecisionAsync(
                liveRoom,
                AutoStartDecisionCodes.SkippedDisabled,
                "Auto-start skipped because the live room is disabled.",
                detail: null,
                cancellationToken);

            throw new InvalidOperationException("The live room is disabled. Enable it before starting a recording.");
        }

        var debounceTriggeredAt = DateTimeOffset.UtcNow;
        if (liveRoom.LastStartRecordingTriggeredAt.HasValue &&
            debounceTriggeredAt - liveRoom.LastStartRecordingTriggeredAt.Value < StartRecordingDebounceWindow)
        {
            if (trackAutoStartDecision)
            {
                await UpdateAutoStartDecisionAsync(
                    liveRoom,
                    AutoStartDecisionCodes.SkippedDebounce,
                    "Auto-start skipped because start recording debounce is active.",
                    $"lastTriggeredAt={liveRoom.LastStartRecordingTriggeredAt:O}",
                    cancellationToken);
            }

            await _systemLogService.WriteAsync(
                SystemLogLevel.Info,
                "RecordSession",
                "Recording start skipped because the debounce window is still active.",
                $"windowSeconds={(int)StartRecordingDebounceWindow.TotalSeconds}",
                liveRoomId: liveRoom.Id,
                cancellationToken: cancellationToken);

            throw new InvalidOperationException("Recording start was triggered too recently. Please wait a few seconds and try again.");
        }

        liveRoom.MarkStartRecordingTriggered(debounceTriggeredAt);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await ReconcileActiveSessionsAsync(liveRoom.Id, cancellationToken);
        var activeSession = await _recordSessionRepository.GetActiveByLiveRoomIdAsync(liveRoom.Id, cancellationToken);
        if (activeSession is not null)
        {
            await _systemLogService.WriteAsync(
                SystemLogLevel.Warning,
                "RecordSession",
                "Recording start skipped because an active session still exists after reconciliation.",
                liveRoomId: liveRoom.Id,
                recordSessionId: activeSession.Id,
                cancellationToken: cancellationToken);

            if (trackAutoStartDecision)
            {
                await UpdateAutoStartDecisionAsync(
                    liveRoom,
                    AutoStartDecisionCodes.SkippedActiveSession,
                    "Auto-start skipped because an active recording session already exists.",
                    $"activeSessionId={activeSession.Id}",
                    cancellationToken);
            }

            throw new InvalidOperationException("An active recording session already exists for the live room.");
        }

        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        var storageCheck = _storageGuardService.CheckCanStartOrResume(settings);
        if (!storageCheck.CanStartNewRecording)
        {
            var storageMessage = storageCheck.Tier switch
            {
                Application.Abstractions.Storage.StorageTier.Yellow =>
                    "Storage is in warning state. New recordings are paused but existing recordings continue. Transcoding and uploading will free up space.",
                Application.Abstractions.Storage.StorageTier.Red =>
                    "Storage is critically low. All recordings are paused until enough disk space is freed.",
                _ => storageCheck.Message
            };

            await _systemLogService.WriteAsync(
                SystemLogLevel.Warning,
                "Storage",
                "Recording start paused because storage is below threshold.",
                storageCheck.Message,
                liveRoomId: liveRoom.Id,
                cancellationToken: cancellationToken);

            if (trackAutoStartDecision)
            {
                await UpdateAutoStartDecisionAsync(
                    liveRoom,
                    AutoStartDecisionCodes.SkippedStorage,
                    $"Auto-start skipped because storage tier is {storageCheck.Tier}.",
                    storageCheck.Message,
                    cancellationToken);
            }

            throw new InvalidOperationException(storageMessage);
        }

        var effectiveSettings = _liveRoomRecordingSettingsResolver.Resolve(liveRoom, settings);
        var adapter = _livePlatformAdapterFactory.GetByPlatform(liveRoom.Platform);
        var preferredQuality = string.IsNullOrWhiteSpace(request.PreferredQuality)
            ? effectiveSettings.PreferredQuality
            : request.PreferredQuality.Trim();
        var outputFormat = request.OutputFormat ?? effectiveSettings.OutputFormat;
        var saveMode = effectiveSettings.SaveMode;
        var now = DateTimeOffset.UtcNow;
        var storageAnchorName = GetStorageAnchorName(liveRoom, settings);

        RecordSession recordSession;
        RecordTask initialTask;
        await using (await _recordingStartLock.AcquireAsync(liveRoom.Id, cancellationToken))
        {
            activeSession = await _recordSessionRepository.GetActiveByLiveRoomIdAsync(liveRoom.Id, cancellationToken);
            if (activeSession is not null)
            {
                throw new InvalidOperationException("An active recording session already exists for the live room.");
            }

            recordSession = new RecordSession(liveRoom.Id, preferredQuality, outputFormat, saveMode, now);
            await _recordSessionRepository.AddAsync(recordSession, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            initialTask = new RecordTask(liveRoom.Id, recordSession.Id, 1, preferredQuality, outputFormat, now);
            await _recordTaskRepository.AddAsync(initialTask, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        try
        {
            var liveStatus = await adapter.GetLiveStatusAsync(liveRoom.RoomId, cancellationToken);
            await _liveRoomStatusService.ApplySnapshotAsync(liveRoom, liveStatus, now, cancellationToken: cancellationToken);

            if (!liveStatus.IsLive)
            {
                initialTask.MarkFailed("The live room is currently offline.", now);
                recordSession.MarkFailed("The live room is currently offline.", now);
                if (trackAutoStartDecision)
                {
                    ApplyAutoStartDecision(
                        liveRoom,
                        AutoStartDecisionCodes.SkippedOffline,
                        "Auto-start skipped because the live room is offline.",
                        detail: null);
                }

                await _unitOfWork.SaveChangesAsync(cancellationToken);
                await _systemLogService.WriteAsync(
                    SystemLogLevel.Warning,
                    "RecordSession",
                    "Recording start skipped because the live room is offline.",
                    liveRoomId: liveRoom.Id,
                    recordSessionId: recordSession.Id,
                    recordTaskId: initialTask.Id,
                    cancellationToken: cancellationToken);

                return RecordModelMapper.MapTask(initialTask);
            }

            var streamResult = await adapter.GetStreamUrlAsync(liveRoom.RoomId, preferredQuality, cancellationToken);
            var outputPattern = BuildOutputPathPattern(
                settings.OutputRoot,
                settings.OutputDirectoryTemplate,
                settings.OutputFileNameTemplate,
                liveRoom.Platform,
                liveRoom.RoomId,
                storageAnchorName,
                liveRoom.Title,
                streamResult.SelectedQuality,
                outputFormat,
                saveMode,
                recordSession.Id,
                now);
            outputPattern = EnsureNonConflictingOutputPattern(outputPattern, outputFormat, saveMode, recordSession.Id);
            var initialOutputPath = ResolveSegmentOutputPath(outputPattern, outputFormat, saveMode, 1);

            recordSession.MarkStarting(streamResult.SelectedUrl, outputPattern, now);
            recordSession.ActivateSegment(1, now);
            initialTask.MarkStarting(streamResult.SelectedUrl, initialOutputPath, now);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            var ffmpegStarted = false;
            try
            {
                await _ffmpegService.StartAsync(recordSession, initialTask, streamResult, effectiveSettings, cancellationToken);
                ffmpegStarted = true;

                recordSession.MarkRunning(DateTimeOffset.UtcNow);
                initialTask.MarkRunning(DateTimeOffset.UtcNow);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch
            {
                if (ffmpegStarted)
                {
                    try
                    {
                        await _ffmpegService.KillAndWaitAsync(recordSession.Id, TimeSpan.FromSeconds(5), CancellationToken.None);
                    }
                    catch
                    {
                        // Best-effort process cleanup on post-start DB failure.
                    }
                }

                throw;
            }

            if (trackAutoStartDecision)
            {
                await UpdateAutoStartDecisionAsync(
                    liveRoom,
                    AutoStartDecisionCodes.Started,
                    "Auto-start created a recording session.",
                    $"sessionId={recordSession.Id}; taskId={initialTask.Id}",
                    cancellationToken);
            }

            await _systemLogService.WriteAsync(
                SystemLogLevel.Info,
                "RecordSession",
                $"Recording session started with quality={streamResult.SelectedQuality}, protocol={streamResult.SelectedProtocol}.",
                detail: outputPattern,
                liveRoomId: liveRoom.Id,
                recordSessionId: recordSession.Id,
                recordTaskId: initialTask.Id,
                cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            var failedAt = DateTimeOffset.UtcNow;
            initialTask.MarkFailed(ex.Message, failedAt);
            recordSession.MarkFailed(ex.Message, failedAt);
            if (trackAutoStartDecision)
            {
                ApplyAutoStartDecision(
                    liveRoom,
                    AutoStartDecisionCodes.FailedStartup,
                    "Auto-start failed while creating a recording session.",
                    ex.Message);
            }

            using var terminalStateCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _unitOfWork.SaveChangesAsync(terminalStateCts.Token);

            await _systemLogService.WriteAsync(
                SystemLogLevel.Error,
                "RecordSession",
                "Recording session startup failed.",
                ex.ToString(),
                liveRoom.Id,
                recordSession.Id,
                initialTask.Id,
                terminalStateCts.Token);

            if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            await _emailNotificationService.SendExceptionAsync(
                "RecordSession",
                "Recording session startup failed.",
                ex.ToString(),
                liveRoom,
                initialTask,
                cancellationToken);
            await _webhookNotificationService.SendExceptionAsync(
                "RecordSession",
                "Recording session startup failed.",
                ex.ToString(),
                liveRoom,
                initialTask,
                cancellationToken);
        }

        return RecordModelMapper.MapTask(initialTask);
    }

    public Task<DeleteCompletedRecordTasksResultDto> DeleteCompletedAsync(
        DeleteCompletedRecordTasksRequest request,
        CancellationToken cancellationToken = default) =>
        DeleteTasksAsync(request, cancellationToken);

    public async Task<DeleteCompletedRecordTasksResultDto> DeleteTasksAsync(
        DeleteCompletedRecordTasksRequest request,
        CancellationToken cancellationToken = default,
        IProgress<int>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        var taskIds = request.TaskIds
            .Where(static item => item != Guid.Empty)
            .Distinct()
            .ToArray();

        if (taskIds.Length == 0)
        {
            return CreateEmptyDeleteResult();
        }

        var recordTasks = await _recordTaskRepository.GetByIdsAsync(taskIds, cancellationToken);
        var tasksById = recordTasks.ToDictionary(static item => item.Id);
        var allowedOutputRoot = request.DeleteFiles
            ? (await _systemSettingsService.GetAsync(cancellationToken)).OutputRoot
            : null;
        var warnings = new List<string>();
        var deletedTaskIds = new List<Guid>();
        var deletedFilePaths = new List<string>();
        var deletedDanmakuPaths = new List<string>();
        var affectedSessionIds = new HashSet<Guid>();
        var affectedLiveRoomIds = new HashSet<Guid>();
        var processedCount = 0;

        foreach (var taskId in taskIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!tasksById.TryGetValue(taskId, out var recordTask))
            {
                warnings.Add($"Task {taskId} was not found.");
                processedCount++;
                progress?.Report(processedCount);
                continue;
            }

            if (IsActiveTaskStatus(recordTask.Status))
            {
                warnings.Add($"Task {recordTask.Id} is active and cannot be deleted.");
                processedCount++;
                progress?.Report(processedCount);
                continue;
            }

            if (IsUploadProtected(recordTask))
            {
                warnings.Add($"Task {recordTask.Id} is waiting for OpenList upload or cleanup and cannot be deleted.");
                processedCount++;
                progress?.Report(processedCount);
                continue;
            }

            if (request.DeleteFiles)
            {
                TryDeleteRecordOutput(
                    recordTask,
                    warnings,
                    deletedFilePaths,
                    deletedDanmakuPaths,
                    allowedOutputRoot,
                    cancellationToken);
            }

            if (recordTask.Result is not null)
            {
                _recordResultRepository.Remove(recordTask.Result);
            }

            _recordTaskRepository.Remove(recordTask);
            deletedTaskIds.Add(recordTask.Id);
            affectedSessionIds.Add(recordTask.RecordSessionId);
            affectedLiveRoomIds.Add(recordTask.LiveRoomId);
            processedCount++;
            progress?.Report(processedCount);
        }

        var deletedSessionIds = new List<Guid>();
        if (deletedTaskIds.Count > 0)
        {
            var relatedLogs = await _systemLogRepository.ListByRecordTaskIdsAsync(deletedTaskIds, cancellationToken);
            if (relatedLogs.Count > 0)
            {
                _systemLogRepository.RemoveRange(relatedLogs);
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        if (affectedSessionIds.Count > 0)
        {
            var sessions = await _recordSessionRepository.GetByIdsAsync(affectedSessionIds, cancellationToken);
            var sessionsToDelete = new List<RecordSession>();
            foreach (var session in sessions)
            {
                if (session.RecordTasks.Count != 0 || IsActiveSessionStatus(session.Status))
                {
                    continue;
                }

                sessionsToDelete.Add(session);
                deletedSessionIds.Add(session.Id);
            }

            if (sessionsToDelete.Count > 0)
            {
                var sessionLogs = await _systemLogRepository.ListByRecordSessionIdsAsync(deletedSessionIds, cancellationToken);
                if (sessionLogs.Count > 0)
                {
                    _systemLogRepository.RemoveRange(sessionLogs);
                }

                foreach (var session in sessionsToDelete)
                {
                    _recordSessionRepository.Remove(session);
                }
            }
        }

        if (deletedSessionIds.Count > 0)
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        if (deletedTaskIds.Count > 0 || deletedSessionIds.Count > 0)
        {
            await _systemLogService.WriteAsync(
                SystemLogLevel.Warning,
                "RecordTask",
                $"Deleted {deletedTaskIds.Count} recording task(s).",
                detail: request.DeleteFiles
                    ? $"video-files={deletedFilePaths.Count}; danmaku-files={deletedDanmakuPaths.Count}; sessions={deletedSessionIds.Count}"
                    : $"video-files=0; danmaku-files=0; sessions={deletedSessionIds.Count}",
                cancellationToken: cancellationToken);
        }

        if ((deletedTaskIds.Count > 0 || deletedSessionIds.Count > 0) && affectedLiveRoomIds.Count > 0)
        {
            await TryAutoRestartDeletedLiveRoomsAsync(affectedLiveRoomIds, cancellationToken);
        }

        return new DeleteCompletedRecordTasksResultDto
        {
            DeletedTaskIds = deletedTaskIds,
            DeletedFilePaths = deletedFilePaths,
            DeletedDanmakuPaths = deletedDanmakuPaths,
            DeletedSessionIds = deletedSessionIds,
            Warnings = warnings
        };
    }

    public async Task<DeleteCompletedRecordTasksResultDto> DeleteMissingFileTasksAsync(
        DeleteMissingFileRecordTasksRequest request,
        CancellationToken cancellationToken = default,
        IProgress<int>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        var tasks = await _recordTaskRepository.ListAsync(null, cancellationToken);
        var missingFileTaskIds = tasks
            .Where(static task => !IsActiveTaskStatus(task.Status) && !HasExistingVideoFile(task))
            .Select(static task => task.Id)
            .ToArray();

        if (missingFileTaskIds.Length == 0)
        {
            return CreateEmptyDeleteResult();
        }

        return await DeleteTasksAsync(
            new DeleteCompletedRecordTasksRequest
            {
                TaskIds = missingFileTaskIds,
                DeleteFiles = request.DeleteFiles
            },
            cancellationToken,
            progress);
    }

    public async Task<RecordPreviewTicketDto> CreatePreviewTicketAsync(Guid id, string mediaBaseUrl, CancellationToken cancellationToken = default)
    {
        var previewTicket = await _recordMediaService.CreatePreviewTicketAsync(id, cancellationToken);

        return new RecordPreviewTicketDto
        {
            Url = $"{mediaBaseUrl.TrimEnd('/')}/{previewTicket.Ticket}",
            ExpiresAt = previewTicket.ExpiresAt
        };
    }

    public async Task<RecordTaskDetailDto> StartManualTranscodeAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var recordTask = await _recordTaskRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Recording task was not found.");

        if (recordTask.OutputFormat != RecordOutputFormat.Mp4)
        {
            throw new InvalidOperationException("Only MP4 tasks support manual transcoding.");
        }

        if (IsActiveTaskStatus(recordTask.Status))
        {
            throw new InvalidOperationException("The task is still active. Stop the recording before starting manual transcoding.");
        }

        var started = await _ffmpegService.StartManualFinalizeTaskAsync(id, cancellationToken);
        if (!started)
        {
            throw new InvalidOperationException("No intermediate recording file is available for manual transcoding.");
        }

        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "FFmpeg",
            "Manual MP4 finalization was requested.",
            liveRoomId: recordTask.LiveRoomId,
            recordSessionId: recordTask.RecordSessionId,
            recordTaskId: recordTask.Id,
            cancellationToken: cancellationToken);

        return (await GetDetailAsync(id, cancellationToken))
               ?? throw new KeyNotFoundException("Recording task was not found after starting manual transcoding.");
    }

    public async Task<ManualSegmentCompletedTriggerResultDto> TriggerSegmentCompletedEventAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var recordTask = await _recordTaskRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Recording task was not found.");

        if (IsActiveTaskStatus(recordTask.Status))
        {
            throw new InvalidOperationException("The recording task is still active. Stop or wait for the segment to finish before triggering the completion event manually.");
        }

        var recordSession = await _recordSessionRepository.GetByIdAsync(recordTask.RecordSessionId, cancellationToken)
            ?? throw new KeyNotFoundException("Recording session was not found.");

        var segmentFilePath = recordTask.Result?.FilePath ?? recordTask.OutputFilePath;
        if (string.IsNullOrWhiteSpace(segmentFilePath))
        {
            throw new InvalidOperationException("The recording task does not have a segment output path to use for the completion event.");
        }

        var occurredAt = DateTimeOffset.UtcNow;
        var scriptResult = await _eventScriptService.RunSegmentCompletedAsync(
            recordTask.LiveRoom ?? recordSession.LiveRoom,
            recordSession,
            recordTask,
            recordTask.Result,
            segmentFilePath,
            occurredAt,
            forceRun: true,
            cancellationToken: cancellationToken);

        var succeeded = scriptResult?.Success ?? false;
        var message = scriptResult is null
            ? "未配置分片完成事件脚本。"
            : string.IsNullOrWhiteSpace(scriptResult.Message)
                ? (succeeded ? "已手动触发分片完成事件。" : "分片完成事件脚本执行失败。")
                : scriptResult.Message;

        await _systemLogService.WriteAsync(
            succeeded ? SystemLogLevel.Info : SystemLogLevel.Warning,
            "Script",
            succeeded ? "Segment completed event was triggered manually." : "Manual segment completed event script did not succeed.",
            $"{segmentFilePath} | {message}",
            liveRoomId: recordTask.LiveRoomId,
            recordSessionId: recordTask.RecordSessionId,
            recordTaskId: recordTask.Id,
            cancellationToken: cancellationToken);

        return new ManualSegmentCompletedTriggerResultDto
        {
            RecordTaskId = recordTask.Id,
            Success = succeeded,
            Message = message
        };
    }

    public async Task<RecordTaskDto> StopAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var recordTask = await _recordTaskRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Recording task was not found.");

        if (!IsActiveTaskStatus(recordTask.Status))
        {
            throw new InvalidOperationException("The recording task is not running.");
        }

        var session = await _recordSessionRepository.GetByIdAsync(recordTask.RecordSessionId, cancellationToken)
            ?? throw new KeyNotFoundException("Recording session was not found.");

        recordTask.MarkStopping(DateTimeOffset.UtcNow);
        session.MarkStopping(DateTimeOffset.UtcNow);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _ffmpegService.StopAsync(session.Id, cancellationToken);
        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "RecordSession",
            "Stop signal sent to the active recording session.",
            liveRoomId: recordTask.LiveRoomId,
            recordSessionId: session.Id,
            recordTaskId: recordTask.Id,
            cancellationToken: cancellationToken);

        return RecordModelMapper.MapTask(recordTask);
    }

    private async Task ReconcileActiveSessionsAsync(Guid? liveRoomId, CancellationToken cancellationToken)
    {
        var activeSessionIds = await _recordSessionRepository.ListActiveIdsAsync(liveRoomId, cancellationToken);
        foreach (var activeSessionId in activeSessionIds)
        {
            await _ffmpegService.TryReconcileInactiveSessionAsync(activeSessionId, cancellationToken);
        }
    }

    private async Task TryAutoRestartDeletedLiveRoomsAsync(
        IReadOnlyCollection<Guid> liveRoomIds,
        CancellationToken cancellationToken)
    {
        if (liveRoomIds.Count == 0)
        {
            return;
        }

        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (!settings.AutoStartRecordingOnLive)
        {
            foreach (var liveRoomId in liveRoomIds)
            {
                await TryUpdateAutoStartDecisionAsync(
                    liveRoomId,
                    AutoStartDecisionCodes.SkippedDisabled,
                    "Auto-start skipped because automatic start is disabled.",
                    detail: null,
                    cancellationToken);
            }

            return;
        }

        var storageCheck = _storageGuardService.CheckCanStartOrResume(settings);
        if (!storageCheck.CanStartNewRecording)
        {
            foreach (var liveRoomId in liveRoomIds)
            {
                await TryUpdateAutoStartDecisionAsync(
                    liveRoomId,
                    AutoStartDecisionCodes.SkippedStorage,
                    $"Auto-start skipped because storage tier is {storageCheck.Tier}.",
                    storageCheck.Message,
                    cancellationToken);
                await _systemLogService.WriteAsync(
                    SystemLogLevel.Warning,
                    "Storage",
                    "Immediate auto-start after session deletion skipped because storage is below resume threshold.",
                    storageCheck.Message,
                    liveRoomId: liveRoomId,
                    cancellationToken: cancellationToken);
            }

            return;
        }

        foreach (var liveRoomId in liveRoomIds)
        {
            var liveRoom = await _liveRoomRepository.GetByIdAsync(liveRoomId, cancellationToken);
            if (liveRoom is null)
            {
                continue;
            }

            if (!liveRoom.IsEnabled)
            {
                await UpdateAutoStartDecisionAsync(
                    liveRoom,
                    AutoStartDecisionCodes.SkippedDisabled,
                    "Auto-start skipped because the live room is disabled.",
                    detail: null,
                    cancellationToken);
                continue;
            }

            if (liveRoom.AvailabilityStatus != LiveRoomAvailabilityStatus.Live)
            {
                continue;
            }

            if (await _recordSessionRepository.GetActiveByLiveRoomIdAsync(liveRoom.Id, cancellationToken) is not null)
            {
                await UpdateAutoStartDecisionAsync(
                    liveRoom,
                    AutoStartDecisionCodes.SkippedActiveSession,
                    "Auto-start skipped because an active recording session already exists.",
                    detail: null,
                    cancellationToken);
                continue;
            }

            try
            {
                await _systemLogService.WriteAsync(
                    SystemLogLevel.Info,
                    "RecordSession",
                    "Live room is still online after session deletion. Attempting immediate auto-start.",
                    liveRoomId: liveRoom.Id,
                    cancellationToken: cancellationToken);

                await StartAsync(
                    new StartRecordTaskRequest
                    {
                        LiveRoomId = liveRoom.Id
                    },
                    trackAutoStartDecision: true,
                    cancellationToken);
            }
            catch (Exception ex)
            {
                await _systemLogService.WriteAsync(
                    SystemLogLevel.Warning,
                    "RecordSession",
                    "Immediate auto-start after session deletion did not start a recording session.",
                    ex.ToString(),
                    liveRoomId: liveRoom.Id,
                    cancellationToken: cancellationToken);
            }
        }
    }

    private async Task TryUpdateAutoStartDecisionAsync(
        Guid liveRoomId,
        string code,
        string summary,
        string? detail,
        CancellationToken cancellationToken)
    {
        var liveRoom = await _liveRoomRepository.GetByIdAsync(liveRoomId, cancellationToken);
        if (liveRoom is null)
        {
            return;
        }

        await UpdateAutoStartDecisionAsync(liveRoom, code, summary, detail, cancellationToken);
    }

    private async Task UpdateAutoStartDecisionAsync(
        LiveRoom liveRoom,
        string code,
        string summary,
        string? detail,
        CancellationToken cancellationToken)
    {
        ApplyAutoStartDecision(liveRoom, code, summary, detail);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static void ApplyAutoStartDecision(
        LiveRoom liveRoom,
        string code,
        string summary,
        string? detail)
    {
        liveRoom.SetLastAutoStartDecision(
            Truncate(code, 64),
            Truncate(summary, 256),
            Truncate(detail, 2048),
            DateTimeOffset.UtcNow);
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    internal static DeleteCompletedRecordTasksResultDto CreateEmptyDeleteResult() => new()
    {
        DeletedTaskIds = [],
        DeletedFilePaths = [],
        DeletedDanmakuPaths = [],
        DeletedSessionIds = [],
        Warnings = []
    };

    private static bool IsActiveTaskStatus(RecordTaskStatus status) =>
        status is RecordTaskStatus.Pending
            or RecordTaskStatus.Starting
            or RecordTaskStatus.Running
            or RecordTaskStatus.Stopping
            or RecordTaskStatus.Processing;

    private static bool HasExistingVideoFile(RecordTask task)
    {
        var candidatePath = !string.IsNullOrWhiteSpace(task.Result?.FilePath)
            ? task.Result!.FilePath
            : task.OutputFilePath;

        if (string.IsNullOrWhiteSpace(candidatePath))
        {
            return false;
        }

        var resolvedPath = Path.IsPathRooted(candidatePath)
            ? candidatePath
            : Path.GetFullPath(candidatePath, AppContext.BaseDirectory);

        return File.Exists(resolvedPath);
    }

    private static bool IsActiveSessionStatus(RecordSessionStatus status) =>
        status is RecordSessionStatus.Pending or RecordSessionStatus.Starting or RecordSessionStatus.Running or RecordSessionStatus.Stopping;

    internal static bool IsUploadProtected(RecordArtifactUploadStatus? status) =>
        status is RecordArtifactUploadStatus.Queued
            or RecordArtifactUploadStatus.Uploading
            or RecordArtifactUploadStatus.WaitingRetry;

    private static string BuildOutputPathPattern(
        string outputRoot,
        string outputDirectoryTemplate,
        string outputFileNameTemplate,
        LivePlatformType platform,
        string roomId,
        string? anchorName,
        string? title,
        string selectedQuality,
        RecordOutputFormat outputFormat,
        RecordSaveMode saveMode,
        Guid recordSessionId,
        DateTimeOffset now)
    {
        var localNow = ChinaTime.ToBeijingTime(now);
        var safeRoomId = SanitizeFileName(roomId, "room");
        var effectiveFileNameTemplate = EnsureSegmentSuffixTemplate(outputFileNameTemplate, saveMode);
        var baseFileStem = BuildFileNameStem(
            effectiveFileNameTemplate,
            platform,
            safeRoomId,
            anchorName,
            title,
            selectedQuality,
            localNow,
            recordSessionId,
            segmentSuffix: string.Empty);
        var directoryPath = BuildDirectoryPath(
            outputDirectoryTemplate,
            platform,
            safeRoomId,
            anchorName,
            title,
            selectedQuality,
            localNow,
            recordSessionId,
            baseFileStem);
        var fileNameStem = BuildFileNameStem(
            effectiveFileNameTemplate,
            platform,
            safeRoomId,
            anchorName,
            title,
            selectedQuality,
            localNow,
            recordSessionId,
            saveMode == RecordSaveMode.Segmented ? "_%05d" : string.Empty);
        var folder = Path.Combine(outputRoot, directoryPath);
        var extension = outputFormat == RecordOutputFormat.Ts ? "ts" : "mp4";
        return Path.Combine(folder, $"{fileNameStem}.{extension}");
    }

    private static string EnsureNonConflictingOutputPattern(
        string outputPattern,
        RecordOutputFormat outputFormat,
        RecordSaveMode saveMode,
        Guid recordSessionId)
    {
        var absolutePattern = Path.IsPathRooted(outputPattern)
            ? Path.GetFullPath(outputPattern)
            : Path.GetFullPath(outputPattern, AppContext.BaseDirectory);
        if (!HasOutputPatternConflict(absolutePattern, outputFormat, saveMode))
        {
            return outputPattern;
        }

        var extension = Path.GetExtension(outputPattern);
        var stem = outputPattern[..^extension.Length];
        var shortSessionId = recordSessionId.ToString("N")[..8];
        return $"{stem}_{shortSessionId}{extension}";
    }

    private static bool HasOutputPatternConflict(
        string outputPattern,
        RecordOutputFormat outputFormat,
        RecordSaveMode saveMode)
    {
        if (saveMode == RecordSaveMode.SingleFile)
        {
            if (File.Exists(outputPattern))
            {
                return true;
            }

            return outputFormat == RecordOutputFormat.Mp4 &&
                   File.Exists(Path.Combine(
                       Path.GetDirectoryName(outputPattern)!,
                       $"{Path.GetFileNameWithoutExtension(outputPattern)}.recording.ts"));
        }

        var directory = Path.GetDirectoryName(outputPattern);
        var filePattern = Path.GetFileName(outputPattern);
        var tokenIndex = filePattern.IndexOf("%05d", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(directory) || tokenIndex < 0 || !Directory.Exists(directory))
        {
            return false;
        }

        var prefix = filePattern[..tokenIndex];
        var finalSuffix = filePattern[(tokenIndex + 4)..];
        var recorderSuffix = outputFormat == RecordOutputFormat.Mp4
            ? Path.ChangeExtension(finalSuffix, ".ts")
            : finalSuffix;
        return Directory.EnumerateFiles(directory, $"{prefix}*", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Any(name => name is not null &&
                         (name.EndsWith(finalSuffix, StringComparison.OrdinalIgnoreCase) ||
                          name.EndsWith(recorderSuffix, StringComparison.OrdinalIgnoreCase)));
    }

    private static string? GetStorageAnchorName(LiveRoom liveRoom, Application.Models.Settings.SystemSettingsDto settings)
    {
        if (!settings.UseAliasForStorage)
        {
            return liveRoom.AnchorName;
        }

        return string.IsNullOrWhiteSpace(liveRoom.Alias)
            ? liveRoom.AnchorName
            : liveRoom.Alias;
    }

    internal static string ResolveSegmentOutputPath(
        string outputPathPattern,
        RecordOutputFormat outputFormat,
        RecordSaveMode saveMode,
        int segmentIndex)
    {
        if (saveMode != RecordSaveMode.Segmented)
        {
            return outputPathPattern;
        }

        return outputPathPattern.Replace("%05d", $"{Math.Max(1, segmentIndex):D5}", StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildDirectoryPath(
        string template,
        LivePlatformType platform,
        string roomId,
        string? anchorName,
        string? title,
        string quality,
        DateTimeOffset now,
        Guid recordSessionId,
        string fileStem)
    {
        var raw = ApplyOutputTemplate(
            template,
            platform,
            roomId,
            anchorName,
            title,
            quality,
            now,
            recordSessionId,
            forPathSegment: true,
            fileStem,
            segmentSuffix: string.Empty);
        var parts = raw
            .Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static part => SanitizeFileName(part, "untitled"))
            .Where(static part => !string.IsNullOrWhiteSpace(part))
            .ToArray();

        return parts.Length == 0 ? now.ToString("yyyy/MM/dd") : Path.Combine(parts);
    }

    private static string BuildFileNameStem(
        string template,
        LivePlatformType platform,
        string roomId,
        string? anchorName,
        string? title,
        string quality,
        DateTimeOffset now,
        Guid recordSessionId,
        string segmentSuffix)
    {
        var raw = ApplyOutputTemplate(
            template,
            platform,
            roomId,
            anchorName,
            title,
            quality,
            now,
            recordSessionId,
            forPathSegment: false,
            fileStem: string.Empty,
            segmentSuffix);
        return SanitizeFileName(raw, $"{now:yyyyMMdd_HHmmss}_{roomId}");
    }

    private static string EnsureSegmentSuffixTemplate(string template, RecordSaveMode saveMode)
    {
        var effectiveTemplate = string.IsNullOrWhiteSpace(template)
            ? "{HHmmss}_{quality}_{anchor}_{title}_{roomId}{segmentSuffix}"
            : template.Trim();

        if (saveMode != RecordSaveMode.Segmented)
        {
            return effectiveTemplate;
        }

        if (effectiveTemplate.Contains("{segmentSuffix}", StringComparison.OrdinalIgnoreCase) ||
            effectiveTemplate.Contains("%05d", StringComparison.OrdinalIgnoreCase))
        {
            return effectiveTemplate;
        }

        return $"{effectiveTemplate}{{segmentSuffix}}";
    }

    private static string ApplyOutputTemplate(
        string template,
        LivePlatformType platform,
        string roomId,
        string? anchorName,
        string? title,
        string quality,
        DateTimeOffset now,
        Guid recordSessionId,
        bool forPathSegment,
        string fileStem,
        string segmentSuffix)
    {
        var effectiveTemplate = string.IsNullOrWhiteSpace(template)
            ? (forPathSegment ? "{platform}/{yyyy}/{MM}/{dd}/{anchor}" : "{HHmmss}_{quality}_{anchor}_{title}_{roomId}{segmentSuffix}")
            : template;

        // Path tokens must stay case-sensitive so {MM} (month) and {mm} (minute) don't collide.
        var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["platform"] = platform.ToString(),
            ["roomId"] = roomId,
            ["anchor"] = NormalizeTokenValue(anchorName, "unknown-anchor"),
            ["title"] = NormalizeTokenValue(title, "untitled"),
            ["quality"] = NormalizeTokenValue(quality, "origin"),
            ["sessionId"] = recordSessionId.ToString("N")[..8],
            ["fileStem"] = fileStem,
            ["segmentSuffix"] = segmentSuffix,
            ["yyyy"] = now.ToString("yyyy"),
            ["MM"] = now.ToString("MM"),
            ["dd"] = now.ToString("dd"),
            ["HH"] = now.ToString("HH"),
            ["mm"] = now.ToString("mm"),
            ["ss"] = now.ToString("ss"),
            ["yyyyMMdd"] = now.ToString("yyyyMMdd"),
            ["HHmmss"] = now.ToString("HHmmss"),
            ["date"] = now.ToString("yyyyMMdd"),
            ["time"] = now.ToString("HHmmss")
        };

        return Regex.Replace(
            effectiveTemplate,
            "{(?<name>[a-zA-Z0-9]+)}",
            match =>
            {
                var name = match.Groups["name"].Value;
                return tokens.TryGetValue(name, out var value) ? value : string.Empty;
            });
    }

    private static string NormalizeTokenValue(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private static string SanitizeFileName(string? value, string fallback)
    {
        var candidate = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        var invalidChars = Path.GetInvalidFileNameChars();
        var sanitized = new string(candidate.Select(ch => invalidChars.Contains(ch) ? '_' : ch).ToArray());
        sanitized = Regex.Replace(sanitized, @"\s+", " ").Trim();
        sanitized = sanitized.Trim('.', ' ');

        if (string.IsNullOrWhiteSpace(sanitized))
        {
            sanitized = fallback;
        }

        return sanitized.Length <= 96 ? sanitized : sanitized[..96].Trim();
    }

    internal static bool IsUploadProtected(RecordTask recordTask) =>
        IsUploadProtected(recordTask.UploadJob?.Status ?? recordTask.Result?.UploadStatus) ||
        recordTask.UploadJob?.HasPendingRemoteCleanup == true;

    internal static void TryDeleteRecordOutput(
        RecordTask recordTask,
        List<string> warnings,
        List<string> deletedFilePaths,
        List<string> deletedDanmakuPaths,
        string? allowedOutputRoot = null,
        CancellationToken cancellationToken = default)
    {
        var videoPaths = new List<string>();
        if (!string.IsNullOrWhiteSpace(recordTask.Result?.FilePath))
        {
            videoPaths.Add(recordTask.Result.FilePath);
        }

        if (!string.IsNullOrWhiteSpace(recordTask.OutputFilePath) &&
            !videoPaths.Contains(recordTask.OutputFilePath, StringComparer.OrdinalIgnoreCase))
        {
            videoPaths.Add(recordTask.OutputFilePath);
        }

        foreach (var videoPath in videoPaths)
        {
            TryDeletePath(videoPath, warnings, deletedFilePaths, $"output for task {recordTask.Id}", allowedOutputRoot, cancellationToken);
            TryDeleteIntermediateRecordingArtifacts(videoPath, recordTask.OutputFormat, warnings, deletedFilePaths, recordTask.Id, allowedOutputRoot, cancellationToken);
            TryDeleteThumbnailQuietly(videoPath, allowedOutputRoot);
        }

        var danmakuCandidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(recordTask.Result?.DanmakuFilePath))
        {
            danmakuCandidates.Add(recordTask.Result.DanmakuFilePath);
        }

        foreach (var videoPath in videoPaths)
        {
            var guessedXml = Path.ChangeExtension(videoPath, ".xml");
            if (!string.IsNullOrWhiteSpace(guessedXml) &&
                !danmakuCandidates.Contains(guessedXml, StringComparer.OrdinalIgnoreCase) &&
                File.Exists(NormalizeAbsoluteOrBasePath(guessedXml)))
            {
                danmakuCandidates.Add(guessedXml);
            }
        }

        foreach (var danmakuPath in danmakuCandidates)
        {
            TryDeletePath(danmakuPath, warnings, deletedDanmakuPaths, $"danmaku for task {recordTask.Id}", allowedOutputRoot, cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(allowedOutputRoot))
        {
            foreach (var deletedPath in videoPaths.Concat(danmakuCandidates))
            {
                var abs = NormalizeAbsoluteOrBasePath(deletedPath);
                TryPruneEmptyDirectories(Path.GetDirectoryName(abs), allowedOutputRoot);
            }
        }
    }

    private static string NormalizeAbsoluteOrBasePath(string path) =>
        Path.IsPathRooted(path)
            ? Path.GetFullPath(path)
            : Path.GetFullPath(path, AppContext.BaseDirectory);

    private static void TryDeleteIntermediateRecordingArtifacts(
        string finalOutputPath,
        RecordOutputFormat outputFormat,
        List<string> warnings,
        List<string> deletedFilePaths,
        Guid recordTaskId,
        string? allowedOutputRoot = null,
        CancellationToken cancellationToken = default)
    {
        var absoluteFinalPath = NormalizeAbsoluteOrBasePath(finalOutputPath);
        var dir = Path.GetDirectoryName(absoluteFinalPath) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(absoluteFinalPath);
        var fileName = Path.GetFileName(absoluteFinalPath);
        var manifestPath = $"{absoluteFinalPath}.segments.json";

        var intermediateCandidates = new List<string>
        {
            Path.Combine(dir, $"{stem}.remux.mp4"),
            Path.Combine(dir, $".{fileName}.{recordTaskId:N}.ffconcat"),
            $"{absoluteFinalPath}.repairing"
        };

        if (outputFormat == RecordOutputFormat.Mp4)
        {
            intermediateCandidates.Add(Path.ChangeExtension(absoluteFinalPath, ".ts"));
            intermediateCandidates.Add(Path.Combine(dir, $"{stem}.recording.ts"));
        }

        if (File.Exists(manifestPath))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifestPath));
                if (doc.RootElement.TryGetProperty("SegmentPaths", out var segs) && segs.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var el in segs.EnumerateArray())
                    {
                        var segPath = el.GetString();
                        if (!string.IsNullOrWhiteSpace(segPath))
                        {
                            intermediateCandidates.Add(segPath);
                        }
                    }
                }
            }
            catch { }

            intermediateCandidates.Add(manifestPath);
        }

        foreach (var candidate in intermediateCandidates
                     .Where(static path => !string.IsNullOrWhiteSpace(path))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(candidate, absoluteFinalPath, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate))
            {
                continue;
            }

            TryDeletePath(candidate, warnings, deletedFilePaths, $"intermediate output for task {recordTaskId}", allowedOutputRoot, cancellationToken);
        }
    }

    private static void TryDeleteThumbnailQuietly(string videoPath, string? allowedOutputRoot)
    {
        if (string.IsNullOrWhiteSpace(allowedOutputRoot)) return;
        try
        {
            var root = NormalizeAbsoluteOrBasePath(allowedOutputRoot);
            var absVideo = NormalizeAbsoluteOrBasePath(videoPath);
            var rel = Path.GetRelativePath(root, absVideo);
            if (rel.StartsWith("..", StringComparison.Ordinal)) return;
            var safe = rel.Replace('\\', '/').TrimStart('/').Replace('/', '_');
            var thumb = Path.Combine(root, ".thumbnails", $"{safe}.jpg");
            if (File.Exists(thumb))
            {
                File.Delete(thumb);
            }
        }
        catch { }
    }

    internal static void TryPruneEmptyDirectories(string? directoryPath, string allowedOutputRoot)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || string.IsNullOrWhiteSpace(allowedOutputRoot)) return;
        try
        {
            var root = NormalizeAbsoluteOrBasePath(allowedOutputRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var current = Path.GetFullPath(directoryPath);
            while (!string.IsNullOrWhiteSpace(current))
            {
                var trimmed = current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(trimmed, root, StringComparison.OrdinalIgnoreCase) ||
                    !trimmed.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                if (!Directory.Exists(trimmed) || Directory.EnumerateFileSystemEntries(trimmed).Any())
                {
                    break;
                }

                Directory.Delete(trimmed, recursive: false);
                current = Path.GetDirectoryName(trimmed);
            }
        }
        catch { }
    }

    internal static void TryDeleteSessionRecoveryDirectories(
        Guid sessionId,
        IEnumerable<string?> hintFilePaths,
        string? allowedOutputRoot = null)
    {
        var sessionKey = sessionId.ToString("N");
        var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in hintFilePaths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            string? dir;
            try
            {
                dir = Path.GetDirectoryName(NormalizeAbsoluteOrBasePath(path));
            }
            catch
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(dir) || !seenDirs.Add(dir))
            {
                continue;
            }

            try
            {
                var recoveryParent = Path.Combine(dir, ".liverecorder-recovery");
                var sessionRecoveryDir = Path.Combine(recoveryParent, sessionKey);
                if (!Directory.Exists(sessionRecoveryDir) || IsUnsafeDeletionTarget(sessionRecoveryDir, allowedOutputRoot))
                {
                    continue;
                }

                var dirInfo = new DirectoryInfo(sessionRecoveryDir);
                if (dirInfo.LinkTarget is not null)
                {
                    continue;
                }

                Directory.Delete(sessionRecoveryDir, recursive: true);
                if (!string.IsNullOrWhiteSpace(allowedOutputRoot))
                {
                    TryPruneEmptyDirectories(recoveryParent, allowedOutputRoot);
                }
                else if (Directory.Exists(recoveryParent) && !Directory.EnumerateFileSystemEntries(recoveryParent).Any())
                {
                    Directory.Delete(recoveryParent, recursive: false);
                }
            }
            catch
            {
                // Best-effort cleanup of merge backup directory.
            }
        }
    }

    internal static void TryDeletePath(
        string path,
        List<string> warnings,
        List<string> deletedPaths,
        string label,
        string? allowedOutputRoot = null,
        CancellationToken cancellationToken = default)
    {
        // Checked before the try block so a cancel request aborts the batch instead of being
        // swallowed as a deletion warning.
        cancellationToken.ThrowIfCancellationRequested();

        string absolutePath;
        try
        {
            absolutePath = Path.IsPathRooted(path)
                ? Path.GetFullPath(path)
                : Path.GetFullPath(path, AppContext.BaseDirectory);
        }
        catch (Exception ex)
        {
            warnings.Add($"Skipped invalid path for {label}: {ex.Message}");
            return;
        }

        try
        {
            if (IsUnsafeDeletionTarget(absolutePath, allowedOutputRoot))
            {
                warnings.Add($"Skipped deleting suspicious path: {absolutePath}");
                return;
            }

            if (Directory.Exists(absolutePath))
            {
                warnings.Add($"Skipped deleting directory path for {label}: {absolutePath}");
                return;
            }

            if (File.Exists(absolutePath))
            {
                var fileInfo = new FileInfo(absolutePath);
                if (fileInfo.LinkTarget is not null)
                {
                    warnings.Add($"Skipped deleting symbolic link for {label}: {absolutePath}");
                    return;
                }

                File.Delete(absolutePath);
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

    internal static bool IsUnsafeDeletionTarget(string absolutePath, string? allowedOutputRoot = null)
    {
        var normalized = Path.GetFullPath(absolutePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var root = Path.GetPathRoot(normalized)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrWhiteSpace(normalized) ||
            normalized.Length < 4 ||
            string.Equals(normalized, root, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(allowedOutputRoot))
        {
            var normalizedRoot = Path.GetFullPath(allowedOutputRoot, AppContext.BaseDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            var requiredPrefix = normalizedRoot + Path.DirectorySeparatorChar;
            if (!normalized.StartsWith(requiredPrefix, comparison))
            {
                return true;
            }
        }

        return false;
    }
}
