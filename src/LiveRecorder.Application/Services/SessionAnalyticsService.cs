using System.Globalization;
using System.Xml;
using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Models.Reports;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Services;

public sealed class SessionAnalyticsService
{
    private static readonly TimeSpan TimelineLeadTime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan TimelineTailTime = TimeSpan.FromMinutes(10);

    private readonly IRecordSessionRepository _recordSessionRepository;
    private readonly ISystemLogRepository _systemLogRepository;

    public SessionAnalyticsService(
        IRecordSessionRepository recordSessionRepository,
        ISystemLogRepository systemLogRepository)
    {
        _recordSessionRepository = recordSessionRepository;
        _systemLogRepository = systemLogRepository;
    }

    public async Task<DailyReviewReportDto> GetDailyReviewAsync(
        DateOnly localDate,
        int utcOffsetMinutes,
        CancellationToken cancellationToken = default)
    {
        var normalizedOffsetMinutes = Math.Clamp(utcOffsetMinutes, -840, 840);
        var (windowStartUtc, windowEndUtc) = GetUtcWindow(localDate, normalizedOffsetMinutes);
        var sessions = await _recordSessionRepository.ListOverlappingWindowAsync(
            windowStartUtc,
            windowEndUtc,
            cancellationToken);
        var allLogs = await _systemLogRepository.ListByWindowAsync(
            fromUtc: windowStartUtc,
            toUtcExclusive: windowEndUtc,
            limit: 100000,
            cancellationToken: cancellationToken);

        var taskToSessionId = new Dictionary<Guid, Guid>();
        var sessionById = new Dictionary<Guid, RecordSession>();
        var overlappingSessionIds = new HashSet<Guid>();
        var sessionSnapshots = new List<DailySessionSnapshot>();
        var moments = new List<DailyReviewMomentDto>();

        foreach (var session in sessions)
        {
            sessionById[session.Id] = session;
            foreach (var task in session.RecordTasks)
            {
                taskToSessionId[task.Id] = session.Id;
            }

            var sessionStart = GetSessionStart(session);
            var sessionEnd = GetSessionEnd(session);
            if (!OverlapsWindow(sessionStart, sessionEnd, windowStartUtc, windowEndUtc))
            {
                continue;
            }

            overlappingSessionIds.Add(session.Id);
            var overlappingTasks = session.RecordTasks
                .Where(static task => !task.IsHiddenArtifactSource)
                .Where(task => OverlapsWindow(
                    GetTaskStart(task),
                    GetTaskEnd(task, sessionEnd),
                    windowStartUtc,
                    windowEndUtc))
                .OrderBy(task => task.SegmentIndex)
                .ThenBy(task => task.CreatedAt)
                .ToArray();

            var danmakuCount = 0;
            foreach (var task in overlappingTasks)
            {
                var taskBuckets = ReadDanmakuBuckets(
                    task,
                    GetTaskStart(task),
                    windowStartUtc,
                    windowEndUtc);
                if (taskBuckets.Count > 0)
                {
                    danmakuCount += taskBuckets.Sum(static bucket => bucket.MessageCount);
                    moments.AddRange(taskBuckets.Select(bucket => new DailyReviewMomentDto
                    {
                        LiveRoomId = session.LiveRoomId,
                        RecordSessionId = session.Id,
                        RecordTaskId = task.Id,
                        SegmentIndex = task.SegmentIndex,
                        PlatformName = ResolvePlatformName(session),
                        RoomId = ResolveRoomId(session),
                        LiveRoomTitle = ResolveLiveRoomTitle(session),
                        AnchorName = session.LiveRoom?.AnchorName,
                        BucketStartedAt = bucket.BucketStartedAt,
                        BucketEndedAt = bucket.BucketStartedAt.AddMinutes(1),
                        DanmakuCount = bucket.MessageCount
                    }));
                    continue;
                }

                var rawDanmakuCount = task.Result?.DanmakuMessageCount ?? 0;
                if (rawDanmakuCount > 0 &&
                    IsFullyInsideWindow(GetTaskStart(task), GetTaskEnd(task, sessionEnd), windowStartUtc, windowEndUtc))
                {
                    danmakuCount += rawDanmakuCount;
                }
            }

            sessionSnapshots.Add(new DailySessionSnapshot(
                Session: session,
                DurationSeconds: CalculateOverlapSeconds(sessionStart, sessionEnd, windowStartUtc, windowEndUtc),
                SegmentCount: overlappingTasks.Length,
                DanmakuCount: danmakuCount));
        }

        var logsInWindow = allLogs
            .Where(log => log.CreatedAt >= windowStartUtc && log.CreatedAt < windowEndUtc)
            .ToArray();
        var warningCountsBySessionId = new Dictionary<Guid, int>();
        var errorCountsBySessionId = new Dictionary<Guid, int>();
        var warningCountsByRoomId = new Dictionary<Guid, int>();
        var errorCountsByRoomId = new Dictionary<Guid, int>();

        foreach (var log in logsInWindow)
        {
            var resolvedSessionId = ResolveSessionId(log, taskToSessionId);
            if (resolvedSessionId.HasValue && overlappingSessionIds.Contains(resolvedSessionId.Value))
            {
                if (log.Level == SystemLogLevel.Warning)
                {
                    Increment(warningCountsBySessionId, resolvedSessionId.Value);
                }
                else if (log.Level == SystemLogLevel.Error)
                {
                    Increment(errorCountsBySessionId, resolvedSessionId.Value);
                }
            }

            var resolvedRoomId = ResolveLiveRoomId(log, resolvedSessionId, sessionById);
            if (!resolvedRoomId.HasValue)
            {
                continue;
            }

            if (log.Level == SystemLogLevel.Warning)
            {
                Increment(warningCountsByRoomId, resolvedRoomId.Value);
            }
            else if (log.Level == SystemLogLevel.Error)
            {
                Increment(errorCountsByRoomId, resolvedRoomId.Value);
            }
        }

        var rooms = sessionSnapshots
            .GroupBy(snapshot => snapshot.Session.LiveRoomId)
            .Select(group =>
            {
                var representative = group
                    .OrderByDescending(static item => item.Session.StartedAt ?? item.Session.CreatedAt)
                    .First();
                return new DailyReviewRoomDto
                {
                    LiveRoomId = group.Key,
                    PlatformName = ResolvePlatformName(representative.Session),
                    RoomId = ResolveRoomId(representative.Session),
                    Title = representative.Session.LiveRoom?.Title,
                    AnchorName = representative.Session.LiveRoom?.AnchorName,
                    SessionCount = group.Count(),
                    SegmentCount = group.Sum(static item => item.SegmentCount),
                    TotalDurationSeconds = group.Sum(static item => item.DurationSeconds),
                    WarningCount = warningCountsByRoomId.GetValueOrDefault(group.Key),
                    ErrorCount = errorCountsByRoomId.GetValueOrDefault(group.Key),
                    DanmakuCount = group.Sum(static item => item.DanmakuCount)
                };
            })
            .OrderByDescending(static item => item.TotalDurationSeconds)
            .ThenByDescending(static item => item.DanmakuCount)
            .ToList();

        var highlights = BuildHighlights(sessionSnapshots, warningCountsBySessionId, errorCountsBySessionId);
        var totalWarningCount = logsInWindow.Count(static log => log.Level == SystemLogLevel.Warning);
        var totalErrorCount = logsInWindow.Count(static log => log.Level == SystemLogLevel.Error);

        return new DailyReviewReportDto
        {
            Date = localDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            UtcOffsetMinutes = normalizedOffsetMinutes,
            WindowStartUtc = windowStartUtc,
            WindowEndUtc = windowEndUtc,
            Summary = new DailyReviewSummaryDto
            {
                ActiveLiveRoomCount = rooms.Count,
                SessionCount = sessionSnapshots.Count,
                SegmentCount = sessionSnapshots.Sum(static item => item.SegmentCount),
                TotalDurationSeconds = sessionSnapshots.Sum(static item => item.DurationSeconds),
                WarningCount = totalWarningCount,
                ErrorCount = totalErrorCount,
                TotalDanmakuCount = sessionSnapshots.Sum(static item => item.DanmakuCount)
            },
            Rooms = rooms,
            Highlights = highlights,
            Moments = moments
                .OrderByDescending(static item => item.DanmakuCount)
                .ThenBy(static item => item.BucketStartedAt)
                .Take(12)
                .ToList()
        };
    }

    public async Task<IReadOnlyList<SystemLogEntry>> ListRelatedLogsAsync(
        RecordSession session,
        CancellationToken cancellationToken = default)
    {
        var taskIds = session.RecordTasks
            .Select(static item => item.Id)
            .Distinct()
            .ToArray();

        var bySession = await _systemLogRepository.ListByRecordSessionIdsAsync([session.Id], cancellationToken);
        var byTask = await _systemLogRepository.ListByRecordTaskIdsAsync(taskIds, cancellationToken);

        return bySession
            .Concat(byTask)
            .GroupBy(static item => item.Id)
            .Select(static group => group.First())
            .OrderByDescending(static item => item.CreatedAt)
            .ToArray();
    }

    public async Task<RecordSessionTimelineDto> BuildTimelineAsync(
        RecordSession session,
        IReadOnlyList<SystemLogEntry> relatedLogs,
        CancellationToken cancellationToken = default)
    {
        var anchorAt = GetSessionStart(session);
        var sessionEnd = GetSessionEnd(session);
        var segmentSnapshots = session.RecordTasks
            .OrderBy(static item => item.SegmentIndex)
            .ThenBy(static item => item.CreatedAt)
            .Select(task =>
            {
                var startedAt = GetTaskStart(task);
                var endedAt = GetTaskEnd(task, sessionEnd);
                return new SegmentSnapshot(
                    Task: task,
                    StartedAt: startedAt,
                    EndedAt: endedAt);
            })
            .ToList();

        var heatBuckets = segmentSnapshots
            .SelectMany(snapshot => ReadDanmakuBuckets(snapshot.Task, snapshot.StartedAt, null, null)
                .Select(bucket => new RecordSessionHeatBucketDto
                {
                    RecordTaskId = snapshot.Task.Id,
                    SegmentIndex = snapshot.Task.SegmentIndex,
                    BucketStartedAt = bucket.BucketStartedAt,
                    OffsetSeconds = 0,
                    DurationSeconds = 60,
                    MessageCount = bucket.MessageCount
                }))
            .OrderBy(static item => item.BucketStartedAt)
            .ToList();

        var allLogs = await _systemLogRepository.ListByWindowAsync(
            fromUtc: anchorAt - TimelineLeadTime,
            toUtcExclusive: sessionEnd + TimelineTailTime + TimeSpan.FromTicks(1),
            liveRoomId: session.LiveRoomId,
            limit: 20000,
            cancellationToken: cancellationToken);
        var supplementalLiveRoomLogs = allLogs
            .Where(log =>
                log.LiveRoomId == session.LiveRoomId &&
                log.CreatedAt >= anchorAt - TimelineLeadTime &&
                log.CreatedAt <= sessionEnd + TimelineTailTime &&
                IsRelevantLiveRoomTimelineLog(log))
            .Where(log => relatedLogs.All(existing => existing.Id != log.Id))
            .ToArray();

        var combinedLogs = relatedLogs
            .Concat(supplementalLiveRoomLogs)
            .GroupBy(static item => item.Id)
            .Select(static group => group.First())
            .OrderBy(static item => item.CreatedAt)
            .ToArray();

        var maxEventTime = combinedLogs.Length == 0
            ? sessionEnd
            : combinedLogs.Max(static item => item.CreatedAt);
        var maxSegmentTime = segmentSnapshots.Count == 0
            ? sessionEnd
            : segmentSnapshots.Max(static item => item.EndedAt);
        var maxHeatTime = heatBuckets.Count == 0
            ? sessionEnd
            : heatBuckets.Max(static item => item.BucketStartedAt.AddMinutes(1));
        var timelineEnd = new[]
        {
            sessionEnd,
            maxEventTime,
            maxSegmentTime,
            maxHeatTime
        }.Max();
        if (timelineEnd <= anchorAt)
        {
            timelineEnd = anchorAt.AddMinutes(1);
        }

        var totalDurationSeconds = Math.Max(60, (timelineEnd - anchorAt).TotalSeconds);
        var segments = segmentSnapshots
            .Select(snapshot => new RecordSessionTimelineSegmentDto
            {
                RecordTaskId = snapshot.Task.Id,
                SegmentIndex = snapshot.Task.SegmentIndex,
                Status = snapshot.Task.Status,
                StartedAt = snapshot.StartedAt,
                EndedAt = snapshot.EndedAt,
                OffsetSeconds = CalculateOffsetSeconds(snapshot.StartedAt, anchorAt),
                DurationSeconds = Math.Max(1, (snapshot.EndedAt - snapshot.StartedAt).TotalSeconds),
                Label = Path.GetFileName(snapshot.Task.Result?.FilePath ?? snapshot.Task.OutputFilePath ?? string.Empty),
                Detail = snapshot.Task.ErrorMessage ?? snapshot.Task.PostProcessDetail()
            })
            .ToList();

        for (var i = 0; i < heatBuckets.Count; i++)
        {
            heatBuckets[i] = new RecordSessionHeatBucketDto
            {
                RecordTaskId = heatBuckets[i].RecordTaskId,
                SegmentIndex = heatBuckets[i].SegmentIndex,
                BucketStartedAt = heatBuckets[i].BucketStartedAt,
                OffsetSeconds = CalculateOffsetSeconds(heatBuckets[i].BucketStartedAt, anchorAt),
                DurationSeconds = heatBuckets[i].DurationSeconds,
                MessageCount = heatBuckets[i].MessageCount
            };
        }

        var events = new List<RecordSessionTimelineEventDto>();
        events.Add(new RecordSessionTimelineEventDto
        {
            Id = $"session-created-{session.Id}",
            Layer = TimelineLayers.Session,
            Title = "Session created",
            Detail = ResolveLiveRoomTitle(session),
            OccurredAt = session.CreatedAt,
            OffsetSeconds = CalculateOffsetSeconds(session.CreatedAt, anchorAt)
        });

        if (session.StartedAt.HasValue)
        {
            events.Add(new RecordSessionTimelineEventDto
            {
                Id = $"session-started-{session.Id}",
                Layer = TimelineLayers.Session,
                Title = "Recording started",
                Detail = session.StreamUrl,
                OccurredAt = session.StartedAt.Value,
                OffsetSeconds = CalculateOffsetSeconds(session.StartedAt.Value, anchorAt)
            });
        }

        if (session.EndedAt.HasValue)
        {
            events.Add(new RecordSessionTimelineEventDto
            {
                Id = $"session-ended-{session.Id}",
                Layer = TimelineLayers.Session,
                Title = $"Session {session.Status}",
                Detail = session.ErrorMessage,
                OccurredAt = session.EndedAt.Value,
                OffsetSeconds = CalculateOffsetSeconds(session.EndedAt.Value, anchorAt)
            });
        }

        foreach (var log in combinedLogs)
        {
            var layer = ClassifyTimelineLayer(log);
            if (layer is null)
            {
                continue;
            }

            var relatedTask = log.RecordTaskId.HasValue
                ? session.RecordTasks.FirstOrDefault(task => task.Id == log.RecordTaskId.Value)
                : null;
            events.Add(new RecordSessionTimelineEventDto
            {
                Id = $"log-{log.Id}",
                Layer = layer,
                Title = log.Message,
                Detail = log.Detail,
                RecordTaskId = relatedTask?.Id,
                SegmentIndex = relatedTask?.SegmentIndex,
                Level = log.Level,
                OccurredAt = log.CreatedAt,
                OffsetSeconds = CalculateOffsetSeconds(log.CreatedAt, anchorAt)
            });
        }

        return new RecordSessionTimelineDto
        {
            AnchorAt = anchorAt,
            TotalDurationSeconds = totalDurationSeconds,
            Segments = segments,
            Events = events
                .OrderBy(static item => item.OccurredAt)
                .ThenBy(static item => item.Layer)
                .ToList(),
            HeatBuckets = heatBuckets
        };
    }

    private static IReadOnlyList<DailyReviewSessionHighlightDto> BuildHighlights(
        IReadOnlyList<DailySessionSnapshot> snapshots,
        IReadOnlyDictionary<Guid, int> warningCountsBySessionId,
        IReadOnlyDictionary<Guid, int> errorCountsBySessionId)
    {
        if (snapshots.Count == 0)
        {
            return [];
        }

        var longest = snapshots
            .OrderByDescending(static item => item.DurationSeconds)
            .ThenByDescending(static item => item.SegmentCount)
            .First();
        var mostDanmaku = snapshots
            .OrderByDescending(static item => item.DanmakuCount)
            .ThenByDescending(static item => item.DurationSeconds)
            .First();
        var mostExceptional = snapshots
            .OrderByDescending(item => item.Session.Status == RecordSessionStatus.Failed)
            .ThenByDescending(item => errorCountsBySessionId.GetValueOrDefault(item.Session.Id))
            .ThenByDescending(item => warningCountsBySessionId.GetValueOrDefault(item.Session.Id))
            .ThenByDescending(static item => item.DurationSeconds)
            .First();

        return
        [
            CreateHighlight(
                "longest_session",
                "Longest session",
                longest,
                warningCountsBySessionId.GetValueOrDefault(longest.Session.Id),
                errorCountsBySessionId.GetValueOrDefault(longest.Session.Id),
                $"Recorded {longest.DurationSeconds:F0}s across {longest.SegmentCount} segment(s)."),
            CreateHighlight(
                "most_danmaku",
                "Most danmaku",
                mostDanmaku,
                warningCountsBySessionId.GetValueOrDefault(mostDanmaku.Session.Id),
                errorCountsBySessionId.GetValueOrDefault(mostDanmaku.Session.Id),
                $"Captured {mostDanmaku.DanmakuCount} danmaku event(s)."),
            CreateHighlight(
                "exceptional_session",
                "Most exceptions",
                mostExceptional,
                warningCountsBySessionId.GetValueOrDefault(mostExceptional.Session.Id),
                errorCountsBySessionId.GetValueOrDefault(mostExceptional.Session.Id),
                errorCountsBySessionId.GetValueOrDefault(mostExceptional.Session.Id) > 0 ||
                warningCountsBySessionId.GetValueOrDefault(mostExceptional.Session.Id) > 0
                    ? $"Warnings={warningCountsBySessionId.GetValueOrDefault(mostExceptional.Session.Id)}, Errors={errorCountsBySessionId.GetValueOrDefault(mostExceptional.Session.Id)}"
                    : "No warnings or errors were recorded for this session.")
        ];
    }

    private static DailyReviewSessionHighlightDto CreateHighlight(
        string key,
        string label,
        DailySessionSnapshot snapshot,
        int warningCount,
        int errorCount,
        string summary) =>
        new()
        {
            Key = key,
            Label = label,
            RecordSessionId = snapshot.Session.Id,
            LiveRoomId = snapshot.Session.LiveRoomId,
            PlatformName = ResolvePlatformName(snapshot.Session),
            RoomId = ResolveRoomId(snapshot.Session),
            LiveRoomTitle = ResolveLiveRoomTitle(snapshot.Session),
            AnchorName = snapshot.Session.LiveRoom?.AnchorName,
            Status = snapshot.Session.Status,
            SegmentCount = snapshot.SegmentCount,
            DurationSeconds = snapshot.DurationSeconds,
            DanmakuCount = snapshot.DanmakuCount,
            WarningCount = warningCount,
            ErrorCount = errorCount,
            StartedAt = snapshot.Session.StartedAt,
            EndedAt = snapshot.Session.EndedAt,
            Summary = summary
        };

    private static (DateTimeOffset WindowStartUtc, DateTimeOffset WindowEndUtc) GetUtcWindow(
        DateOnly localDate,
        int utcOffsetMinutes)
    {
        var offset = TimeSpan.FromMinutes(utcOffsetMinutes);
        var localStart = new DateTimeOffset(localDate.ToDateTime(TimeOnly.MinValue), offset);
        return (localStart.ToUniversalTime(), localStart.AddDays(1).ToUniversalTime());
    }

    private static bool OverlapsWindow(
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc) =>
        startedAt < windowEndUtc && endedAt > windowStartUtc;

    private static bool IsFullyInsideWindow(
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc) =>
        startedAt >= windowStartUtc && endedAt <= windowEndUtc;

    private static double CalculateOverlapSeconds(
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc)
    {
        var overlapStart = startedAt > windowStartUtc ? startedAt : windowStartUtc;
        var overlapEnd = endedAt < windowEndUtc ? endedAt : windowEndUtc;
        return overlapEnd <= overlapStart ? 0 : (overlapEnd - overlapStart).TotalSeconds;
    }

    private static Guid? ResolveSessionId(
        SystemLogEntry log,
        IReadOnlyDictionary<Guid, Guid> taskToSessionId)
    {
        if (log.RecordSessionId.HasValue)
        {
            return log.RecordSessionId.Value;
        }

        if (log.RecordTaskId.HasValue && taskToSessionId.TryGetValue(log.RecordTaskId.Value, out var sessionId))
        {
            return sessionId;
        }

        return null;
    }

    private static Guid? ResolveLiveRoomId(
        SystemLogEntry log,
        Guid? resolvedSessionId,
        IReadOnlyDictionary<Guid, RecordSession> sessionById)
    {
        if (log.LiveRoomId.HasValue)
        {
            return log.LiveRoomId.Value;
        }

        if (resolvedSessionId.HasValue && sessionById.TryGetValue(resolvedSessionId.Value, out var session))
        {
            return session.LiveRoomId;
        }

        return null;
    }

    private static void Increment(IDictionary<Guid, int> lookup, Guid key)
    {
        if (!lookup.TryAdd(key, 1))
        {
            lookup[key]++;
        }
    }

    private static string ResolvePlatformName(RecordSession session) =>
        (session.LiveRoom?.Platform ?? LivePlatformType.Unknown).ToString();

    private static string ResolveRoomId(RecordSession session) =>
        session.LiveRoom?.RoomId ?? string.Empty;

    private static string ResolveLiveRoomTitle(RecordSession session) =>
        session.LiveRoom?.Title ??
        session.LiveRoom?.AnchorName ??
        session.LiveRoom?.RoomId ??
        "Unknown Room";

    private static DateTimeOffset GetSessionStart(RecordSession session) =>
        session.StartedAt ?? session.CreatedAt;

    private static DateTimeOffset GetSessionEnd(RecordSession session)
    {
        var effectiveEnd = session.EndedAt ?? DateTimeOffset.UtcNow;
        var startedAt = GetSessionStart(session);
        return effectiveEnd >= startedAt ? effectiveEnd : startedAt;
    }

    private static DateTimeOffset GetTaskStart(RecordTask task) =>
        task.StartedAt ?? task.CreatedAt;

    private static DateTimeOffset GetTaskEnd(RecordTask task, DateTimeOffset fallbackEnd)
    {
        var effectiveEnd = task.EndedAt ?? fallbackEnd;
        var startedAt = GetTaskStart(task);
        return effectiveEnd >= startedAt ? effectiveEnd : startedAt;
    }

    private static double CalculateOffsetSeconds(DateTimeOffset occurredAt, DateTimeOffset anchorAt) =>
        Math.Max(0, (occurredAt - anchorAt).TotalSeconds);

    private static string? ClassifyTimelineLayer(SystemLogEntry log)
    {
        if (string.Equals(log.Category, "Danmaku", StringComparison.OrdinalIgnoreCase))
        {
            return TimelineLayers.Danmaku;
        }

        if (string.Equals(log.Category, "Webhook", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(log.Category, "Script", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(log.Category, "ScriptTest", StringComparison.OrdinalIgnoreCase))
        {
            return TimelineLayers.Automation;
        }

        if (string.Equals(log.Category, "FFmpeg", StringComparison.OrdinalIgnoreCase) &&
            IsProcessingMessage(log.Message))
        {
            return TimelineLayers.Processing;
        }

        if (string.Equals(log.Category, "RecordSession", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(log.Category, "Scheduler", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(log.Category, "LiveRoom", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(log.Category, "FFmpeg", StringComparison.OrdinalIgnoreCase))
        {
            return TimelineLayers.Session;
        }

        return null;
    }

    private static bool IsRelevantLiveRoomTimelineLog(SystemLogEntry log)
    {
        if (string.Equals(log.Category, "Scheduler", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(log.Category, "LiveRoom", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static bool IsProcessingMessage(string message) =>
        message.Contains("finalization", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("transcode", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("seek index", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("post-process", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("rollover", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<DanmakuBucketSnapshot> ReadDanmakuBuckets(
        RecordTask task,
        DateTimeOffset taskStartedAt,
        DateTimeOffset? windowStartUtc,
        DateTimeOffset? windowEndUtc)
    {
        var danmakuPath = ResolveDanmakuPath(task);
        if (string.IsNullOrWhiteSpace(danmakuPath) || !File.Exists(danmakuPath))
        {
            return [];
        }

        var buckets = new Dictionary<DateTimeOffset, int>();

        try
        {
            var settings = new XmlReaderSettings
            {
                IgnoreComments = true,
                IgnoreWhitespace = true,
                DtdProcessing = DtdProcessing.Ignore
            };
            using var reader = XmlReader.Create(danmakuPath, settings);
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                double? offsetSeconds = null;
                if (string.Equals(reader.Name, "d", StringComparison.OrdinalIgnoreCase))
                {
                    var payload = reader.GetAttribute("p");
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        var firstPart = payload.Split(',').FirstOrDefault();
                        if (double.TryParse(firstPart, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedSeconds))
                        {
                            offsetSeconds = parsedSeconds;
                        }
                    }
                }
                else if (string.Equals(reader.Name, "event", StringComparison.OrdinalIgnoreCase))
                {
                    var payload = reader.GetAttribute("offset");
                    if (!string.IsNullOrWhiteSpace(payload) &&
                        double.TryParse(payload, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedSeconds))
                    {
                        offsetSeconds = parsedSeconds;
                    }
                }

                if (!offsetSeconds.HasValue)
                {
                    continue;
                }

                var occurredAt = taskStartedAt.AddSeconds(Math.Max(0, offsetSeconds.Value));
                if (windowStartUtc.HasValue && occurredAt < windowStartUtc.Value)
                {
                    continue;
                }

                if (windowEndUtc.HasValue && occurredAt >= windowEndUtc.Value)
                {
                    continue;
                }

                var bucketStartAt = TruncateToMinute(occurredAt);
                if (!buckets.TryAdd(bucketStartAt, 1))
                {
                    buckets[bucketStartAt]++;
                }
            }
        }
        catch
        {
            return [];
        }

        return buckets
            .OrderBy(static pair => pair.Key)
            .Select(static pair => new DanmakuBucketSnapshot(pair.Key, pair.Value))
            .ToArray();
    }

    private static DateTimeOffset TruncateToMinute(DateTimeOffset value)
    {
        var utcValue = value.ToUniversalTime();
        var truncatedUtc = new DateTime(
            utcValue.Year,
            utcValue.Month,
            utcValue.Day,
            utcValue.Hour,
            utcValue.Minute,
            0,
            DateTimeKind.Utc);
        return new DateTimeOffset(truncatedUtc);
    }

    private static string? ResolveDanmakuPath(RecordTask task)
    {
        if (!string.IsNullOrWhiteSpace(task.Result?.DanmakuFilePath))
        {
            return task.Result.DanmakuFilePath;
        }

        if (string.IsNullOrWhiteSpace(task.OutputFilePath))
        {
            return null;
        }

        var absoluteVideoPath = Path.IsPathRooted(task.OutputFilePath)
            ? task.OutputFilePath
            : Path.GetFullPath(task.OutputFilePath, AppContext.BaseDirectory);
        return Path.ChangeExtension(absoluteVideoPath, ".xml");
    }

    private sealed record DailySessionSnapshot(
        RecordSession Session,
        double DurationSeconds,
        int SegmentCount,
        int DanmakuCount);

    private sealed record SegmentSnapshot(
        RecordTask Task,
        DateTimeOffset StartedAt,
        DateTimeOffset EndedAt);

    private sealed record DanmakuBucketSnapshot(
        DateTimeOffset BucketStartedAt,
        int MessageCount);

    private static class TimelineLayers
    {
        public const string Session = "session";
        public const string Processing = "processing";
        public const string Danmaku = "danmaku";
        public const string Automation = "automation";
    }
}

internal static class RecordTaskAnalyticsExtensions
{
    public static string? PostProcessDetail(this RecordTask task)
    {
        if (task.Status == RecordTaskStatus.Processing)
        {
            return task.ErrorMessage;
        }

        return null;
    }
}
