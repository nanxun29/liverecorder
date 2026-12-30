using System.Collections.Concurrent;
using System.Text;
using LiveRecorder.Application.Common;
using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Notifications;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Abstractions.Storage;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Services;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace LiveRecorder.Infrastructure.Services;

public sealed class LiveRoomPollingBackgroundService : BackgroundService, ILiveRoomPollingSignal
{
    private static readonly TimeSpan TransientRetryDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan OfflineGracefulStopTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan OfflineForcedStopTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ExceptionEmailCooldown = TimeSpan.FromHours(6);
    private static readonly TimeSpan PollDispatchSpacing = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan MinimumIdleDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PerRoomPollingTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan OfflineConfirmationDelay = TimeSpan.FromSeconds(10);
    private const int MaxConcurrentLiveRoomPolls = 2;

    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ILogger<LiveRoomPollingBackgroundService> _logger;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _exceptionEmailSentAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _nextPollDueAt = new();
    private readonly ConcurrentDictionary<Guid, byte> _explicitImmediateProbes = new();
    private readonly SemaphoreSlim _wakeSignal = new(0);

    public LiveRoomPollingBackgroundService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<LiveRoomPollingBackgroundService> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _logger = logger;
    }

    public void RequestImmediatePoll(Guid liveRoomId, TimeSpan? delay = null)
    {
        var requestedDueAt = DateTimeOffset.UtcNow + (delay ?? MinimumIdleDelay);
        _explicitImmediateProbes[liveRoomId] = 0;
        _nextPollDueAt.AddOrUpdate(
            liveRoomId,
            requestedDueAt,
            (_, current) => requestedDueAt < current ? requestedDueAt : current);

        try
        {
            _wakeSignal.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.FromSeconds(60);

            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var settingsService = scope.ServiceProvider.GetRequiredService<ISystemSettingsService>();
                var settings = await settingsService.GetAsync(stoppingToken);
                var ffmpegService = scope.ServiceProvider.GetRequiredService<IFfmpegService>();
                await ffmpegService.ResumeRecoveringSessionsAsync(stoppingToken);
                var recoveredPendingSessions = await ffmpegService.RecoverStalePendingSessionsAsync(stoppingToken);
                if (recoveredPendingSessions > 0)
                {
                    _logger.LogWarning(
                        "Recovered {SessionCount} stale pending recording sessions.",
                        recoveredPendingSessions);
                }
                var recoveredOrphanedSessions = await ffmpegService.RecoverOrphanedTerminalSessionTasksAsync(stoppingToken);
                if (recoveredOrphanedSessions > 0)
                {
                    _logger.LogWarning(
                        "Recovered {SessionCount} terminal recording sessions that still contained active segment tasks.",
                        recoveredOrphanedSessions);
                }
                // Always try to resume paused MP4 finalizations — even (especially) under the Red
                // tier. Finalization is what flips a task to Completed, which fires the
                // segment_completed script (upload + delete source) that frees disk space. Skipping
                // it while storage is low is exactly what caused the low-storage deadlock.
                // ResumePausedFinalizationsAsync internally no-ops only when space is truly
                // insufficient to remux, and it is retried every poll cycle.
                await ffmpegService.ResumePausedFinalizationsAsync(stoppingToken);
                await ffmpegService.ResumeArtifactRepairsAsync(stoppingToken);

                var dbContext = scope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
                var now = DateTimeOffset.UtcNow;

                if (!settings.EnableBackgroundPolling)
                {
                    var explicitProbeIds = _explicitImmediateProbes.Keys.ToArray();
                    if (explicitProbeIds.Length == 0)
                    {
                        await WaitForNextRunAsync(TimeSpan.FromSeconds(Math.Clamp(settings.PollingIntervalSeconds, 10, 3600)), stoppingToken);
                        continue;
                    }

                    var explicitRooms = await dbContext.LiveRooms
                        .AsNoTracking()
                        .Where(item => item.IsEnabled && explicitProbeIds.Contains(item.Id))
                        .Select(static item => new
                        {
                            item.Id,
                            item.UpdatedAt,
                            item.IsPriority,
                            item.PollingIntervalSecondsOverride
                        })
                        .ToListAsync(stoppingToken);

                    var explicitRoomIdSet = explicitRooms.Select(static item => item.Id).ToHashSet();
                    foreach (var requestedId in explicitProbeIds)
                    {
                        if (!explicitRoomIdSet.Contains(requestedId))
                        {
                            _explicitImmediateProbes.TryRemove(requestedId, out _);
                        }
                    }

                    var explicitCandidates = explicitRooms
                        .Select(item =>
                        {
                            var intervalSeconds = GetEffectivePollingIntervalSeconds(settings.PollingIntervalSeconds, item.PollingIntervalSecondsOverride);
                            var dueAt = _nextPollDueAt.TryGetValue(item.Id, out var scheduledDueAt)
                                ? scheduledDueAt
                                : now;
                            return new PollCandidate(item.Id, dueAt, item.IsPriority, item.UpdatedAt, intervalSeconds);
                        })
                        .ToList();

                    var dueExplicit = explicitCandidates
                        .Where(item => item.DueAt <= now)
                        .OrderByDescending(static item => item.IsPriority)
                        .ThenBy(static item => item.DueAt)
                        .ToList();

                    if (dueExplicit.Count > 0)
                    {
                        await PollLiveRoomsAsync(dueExplicit, settings, stoppingToken);
                        delay = MinimumIdleDelay;
                    }
                    else if (explicitCandidates.Count > 0)
                    {
                        var nextExplicitDueAt = explicitCandidates.Min(static item => item.DueAt);
                        delay = ClampDelay(nextExplicitDueAt - now);
                    }
                    else
                    {
                        delay = TimeSpan.FromSeconds(Math.Clamp(settings.PollingIntervalSeconds, 10, 3600));
                    }

                    await WaitForNextRunAsync(delay, stoppingToken);
                    continue;
                }

                var candidates = (await dbContext.LiveRooms
                        .AsNoTracking()
                        .Where(static item => item.IsEnabled)
                        .Select(static item => new
                        {
                            item.Id,
                            item.UpdatedAt,
                            item.LastCheckedAt,
                            item.IsPriority,
                            item.PollingIntervalSecondsOverride
                        })
                        .ToListAsync(stoppingToken))
                    .ToList();

                var pollCandidates = candidates
                    .Select(item =>
                    {
                        var intervalSeconds = GetEffectivePollingIntervalSeconds(settings.PollingIntervalSeconds, item.PollingIntervalSecondsOverride);
                        var baselineDueAt = item.LastCheckedAt?.AddSeconds(intervalSeconds) ?? DateTimeOffset.MinValue;
                        var dueAt = _nextPollDueAt.TryGetValue(item.Id, out var scheduledDueAt) && scheduledDueAt < baselineDueAt
                            ? scheduledDueAt
                            : baselineDueAt;
                        return new PollCandidate(item.Id, dueAt, item.IsPriority, item.UpdatedAt, intervalSeconds);
                    })
                    .ToList();

                if (pollCandidates.Count == 0)
                {
                    delay = TimeSpan.FromSeconds(Math.Clamp(settings.PollingIntervalSeconds, 10, 3600));
                }
                else
                {
                    var dueCandidates = pollCandidates
                        .Where(item => item.DueAt <= now)
                        .OrderByDescending(static item => item.IsPriority)
                        .ThenBy(static item => item.DueAt)
                        .ThenBy(static item => item.UpdatedAt)
                        .ToList();

                    if (dueCandidates.Count == 0)
                    {
                        var nextDueAt = pollCandidates.Min(static item => item.DueAt);
                        delay = nextDueAt <= now
                            ? MinimumIdleDelay
                            : ClampDelay(nextDueAt - now);
                    }
                    else
                    {
                        await PollLiveRoomsAsync(dueCandidates, settings, stoppingToken);
                        delay = MinimumIdleDelay;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (DatabaseCircuitOpenException)
            {
                // Circuit is open — skip this iteration and wait
                _logger.LogDebug("Polling loop skipped: database circuit breaker is open");
                delay = TimeSpan.FromSeconds(30);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Background live room polling failed");

                try
                {
                    using var notificationScope = _serviceScopeFactory.CreateScope();
                    var logService = notificationScope.ServiceProvider.GetRequiredService<ISystemLogService>();
                    var emailNotificationService = notificationScope.ServiceProvider.GetRequiredService<IEmailNotificationService>();
                    var webhookNotificationService = notificationScope.ServiceProvider.GetRequiredService<IWebhookNotificationService>();
                    await logService.WriteAsync(
                        SystemLogLevel.Error,
                        "Scheduler",
                        "Background live room polling failed.",
                        ex.ToString(),
                        cancellationToken: CancellationToken.None);
                    if (ShouldSendExceptionEmail(BuildExceptionEmailKey("background-loop", ex)))
                    {
                        await emailNotificationService.SendExceptionAsync(
                            "Scheduler",
                            "Background live room polling failed.",
                            ex.ToString(),
                            cancellationToken: stoppingToken);
                        await webhookNotificationService.SendExceptionAsync(
                            "Scheduler",
                            "Background live room polling failed.",
                            ex.ToString(),
                            cancellationToken: stoppingToken);
                    }
                }
                catch (Exception notificationEx)
                {
                    _logger.LogWarning(notificationEx, "Scheduler failure notification send failed");
                }
            }

            await WaitForNextRunAsync(delay, stoppingToken);
        }
    }

    private async Task WaitForNextRunAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        while (_wakeSignal.CurrentCount > 0)
        {
            await _wakeSignal.WaitAsync(CancellationToken.None);
        }

        var effectiveDelay = ClampDelay(delay);
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        delayCts.CancelAfter(effectiveDelay);
        try
        {
            await _wakeSignal.WaitAsync(delayCts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Normal idle timeout elapsed without an immediate wake signal.
        }
    }

    private static TimeSpan ClampDelay(TimeSpan delay)
    {
        if (delay <= TimeSpan.Zero)
        {
            return MinimumIdleDelay;
        }

        return delay < MinimumIdleDelay
            ? MinimumIdleDelay
            : delay > TimeSpan.FromHours(1)
                ? TimeSpan.FromHours(1)
                : delay;
    }

    private static int GetEffectivePollingIntervalSeconds(int globalIntervalSeconds, int? overrideIntervalSeconds) =>
        Math.Clamp(overrideIntervalSeconds ?? globalIntervalSeconds, 10, 3600);

    internal static bool RequiresOfflineConfirmation(bool isLive) => !isLive;

    internal static bool RequiresOfflineConfirmation(LiveRoomAvailabilityStatus previousStatus, bool isLive) =>
        previousStatus == LiveRoomAvailabilityStatus.Live && !isLive;

    private async Task PollLiveRoomsAsync(
        IReadOnlyList<PollCandidate> liveRooms,
        SystemSettingsDto settings,
        CancellationToken cancellationToken)
    {
        if (liveRooms.Count == 0)
        {
            return;
        }

        using var semaphore = new SemaphoreSlim(Math.Min(MaxConcurrentLiveRoomPolls, liveRooms.Count));
        var tasks = new List<Task>(liveRooms.Count);
        Exception? loopException = null;

        try
        {
            for (var index = 0; index < liveRooms.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                await semaphore.WaitAsync(cancellationToken);
                var liveRoom = liveRooms[index];
                tasks.Add(PollLiveRoomWithReleaseAsync(liveRoom, settings, semaphore, cancellationToken));

                if (index < liveRooms.Count - 1)
                {
                    await Task.Delay(PollDispatchSpacing, cancellationToken);
                }
            }
        }
        catch (Exception ex)
        {
            loopException = ex;
            throw;
        }
        finally
        {
            if (tasks.Count > 0)
            {
                try
                {
                    await Task.WhenAll(tasks);
                }
                catch when (loopException is not null)
                {
                    // Preserve original cancellation/loop failure while guaranteeing semaphore is not disposed early.
                }
            }
        }
    }

    private async Task PollLiveRoomWithReleaseAsync(
        PollCandidate liveRoom,
        SystemSettingsDto settings,
        SemaphoreSlim semaphore,
        CancellationToken cancellationToken)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(PerRoomPollingTimeout);

            try
            {
                await PollLiveRoomAsync(liveRoom.LiveRoomId, liveRoom.IntervalSeconds, settings, timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
            {
                await HandlePollingTimeoutAsync(liveRoom.LiveRoomId, cancellationToken);
            }
        }
        finally
        {
            semaphore.Release();
        }
    }

    private async Task HandlePollingTimeoutAsync(Guid liveRoomId, CancellationToken cancellationToken)
    {
        RequestImmediatePoll(liveRoomId, TransientRetryDelay);

        try
        {
            using var scope = _serviceScopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
            var logService = scope.ServiceProvider.GetRequiredService<ISystemLogService>();

            var liveRoom = await dbContext.LiveRooms.FirstOrDefaultAsync(item => item.Id == liveRoomId, cancellationToken);
            if (liveRoom is not null)
            {
                await UpdateAutoStartDecisionAsync(
                    dbContext,
                    liveRoom,
                    AutoStartDecisionCodes.PollFailedTransient,
                    "Auto-start is pending because live status polling timed out.",
                    $"Polling exceeded {PerRoomPollingTimeout.TotalSeconds:0} seconds and was cancelled for recovery.",
                    CancellationToken.None);

                await logService.WriteAsync(
                    SystemLogLevel.Warning,
                    "Scheduler",
                    "Background polling timed out for a live room. The room will be retried shortly.",
                    $"Polling exceeded {PerRoomPollingTimeout.TotalSeconds:0} seconds and was cancelled for recovery.",
                    liveRoomId: liveRoomId,
                    cancellationToken: CancellationToken.None);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Polling timeout recovery failed for live room {LiveRoomId}", liveRoomId);
        }
    }

    private async Task PollLiveRoomAsync(
        Guid liveRoomId,
        int intervalSeconds,
        SystemSettingsDto settings,
        CancellationToken cancellationToken)
    {
        using var scope = _serviceScopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<LiveRecorderDbContext>();
        var adapterFactory = scope.ServiceProvider.GetRequiredService<ILivePlatformAdapterFactory>();
        var ffmpegService = scope.ServiceProvider.GetRequiredService<IFfmpegService>();
        var recordService = scope.ServiceProvider.GetRequiredService<RecordService>();
        var liveRoomStatusService = scope.ServiceProvider.GetRequiredService<LiveRoomStatusService>();
        var logService = scope.ServiceProvider.GetRequiredService<ISystemLogService>();
        var emailNotificationService = scope.ServiceProvider.GetRequiredService<IEmailNotificationService>();
        var webhookNotificationService = scope.ServiceProvider.GetRequiredService<IWebhookNotificationService>();
        var storageGuardService = scope.ServiceProvider.GetRequiredService<IStorageGuardService>();

        _explicitImmediateProbes.TryRemove(liveRoomId, out _);

        var liveRoom = await dbContext.LiveRooms.FirstOrDefaultAsync(item => item.Id == liveRoomId, cancellationToken);
        if (liveRoom is null || !liveRoom.IsEnabled)
        {
            _nextPollDueAt.TryRemove(liveRoomId, out _);
            return;
        }

        var nextDueAt = DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(intervalSeconds, 10, 3600));

        try
        {
            var adapter = adapterFactory.GetByPlatform(liveRoom.Platform);
            var liveStatus = await adapter.GetLiveStatusAsync(liveRoom.RoomId, cancellationToken);
            if (liveRoom.LastCheckedAt.HasValue && RequiresOfflineConfirmation(liveRoom.AvailabilityStatus, liveStatus.IsLive))
            {
                await Task.Delay(OfflineConfirmationDelay, cancellationToken);
                var confirmation = await adapter.GetLiveStatusAsync(liveRoom.RoomId, cancellationToken);
                if (confirmation.IsLive)
                {
                    _logger.LogInformation(
                        "Ignored a transient offline sample for live room {RoomId}; the confirmation check is live.",
                        liveRoom.RoomId);
                }

                liveStatus = confirmation;
            }

            var now = DateTimeOffset.UtcNow;

            await liveRoomStatusService.ApplySnapshotAsync(liveRoom, liveStatus, now, cancellationToken: cancellationToken);
            await SaveChangesWithRetryAsync(dbContext, cancellationToken);

            if (!liveStatus.IsLive)
            {
                await CompleteActiveSessionsForOfflineRoomAsync(
                    dbContext,
                    ffmpegService,
                    logService,
                    liveRoom.Id,
                    cancellationToken);
                return;
            }

            var guardCheck = storageGuardService.CheckCanStartOrResume(settings);
            if (guardCheck.ShouldPauseActive)
            {
                await PauseActiveSessionsForLowStorageAsync(
                    dbContext,
                    ffmpegService,
                    logService,
                    emailNotificationService,
                    webhookNotificationService,
                    liveRoom,
                    liveRoom.Id,
                    guardCheck.Message,
                    cancellationToken);
            }

            if (!settings.AutoStartRecordingOnLive)
            {
                await UpdateAutoStartDecisionAsync(
                    dbContext,
                    liveRoom,
                    AutoStartDecisionCodes.SkippedDisabled,
                    "Auto-start skipped because automatic start is disabled.",
                    detail: null,
                    cancellationToken);
                return;
            }


            var reconciledStaleSessionIds = await ReconcileStaleActiveSessionsAsync(
                dbContext,
                ffmpegService,
                liveRoom.Id,
                cancellationToken);
            foreach (var reconciledSessionId in reconciledStaleSessionIds)
            {
                await logService.WriteAsync(
                    SystemLogLevel.Warning,
                    "Scheduler",
                    "Recovered a stale active recording session before auto-start check.",
                    liveRoomId: liveRoom.Id,
                    recordSessionId: reconciledSessionId,
                    cancellationToken: cancellationToken);
            }

            if (!guardCheck.CanStartNewRecording)
            {
                await UpdateAutoStartDecisionAsync(
                    dbContext,
                    liveRoom,
                    AutoStartDecisionCodes.SkippedStorage,
                    $"Auto-start skipped because storage tier is {guardCheck.Tier}.",
                    guardCheck.Message,
                    cancellationToken);
                await logService.WriteAsync(
                    SystemLogLevel.Warning,
                    "Storage",
                    "Auto-start recording skipped because storage tier is not Green.",
                    guardCheck.Message,
                    liveRoomId: liveRoom.Id,
                    cancellationToken: cancellationToken);
                return;
            }

            var activeSessionId = await dbContext.RecordSessions
                .Where(
                item => item.LiveRoomId == liveRoom.Id &&
                        (item.Status == RecordSessionStatus.Pending ||
                         item.Status == RecordSessionStatus.Starting ||
                         item.Status == RecordSessionStatus.Running ||
                         item.Status == RecordSessionStatus.Stopping))
                .OrderByDescending(static item => item.CreatedAt)
                .Select(static item => (Guid?)item.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (activeSessionId.HasValue)
            {
                var decisionChanged = await UpdateAutoStartDecisionIfChangedAsync(
                    dbContext,
                    liveRoom,
                    AutoStartDecisionCodes.SkippedActiveSession,
                    "Auto-start skipped because an active recording session already exists.",
                    $"activeSessionId={activeSessionId.Value}",
                    cancellationToken);
                if (decisionChanged)
                {
                    await logService.WriteAsync(
                        SystemLogLevel.Info,
                        "Scheduler",
                        "Auto-start skipped because an active recording session already exists.",
                        $"activeSessionId={activeSessionId.Value}",
                        liveRoomId: liveRoom.Id,
                        recordSessionId: activeSessionId.Value,
                        cancellationToken: cancellationToken);
                }

                return;
            }

            _logger.LogInformation("Auto-start recording for live room {RoomId}", liveRoom.RoomId);
            await logService.WriteAsync(
                SystemLogLevel.Info,
                "Scheduler",
                "Live detected by background poller. Auto-starting recording task.",
                liveRoomId: liveRoom.Id,
                cancellationToken: cancellationToken);

            await recordService.StartAsync(
                new StartRecordTaskRequest
                {
                    LiveRoomId = liveRoom.Id
                },
                trackAutoStartDecision: true,
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Polling room {RoomId} failed", liveRoom.RoomId);

            var isTransient = IsTransientPollingException(ex, cancellationToken);
            if (isTransient)
            {
                nextDueAt = DateTimeOffset.UtcNow.Add(TransientRetryDelay);
            }

            await UpdateAutoStartDecisionAsync(
                dbContext,
                liveRoom,
                isTransient ? AutoStartDecisionCodes.PollFailedTransient : AutoStartDecisionCodes.PollFailed,
                isTransient
                    ? "Auto-start is pending because live status polling failed temporarily."
                    : "Auto-start failed because live status polling failed.",
                BuildPollingFailureDetail(ex),
                cancellationToken);

            await logService.WriteAsync(
                isTransient ? SystemLogLevel.Warning : SystemLogLevel.Error,
                "Scheduler",
                isTransient
                    ? "Transient background polling failure. The room will be retried on the next cycle."
                    : "Background polling failed for a live room.",
                ex.ToString(),
                liveRoomId: liveRoom.Id,
                cancellationToken: cancellationToken);

            if (!isTransient && ShouldSendExceptionEmail(BuildExceptionEmailKey("live-room-poll", ex, liveRoom.Id)))
            {
                await emailNotificationService.SendExceptionAsync(
                    "Scheduler",
                    "Background polling failed for a live room.",
                    ex.ToString(),
                    liveRoom,
                    cancellationToken: cancellationToken);
                await webhookNotificationService.SendExceptionAsync(
                    "Scheduler",
                    "Background polling failed for a live room.",
                    ex.ToString(),
                    liveRoom,
                    cancellationToken: cancellationToken);
            }
        }
        finally
        {
            _nextPollDueAt[liveRoomId] = nextDueAt;
        }
    }

    private static async Task CompleteActiveSessionsForOfflineRoomAsync(
        LiveRecorderDbContext dbContext,
        IFfmpegService ffmpegService,
        ISystemLogService logService,
        Guid liveRoomId,
        CancellationToken cancellationToken)
    {
        var activeSessions = await dbContext.RecordSessions
            .Where(item => item.LiveRoomId == liveRoomId &&
                           (item.Status == RecordSessionStatus.Pending ||
                            item.Status == RecordSessionStatus.Starting ||
                            item.Status == RecordSessionStatus.Running ||
                            item.Status == RecordSessionStatus.Stopping))
            .ToListAsync(cancellationToken);

        activeSessions = activeSessions
            .OrderBy(item => item.CreatedAt)
            .ToList();

        foreach (var activeSession in activeSessions)
        {
            if (ffmpegService.IsRunning(activeSession.Id))
            {
                var stopped = await ffmpegService.StopAndWaitAsync(
                    activeSession.Id,
                    markAsCompletedOnExit: true,
                    OfflineGracefulStopTimeout,
                    cancellationToken);

                if (!stopped)
                {
                    await logService.WriteAsync(
                        SystemLogLevel.Warning,
                        "Scheduler",
                        "Live room is offline, but the recorder did not stop gracefully in time. Force killing the ffmpeg process.",
                        liveRoomId: liveRoomId,
                        recordSessionId: activeSession.Id,
                        cancellationToken: cancellationToken);

                    var killed = await ffmpegService.KillAndWaitAsync(
                        activeSession.Id,
                        OfflineForcedStopTimeout,
                        cancellationToken);
                    if (!killed)
                    {
                        await logService.WriteAsync(
                            SystemLogLevel.Error,
                            "Scheduler",
                            "Live room is offline, but the active recording session is still shutting down.",
                            liveRoomId: liveRoomId,
                            recordSessionId: activeSession.Id,
                            cancellationToken: cancellationToken);
                        continue;
                    }
                }

                await ffmpegService.TryReconcileInactiveSessionAsync(activeSession.Id, cancellationToken);
                await logService.WriteAsync(
                    SystemLogLevel.Info,
                    "Scheduler",
                    "Live room is offline. Completing the active recording session.",
                    liveRoomId: liveRoomId,
                    recordSessionId: activeSession.Id,
                    cancellationToken: cancellationToken);
                continue;
            }

            if (await ffmpegService.TryReconcileInactiveSessionAsync(activeSession.Id, cancellationToken))
            {
                await logService.WriteAsync(
                    SystemLogLevel.Warning,
                    "Scheduler",
                    "Recovered a stale active recording session after the room was detected offline.",
                    liveRoomId: liveRoomId,
                    recordSessionId: activeSession.Id,
                    cancellationToken: cancellationToken);
            }
        }
    }

    private static async Task PauseActiveSessionsForLowStorageAsync(
        LiveRecorderDbContext dbContext,
        IFfmpegService ffmpegService,
        ISystemLogService logService,
        IEmailNotificationService emailNotificationService,
        IWebhookNotificationService webhookNotificationService,
        Domain.Entities.LiveRoom liveRoom,
        Guid liveRoomId,
        string detail,
        CancellationToken cancellationToken)
    {
        var activeSessions = await dbContext.RecordSessions
            .Where(item => item.LiveRoomId == liveRoomId &&
                           (item.Status == RecordSessionStatus.Pending ||
                            item.Status == RecordSessionStatus.Starting ||
                            item.Status == RecordSessionStatus.Running ||
                            item.Status == RecordSessionStatus.Stopping))
            .ToListAsync(cancellationToken);

        var affectedSessionCount = 0;
        var forcedStopCount = 0;

        foreach (var activeSession in activeSessions.OrderBy(static item => item.CreatedAt))
        {
            affectedSessionCount++;

            await logService.WriteAsync(
                SystemLogLevel.Warning,
                "Storage",
                "Storage is below threshold. Pausing active recording session.",
                detail,
                liveRoomId: liveRoomId,
                recordSessionId: activeSession.Id,
                cancellationToken: cancellationToken);

            if (ffmpegService.IsRunning(activeSession.Id))
            {
                var stopped = await ffmpegService.StopAndWaitAsync(
                    activeSession.Id,
                    markAsCompletedOnExit: false,
                    OfflineGracefulStopTimeout,
                    cancellationToken);
                if (!stopped)
                {
                    await logService.WriteAsync(
                        SystemLogLevel.Warning,
                        "Storage",
                        "Recorder did not stop gracefully after low storage pause. Force killing the ffmpeg process.",
                        detail,
                        liveRoomId,
                        activeSession.Id,
                        cancellationToken: cancellationToken);
                    forcedStopCount++;
                    await ffmpegService.KillAndWaitAsync(activeSession.Id, OfflineForcedStopTimeout, cancellationToken);
                }
            }

            await ffmpegService.TryReconcileInactiveSessionAsync(activeSession.Id, cancellationToken);
        }

        if (affectedSessionCount <= 0)
        {
            return;
        }

        var notificationDetail = BuildLowStorageNotificationDetail(liveRoom, affectedSessionCount, forcedStopCount, detail);
        await emailNotificationService.SendExceptionAsync(
            "StorageGuard",
            "Low storage paused active recording sessions.",
            notificationDetail,
            liveRoom,
            cancellationToken: cancellationToken);
        await webhookNotificationService.SendExceptionAsync(
            "StorageGuard",
            "Low storage paused active recording sessions.",
            notificationDetail,
            liveRoom,
            cancellationToken: cancellationToken);
    }

    private static async Task<IReadOnlyList<Guid>> ReconcileStaleActiveSessionsAsync(
        LiveRecorderDbContext dbContext,
        IFfmpegService ffmpegService,
        Guid liveRoomId,
        CancellationToken cancellationToken)
    {
        var activeSessionIds = await dbContext.RecordSessions
            .Where(item => item.LiveRoomId == liveRoomId &&
                           (item.Status == RecordSessionStatus.Pending ||
                            item.Status == RecordSessionStatus.Starting ||
                            item.Status == RecordSessionStatus.Running ||
                            item.Status == RecordSessionStatus.Stopping))
            .ToListAsync(cancellationToken);

        var orderedActiveSessionIds = activeSessionIds
            .OrderBy(item => item.CreatedAt)
            .Select(item => item.Id)
            .ToList();

        if (orderedActiveSessionIds.Count == 0)
        {
            return [];
        }

        var reconciledSessionIds = new List<Guid>();
        foreach (var activeSessionId in orderedActiveSessionIds)
        {
            if (await ffmpegService.TryReconcileInactiveSessionAsync(activeSessionId, cancellationToken))
            {
                reconciledSessionIds.Add(activeSessionId);
            }
        }

        return reconciledSessionIds;
    }

    private static bool IsTransientPollingException(Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (exception is HttpRequestException or IOException or TimeoutException)
        {
            return true;
        }

        if (exception is DbUpdateException dbUpdateException &&
            IsTransientDatabaseException(dbUpdateException))
        {
            return true;
        }

        if (exception is NpgsqlException npgsqlException &&
            npgsqlException.IsTransient)
        {
            return true;
        }

        return exception.InnerException is not null &&
               IsTransientPollingException(exception.InnerException, cancellationToken);
    }

    private static string BuildLowStorageNotificationDetail(
        Domain.Entities.LiveRoom liveRoom,
        int affectedSessionCount,
        int forcedStopCount,
        string storageDetail)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"Platform: {liveRoom.Platform}");
        builder.AppendLine($"Room ID: {liveRoom.RoomId}");

        if (!string.IsNullOrWhiteSpace(liveRoom.AnchorName))
        {
            builder.AppendLine($"Anchor: {liveRoom.AnchorName}");
        }

        if (!string.IsNullOrWhiteSpace(liveRoom.Title))
        {
            builder.AppendLine($"Title: {liveRoom.Title}");
        }

        builder.AppendLine($"Affected sessions: {affectedSessionCount}");
        builder.AppendLine($"Forced stop attempts: {forcedStopCount}");

        if (!string.IsNullOrWhiteSpace(storageDetail))
        {
            builder.AppendLine();
            builder.AppendLine("Storage detail:");
            builder.AppendLine(storageDetail);
        }

        return builder.ToString().Trim();
    }

    private static string BuildPollingFailureDetail(Exception exception)
    {
        var root = exception.GetBaseException();
        return Truncate($"{root.GetType().Name}: {root.Message}", 2048) ?? exception.GetType().Name;
    }

    private bool ShouldSendExceptionEmail(string key)
    {
        var now = DateTimeOffset.UtcNow;
        if (_exceptionEmailSentAt.Count > 256)
        {
            foreach (var entry in _exceptionEmailSentAt)
            {
                if (now - entry.Value >= ExceptionEmailCooldown)
                {
                    _exceptionEmailSentAt.TryRemove(entry.Key, out _);
                }
            }
        }

        while (true)
        {
            if (_exceptionEmailSentAt.TryGetValue(key, out var lastSentAt))
            {
                if (now - lastSentAt < ExceptionEmailCooldown)
                {
                    _logger.LogWarning(
                        "Suppressed repeated scheduler exception email. Key={Key}; CooldownMinutes={CooldownMinutes}",
                        key,
                        ExceptionEmailCooldown.TotalMinutes);
                    return false;
                }

                if (_exceptionEmailSentAt.TryUpdate(key, now, lastSentAt))
                {
                    return true;
                }

                continue;
            }

            if (_exceptionEmailSentAt.TryAdd(key, now))
            {
                return true;
            }
        }
    }

    private static string BuildExceptionEmailKey(string scope, Exception exception, Guid? liveRoomId = null)
    {
        if (IsDatabaseStorageFullException(exception))
        {
            return $"{scope}:database-storage-full";
        }

        var root = exception.GetBaseException();
        var message = root.Message.Length > 160 ? root.Message[..160] : root.Message;
        return $"{scope}:{liveRoomId?.ToString() ?? "global"}:{root.GetType().FullName}:{message}";
    }

    private static bool IsDatabaseStorageFullException(Exception exception)
    {
        if (exception is PostgresException postgresException &&
            postgresException.SqlState == PostgresErrorCodes.DiskFull)
        {
            return true;
        }

        if (exception is IOException ioException &&
            ioException.Message.Contains("no space left on device", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return exception.InnerException is not null && IsDatabaseStorageFullException(exception.InnerException);
    }

    private static async Task UpdateAutoStartDecisionAsync(
        LiveRecorderDbContext dbContext,
        Domain.Entities.LiveRoom liveRoom,
        string code,
        string summary,
        string? detail,
        CancellationToken cancellationToken)
    {
        liveRoom.SetLastAutoStartDecision(
            Truncate(code, 64),
            Truncate(summary, 256),
            Truncate(detail, 2048),
            DateTimeOffset.UtcNow);
        await SaveChangesWithRetryAsync(dbContext, cancellationToken);
    }

    private static async Task<bool> UpdateAutoStartDecisionIfChangedAsync(
        LiveRecorderDbContext dbContext,
        Domain.Entities.LiveRoom liveRoom,
        string code,
        string summary,
        string? detail,
        CancellationToken cancellationToken)
    {
        var normalizedCode = Truncate(code, 64);
        var normalizedSummary = Truncate(summary, 256);
        var normalizedDetail = Truncate(detail, 2048);
        if (!HasAutoStartDecisionChanged(liveRoom, normalizedCode, normalizedSummary, normalizedDetail))
        {
            return false;
        }

        liveRoom.SetLastAutoStartDecision(
            normalizedCode,
            normalizedSummary,
            normalizedDetail,
            DateTimeOffset.UtcNow);
        await SaveChangesWithRetryAsync(dbContext, cancellationToken);
        return true;
    }

    internal static bool HasAutoStartDecisionChanged(
        Domain.Entities.LiveRoom liveRoom,
        string? code,
        string? summary,
        string? detail) =>
        !string.Equals(liveRoom.LastAutoStartDecisionCode, code, StringComparison.Ordinal) ||
        !string.Equals(liveRoom.LastAutoStartDecisionSummary, summary, StringComparison.Ordinal) ||
        !string.Equals(liveRoom.LastAutoStartDecisionDetail, detail, StringComparison.Ordinal);

    private static async Task SaveChangesWithRetryAsync(LiveRecorderDbContext dbContext, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (Exception ex) when (attempt < 5 && IsTransientDatabaseException(ex))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(300 * Math.Pow(2, attempt - 1)), cancellationToken);
            }
        }
    }

    private static bool IsTransientDatabaseException(Exception exception)
    {
        if (exception is DbUpdateException dbUpdateException)
        {
            return dbUpdateException.InnerException is not null &&
                   IsTransientDatabaseException(dbUpdateException.InnerException);
        }

        if (exception is NpgsqlException npgsqlException && npgsqlException.IsTransient)
        {
            return true;
        }

        if (exception is TimeoutException or IOException)
        {
            return true;
        }

        if (exception is InvalidOperationException invalidOperationException &&
            invalidOperationException.Message.Contains("transient failure", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return exception.InnerException is not null &&
               IsTransientDatabaseException(exception.InnerException);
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

    private sealed record PollCandidate(
        Guid LiveRoomId,
        DateTimeOffset DueAt,
        bool IsPriority,
        DateTimeOffset UpdatedAt,
        int IntervalSeconds);
}
