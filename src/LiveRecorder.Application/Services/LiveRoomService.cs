using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Common;
using LiveRecorder.Application.Models.LiveRooms;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using System.Text.RegularExpressions;

namespace LiveRecorder.Application.Services;

public sealed class LiveRoomService
{
    private static readonly Regex DouyinRoomIdRegex = new(
        @"(?<id>\d{8,})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex BilibiliRoomIdRegex = new(
        """^(?:(?:https?:\/\/)?live\.bilibili\.com\/(?:blanc\/|h5\/)?)?(?<id>\d+)\/?(?:[#\?].*)?$""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex YouTubeVideoIdRegex = new(
        @"[A-Za-z0-9_-]{11}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex TikTokHandleRegex = new(
        @"@(?<handle>[A-Za-z0-9._-]{2,})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly ILiveRoomRepository _liveRoomRepository;
    private readonly IRecordSessionRepository _recordSessionRepository;
    private readonly ILivePlatformAdapterFactory _livePlatformAdapterFactory;
    private readonly LiveRoomStatusService _liveRoomStatusService;
    private readonly LiveRoomRecordingSettingsResolver _liveRoomRecordingSettingsResolver;
    private readonly ISystemSettingsService _systemSettingsService;
    private readonly StoppedOrphanRecordSessionCleanupService _stoppedOrphanRecordSessionCleanupService;
    private readonly RecordService _recordService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISystemLogService _systemLogService;
    private readonly ILiveRoomPollingSignal? _liveRoomPollingSignal;
    private readonly IFfmpegService? _ffmpegService;

    public LiveRoomService(
        ILiveRoomRepository liveRoomRepository,
        IRecordSessionRepository recordSessionRepository,
        ILivePlatformAdapterFactory livePlatformAdapterFactory,
        LiveRoomStatusService liveRoomStatusService,
        LiveRoomRecordingSettingsResolver liveRoomRecordingSettingsResolver,
        ISystemSettingsService systemSettingsService,
        StoppedOrphanRecordSessionCleanupService stoppedOrphanRecordSessionCleanupService,
        RecordService recordService,
        IUnitOfWork unitOfWork,
        ISystemLogService systemLogService,
        ILiveRoomPollingSignal? liveRoomPollingSignal = null,
        IFfmpegService? ffmpegService = null)
    {
        _liveRoomRepository = liveRoomRepository;
        _recordSessionRepository = recordSessionRepository;
        _livePlatformAdapterFactory = livePlatformAdapterFactory;
        _liveRoomStatusService = liveRoomStatusService;
        _liveRoomRecordingSettingsResolver = liveRoomRecordingSettingsResolver;
        _systemSettingsService = systemSettingsService;
        _stoppedOrphanRecordSessionCleanupService = stoppedOrphanRecordSessionCleanupService;
        _recordService = recordService;
        _unitOfWork = unitOfWork;
        _systemLogService = systemLogService;
        _liveRoomPollingSignal = liveRoomPollingSignal;
        _ffmpegService = ffmpegService;
    }

    public async Task<IReadOnlyList<LiveRoomDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        var rooms = await _liveRoomRepository.ListAsync(cancellationToken);
        var effectiveSettings = await BuildEffectiveSettingsLookupAsync(rooms, cancellationToken);
        var activeLiveRoomIds = await _recordSessionRepository.ListActiveLiveRoomIdsAsync(cancellationToken);
        return rooms
            .OrderByDescending(static item => item.IsPinned)
            .ThenByDescending(static item => item.IsPriority)
            .ThenByDescending(item => GetCurrentRecordingState(item, activeLiveRoomIds.Contains(item.Id)))
            .ThenByDescending(static item => item.UpdatedAt)
            .Select(item => Map(item, effectiveSettings[item.Id], activeLiveRoomIds.Contains(item.Id)))
            .ToList();
    }

    public async Task<LiveRoomDto?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var room = await _liveRoomRepository.GetByIdAsync(id, cancellationToken);
        if (room is null)
        {
            return null;
        }

        var effectiveSettings = await _liveRoomRecordingSettingsResolver.ResolveAsync(room, cancellationToken);
        var hasActiveSession = await _recordSessionRepository.GetActiveByLiveRoomIdAsync(room.Id, cancellationToken) is not null;
        return Map(room, effectiveSettings, hasActiveSession);
    }

    public bool TryParseRoomLocally(string? rawInput, LivePlatformType? platformOverride, out ParsedLiveRoom? parsedRoom)
    {
        parsedRoom = null;
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return false;
        }

        try
        {
            parsedRoom = ParseRoomLocally(rawInput.Trim(), platformOverride);
            return true;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }

    public async Task<LiveRoomDto> CreateAsync(CreateLiveRoomRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var detectImmediately = request.DetectImmediately;
        var (liveRoom, effectiveSettings, _) = await CreateOrUpdateAsync(
            request.Url,
            request.PlatformOverride,
            request.AnchorName,
            detectRoomMetadata: detectImmediately,
            detectLiveStatus: detectImmediately,
            cancellationToken: cancellationToken);

        if (!detectImmediately)
        {
            _liveRoomPollingSignal?.RequestImmediatePoll(liveRoom.Id, TimeSpan.Zero);
        }

        var hasActiveSession = await _recordSessionRepository.GetActiveByLiveRoomIdAsync(liveRoom.Id, cancellationToken) is not null;
        return Map(liveRoom, effectiveSettings, hasActiveSession);
    }

    public async Task<ImportLiveRoomsResultDto> ImportAsync(
        ImportLiveRoomsRequest request,
        CancellationToken cancellationToken = default,
        IProgress<int>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        var detectRoomMetadata = request.DetectRoomMetadata;
        var detectLiveStatus = request.DetectLiveStatus;

        var results = new List<ImportLiveRoomItemResultDto>();
        var lines = request.Content
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n')
            .Select((line, index) => new { RawLine = line, LineNumber = index + 1 })
            .Where(item => !string.IsNullOrWhiteSpace(item.RawLine))
            .ToArray();

        var processedCount = 0;
        foreach (var line in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!TryParseImportLine(line.RawLine, out var url, out var anchorName, out var parseError))
            {
                results.Add(new ImportLiveRoomItemResultDto
                {
                    LineNumber = line.LineNumber,
                    RawLine = line.RawLine,
                    Url = url,
                    AnchorName = anchorName,
                    Success = false,
                    Created = false,
                    ErrorMessage = parseError
                });
                processedCount++;
                progress?.Report(processedCount);
                continue;
            }

            try
            {
                var (liveRoom, effectiveSettings, created) = await CreateOrUpdateAsync(
                    url,
                    request.PlatformOverride,
                    anchorName,
                    detectRoomMetadata,
                    detectLiveStatus,
                    cancellationToken: cancellationToken);

                results.Add(new ImportLiveRoomItemResultDto
                {
                    LineNumber = line.LineNumber,
                    RawLine = line.RawLine,
                    Url = url,
                    AnchorName = anchorName,
                    Success = true,
                    Created = created,
                    LiveRoom = Map(
                        liveRoom,
                        effectiveSettings,
                        await _recordSessionRepository.GetActiveByLiveRoomIdAsync(liveRoom.Id, cancellationToken) is not null)
                });
            }
            catch (Exception ex)
            {
                results.Add(new ImportLiveRoomItemResultDto
                {
                    LineNumber = line.LineNumber,
                    RawLine = line.RawLine,
                    Url = url,
                    AnchorName = anchorName,
                    Success = false,
                    Created = false,
                    ErrorMessage = ex.Message
                });
            }

            processedCount++;
            progress?.Report(processedCount);
        }

        var successCount = results.Count(static item => item.Success);
        var createdCount = results.Count(static item => item.Success && item.Created);
        return new ImportLiveRoomsResultDto
        {
            TotalCount = results.Count,
            SuccessCount = successCount,
            FailedCount = results.Count - successCount,
            CreatedCount = createdCount,
            UpdatedCount = successCount - createdCount,
            Items = results
        };
    }

    public async Task<string> ExportAsync(CancellationToken cancellationToken = default)
    {
        var rooms = await _liveRoomRepository.ListAsync(cancellationToken);
        var lines = rooms
            .OrderBy(static item => item.Platform)
            .ThenBy(static item => item.AnchorName)
            .ThenBy(static item => item.RoomId)
            .Select(FormatExportLine)
            .ToArray();

        return string.Join(Environment.NewLine, lines);
    }

    private async Task<(LiveRoom LiveRoom, RecordingExecutionSettings EffectiveSettings, bool Created)> CreateOrUpdateAsync(
        string rawInput,
        LivePlatformType? platformOverride,
        string? fallbackAnchorName,
        bool detectRoomMetadata = true,
        bool detectLiveStatus = true,
        CancellationToken cancellationToken = default)
    {
        var input = rawInput.Trim();
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new InvalidOperationException("Live room URL is required.");
        }

        ILivePlatformAdapter? adapter = null;
        ParsedLiveRoom parsedRoom;
        if (detectRoomMetadata || detectLiveStatus)
        {
            adapter = platformOverride.HasValue && platformOverride.Value != LivePlatformType.Unknown
                ? _livePlatformAdapterFactory.GetByPlatform(platformOverride.Value)
                : _livePlatformAdapterFactory.GetByInput(input);

            parsedRoom = await adapter.ParseRoomAsync(input, cancellationToken);
        }
        else
        {
            parsedRoom = ParseRoomLocally(input, platformOverride);
        }

        LiveStatusSnapshot? liveStatus = null;
        if (detectLiveStatus)
        {
            adapter ??= platformOverride.HasValue && platformOverride.Value != LivePlatformType.Unknown
                ? _livePlatformAdapterFactory.GetByPlatform(platformOverride.Value)
                : _livePlatformAdapterFactory.GetByInput(input);
            liveStatus = await adapter.GetLiveStatusAsync(parsedRoom.RoomId, cancellationToken);
        }

        var now = DateTimeOffset.UtcNow;

        var liveRoom = await _liveRoomRepository.GetByPlatformRoomIdAsync(parsedRoom.PlatformType, parsedRoom.RoomId, cancellationToken);
        var created = liveRoom is null;
        if (liveRoom is null)
        {
            liveRoom = new LiveRoom(parsedRoom.PlatformType, parsedRoom.SourceUrl, parsedRoom.RoomId, parsedRoom.NormalizedUrl, now);
            if (liveStatus is not null)
            {
                await _liveRoomStatusService.ApplySnapshotAsync(
                    liveRoom,
                    liveStatus,
                    now,
                    updateMetadata: detectRoomMetadata,
                    cancellationToken: cancellationToken);
            }

            liveRoom.UpdateMetadata(null, fallbackAnchorName, null, null, null, now);

            await _liveRoomRepository.AddAsync(liveRoom, cancellationToken);
        }
        else
        {
            liveRoom.UpdateSource(parsedRoom.SourceUrl, parsedRoom.NormalizedUrl, now);
            liveRoom.UpdateRoomId(parsedRoom.RoomId, now);
            if (liveStatus is not null)
            {
                await _liveRoomStatusService.ApplySnapshotAsync(
                    liveRoom,
                    liveStatus,
                    now,
                    updateMetadata: detectRoomMetadata,
                    cancellationToken: cancellationToken);
            }

            liveRoom.UpdateMetadata(null, fallbackAnchorName, null, null, null, now);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "LiveRoom",
            $"Live room resolved: {liveRoom.RoomId} ({liveRoom.Platform}).",
            liveRoomId: liveRoom.Id,
            cancellationToken: cancellationToken);
        if (liveStatus is not null)
        {
            await TryAutoStartRecordingAsync(liveRoom, liveStatus, cancellationToken);
        }

        var effectiveSettings = await _liveRoomRecordingSettingsResolver.ResolveAsync(liveRoom, cancellationToken);
        return (liveRoom, effectiveSettings, created);
    }

    public async Task<LiveRoomDto> RefreshStatusAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var room = await _liveRoomRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Live room was not found.");

        var adapter = _livePlatformAdapterFactory.GetByPlatform(room.Platform);
        var liveStatus = await adapter.GetLiveStatusAsync(room.RoomId, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        await _liveRoomStatusService.ApplySnapshotAsync(room, liveStatus, now, cancellationToken: cancellationToken);

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "LiveRoom",
            $"Live status refreshed for room {room.RoomId}.",
            detail: $"status={liveStatus.StatusCode}, rawStatus={liveStatus.RawStatus}",
            liveRoomId: room.Id,
            cancellationToken: cancellationToken);
        await TryAutoStartRecordingAsync(room, liveStatus, cancellationToken);

        var effectiveSettings = await _liveRoomRecordingSettingsResolver.ResolveAsync(room, cancellationToken);
        var hasActiveSession = await _recordSessionRepository.GetActiveByLiveRoomIdAsync(room.Id, cancellationToken) is not null;
        return Map(room, effectiveSettings, hasActiveSession);
    }

    public async Task<LiveRoomDto> SetEnabledAsync(Guid id, bool isEnabled, CancellationToken cancellationToken = default)
    {
        var room = await _liveRoomRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Live room was not found.");

        room.SetEnabled(isEnabled, DateTimeOffset.UtcNow);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "LiveRoom",
            isEnabled
                ? $"Live room {room.RoomId} was enabled."
                : $"Live room {room.RoomId} was disabled.",
            liveRoomId: room.Id,
            cancellationToken: cancellationToken);

        var effectiveSettings = await _liveRoomRecordingSettingsResolver.ResolveAsync(room, cancellationToken);
        var hasActiveSession = await _recordSessionRepository.GetActiveByLiveRoomIdAsync(room.Id, cancellationToken) is not null;
        return Map(room, effectiveSettings, hasActiveSession);
    }

    public async Task<BatchLiveRoomsResultDto> SetEnabledBatchAsync(
        BatchSetLiveRoomsEnabledRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var distinctIds = request.LiveRoomIds.Distinct().ToArray();
        var results = new List<BatchLiveRoomItemResultDto>(distinctIds.Length);
        var updatedRooms = new List<LiveRoom>();
        var now = DateTimeOffset.UtcNow;

        foreach (var liveRoomId in distinctIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var room = await _liveRoomRepository.GetByIdAsync(liveRoomId, cancellationToken);
            if (room is null)
            {
                results.Add(new BatchLiveRoomItemResultDto
                {
                    LiveRoomId = liveRoomId,
                    Success = false,
                    ErrorMessage = "Live room was not found."
                });
                continue;
            }

            room.SetEnabled(request.IsEnabled, now);
            updatedRooms.Add(room);
            results.Add(new BatchLiveRoomItemResultDto
            {
                LiveRoomId = liveRoomId,
                Success = true
            });
        }

        if (updatedRooms.Count > 0)
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _systemLogService.WriteAsync(
                SystemLogLevel.Info,
                "LiveRoom",
                request.IsEnabled
                    ? $"Batch enabled {updatedRooms.Count} live room(s)."
                    : $"Batch disabled {updatedRooms.Count} live room(s).",
                cancellationToken: cancellationToken);
        }

        return BuildBatchResult(request.LiveRoomIds.Count, results);
    }

    public async Task<LiveRoomDto> UpdateSettingsAsync(
        Guid id,
        UpdateLiveRoomSettingsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var room = await _liveRoomRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Live room was not found.");

        room.UpdateRecordingSettingsOverrides(
            request.PreferredQualityOverride,
            request.OutputFormatOverride,
            request.SaveModeOverride,
            request.RecordingTemplateOverride,
            ClampNullable(request.SegmentDurationMinutesOverride, 1, 720),
            request.EnableAutoReconnectOverride,
            ClampNullable(request.ReconnectDelayMaxSecondsOverride, 1, 300),
            ClampNullable(request.ReadWriteTimeoutMillisecondsOverride, 1000, 60000000),
            request.EnableDanmakuRecordingOverride,
            request.DanmakuIncludeNonChatEventsOverride,
            ClampNullable(request.DanmakuMinPollIntervalMillisecondsOverride, 100, 60000),
            ClampNullable(request.DanmakuRetryDelayMaxSecondsOverride, 1, 300),
            DateTimeOffset.UtcNow);

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "LiveRoom",
            $"Recording settings updated for room {room.RoomId}.",
            liveRoomId: room.Id,
            cancellationToken: cancellationToken);

        var effectiveSettings = await _liveRoomRecordingSettingsResolver.ResolveAsync(room, cancellationToken);
        var hasActiveSession = await _recordSessionRepository.GetActiveByLiveRoomIdAsync(room.Id, cancellationToken) is not null;
        return Map(room, effectiveSettings, hasActiveSession);
    }

    public async Task<LiveRoomDto> UpdateMetadataAsync(
        Guid id,
        UpdateLiveRoomMetadataRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var room = await _liveRoomRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Live room was not found.");

        room.UpdateManagementMetadata(
            request.Remark,
            request.IsPinned,
            request.Alias,
            request.IsPriority,
            ClampNullable(request.PollingIntervalSecondsOverride, 10, 3600),
            DateTimeOffset.UtcNow);

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "LiveRoom",
            $"Live room metadata updated for room {room.RoomId}.",
            liveRoomId: room.Id,
            cancellationToken: cancellationToken);

        var effectiveSettings = await _liveRoomRecordingSettingsResolver.ResolveAsync(room, cancellationToken);
        var hasActiveSession = await _recordSessionRepository.GetActiveByLiveRoomIdAsync(room.Id, cancellationToken) is not null;
        return Map(room, effectiveSettings, hasActiveSession);
    }

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
        DeleteAsync(id, deleteFiles: false, cancellationToken);

    public async Task DeleteAsync(Guid id, bool deleteFiles, CancellationToken cancellationToken = default)
    {
        var room = await _liveRoomRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Live room was not found.");

        var sessions = await _recordSessionRepository.ListAsync(room.Id, cancellationToken);
        if (sessions.SelectMany(static s => s.RecordTasks).Any(static task => RecordService.IsUploadProtected(task)))
        {
            throw new InvalidOperationException("该直播间仍有在途上传或待清理远端文件，请等待上传完成后再删除。");
        }

        if (_ffmpegService is not null)
        {
            var activeSessionIds = await _recordSessionRepository.ListActiveIdsAsync(room.Id, cancellationToken);
            foreach (var sessionId in activeSessionIds)
            {
                if (!_ffmpegService.IsRunning(sessionId))
                {
                    continue;
                }

                var stopped = await _ffmpegService.StopAndWaitAsync(
                    sessionId,
                    markAsCompletedOnExit: false,
                    TimeSpan.FromSeconds(5),
                    cancellationToken);
                if (!stopped)
                {
                    await _ffmpegService.KillAndWaitAsync(sessionId, TimeSpan.FromSeconds(5), cancellationToken);
                }
            }
        }

        if (deleteFiles && sessions.Count > 0)
        {
            string? allowedOutputRoot = null;
            try
            {
                var settings = await _systemSettingsService.GetAsync(cancellationToken);
                allowedOutputRoot = settings.OutputRoot;
            }
            catch
            {
                // Best-effort root resolution.
            }

            var warnings = new List<string>();
            var deletedFiles = new List<string>();
            var deletedDanmaku = new List<string>();
            foreach (var session in sessions)
            {
                foreach (var task in session.RecordTasks)
                {
                    RecordService.TryDeleteRecordOutput(
                        task,
                        warnings,
                        deletedFiles,
                        deletedDanmaku,
                        allowedOutputRoot,
                        cancellationToken);
                }

                RecordService.TryDeleteSessionRecoveryDirectories(
                    session.Id,
                    session.RecordTasks.SelectMany(static task => new[] { task.Result?.FilePath, task.OutputFilePath }),
                    allowedOutputRoot);
            }
        }

        await _stoppedOrphanRecordSessionCleanupService.CleanupAsync(
            liveRoomId: room.Id,
            treatMatchingLiveRoomAsMissing: true,
            cancellationToken: cancellationToken);

        _liveRoomRepository.Remove(room);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _systemLogService.WriteAsync(
            SystemLogLevel.Warning,
            "LiveRoom",
            deleteFiles
                ? $"Live room {room.RoomId} and its local recording files were deleted."
                : $"Live room {room.RoomId} was deleted.",
            liveRoomId: room.Id,
            cancellationToken: cancellationToken);
    }

    public Task<BatchLiveRoomsResultDto> DeleteBatchAsync(
        BatchDeleteLiveRoomsRequest request,
        CancellationToken cancellationToken = default) =>
        DeleteBatchAsync(request, progress: null, cancellationToken);

    public async Task<BatchLiveRoomsResultDto> DeleteBatchAsync(
        BatchDeleteLiveRoomsRequest request,
        IProgress<int>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var distinctIds = request.LiveRoomIds.Distinct().ToArray();
        var results = new List<BatchLiveRoomItemResultDto>(distinctIds.Length);
        var processed = 0;
        foreach (var liveRoomId in distinctIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await DeleteAsync(liveRoomId, request.DeleteFiles, cancellationToken);
                results.Add(new BatchLiveRoomItemResultDto
                {
                    LiveRoomId = liveRoomId,
                    Success = true
                });
            }
            catch (Exception ex)
            {
                results.Add(new BatchLiveRoomItemResultDto
                {
                    LiveRoomId = liveRoomId,
                    Success = false,
                    ErrorMessage = ex.Message
                });
            }

            processed++;
            progress?.Report(processed);
        }

        return BuildBatchResult(request.LiveRoomIds.Count, results);
    }

    private static readonly string[] OpaqueShortLinkHosts =
    [
        "v.douyin.com",
        "b23.tv",
        "xhslink.com",
        "v.kuaishou.com",
        "vm.tiktok.com",
        "vt.tiktok.com",
        "t.co",
        "bit.ly"
    ];

    private static bool IsOpaqueShortLink(string input)
    {
        if (!Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        return OpaqueShortLinkHosts.Any(host =>
            uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith("." + host, StringComparison.OrdinalIgnoreCase));
    }

    private static ParsedLiveRoom ParseRoomLocally(string input, LivePlatformType? platformOverride)
    {
        if (IsOpaqueShortLink(input))
        {
            throw new InvalidOperationException(
                "Short link requires online resolution before adding.");
        }

        var platform = ResolvePlatformForLocalImport(input, platformOverride);
        return platform switch
        {
            LivePlatformType.Douyin => ParseDouyinRoomLocally(input, platformOverride == LivePlatformType.Douyin),
            LivePlatformType.Bilibili => ParseBilibiliRoomLocally(input),
            LivePlatformType.Huya => ParsePathRoomLocally(input, platform, "https://www.huya.com/"),
            LivePlatformType.Douyu => ParsePathRoomLocally(input, platform, "https://www.douyu.com/"),
            LivePlatformType.Kuaishou => ParsePathRoomLocally(input, platform, "https://live.kuaishou.com/"),
            LivePlatformType.TikTok => ParseTikTokRoomLocally(input, platformOverride == LivePlatformType.TikTok),
            LivePlatformType.Xiaohongshu => ParsePathRoomLocally(input, platform, "https://www.xiaohongshu.com/"),
            LivePlatformType.YouTube => ParseYouTubeRoomLocally(input),
            LivePlatformType.Twitch => ParseTwitchRoomLocally(input),
            LivePlatformType.PandaTV => ParsePathRoomLocally(input, platform, "https://www.pandalive.co.kr/"),
            LivePlatformType.Migu => ParsePathRoomLocally(input, platform, "https://www.miguvideo.com/"),
            _ => throw new NotSupportedException(
                "This platform still requires live room detection during import. Please enable detection or choose a supported platform.")
        };
    }

    private static LivePlatformType ResolvePlatformForLocalImport(string input, LivePlatformType? platformOverride)
    {
        if (platformOverride.HasValue && platformOverride.Value != LivePlatformType.Unknown)
        {
            return platformOverride.Value;
        }

        if (input.Contains("douyin.com", StringComparison.OrdinalIgnoreCase) ||
            input.Contains("iesdouyin.com", StringComparison.OrdinalIgnoreCase))
        {
            return LivePlatformType.Douyin;
        }

        if (input.Contains("live.bilibili.com", StringComparison.OrdinalIgnoreCase))
        {
            return LivePlatformType.Bilibili;
        }

        if (input.Contains("huya.com", StringComparison.OrdinalIgnoreCase))
        {
            return LivePlatformType.Huya;
        }

        if (input.Contains("douyu.com", StringComparison.OrdinalIgnoreCase))
        {
            return LivePlatformType.Douyu;
        }

        if (input.Contains("kuaishou.com", StringComparison.OrdinalIgnoreCase))
        {
            return LivePlatformType.Kuaishou;
        }

        if (input.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase))
        {
            return LivePlatformType.TikTok;
        }

        if (input.Contains("xiaohongshu.com", StringComparison.OrdinalIgnoreCase) ||
            input.Contains("xhslink.com", StringComparison.OrdinalIgnoreCase))
        {
            return LivePlatformType.Xiaohongshu;
        }

        if (input.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
            input.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
        {
            return LivePlatformType.YouTube;
        }

        if (input.Contains("twitch.tv", StringComparison.OrdinalIgnoreCase))
        {
            return LivePlatformType.Twitch;
        }

        if (input.Contains("pandalive.co.kr", StringComparison.OrdinalIgnoreCase))
        {
            return LivePlatformType.PandaTV;
        }

        if (input.Contains("miguvideo.com", StringComparison.OrdinalIgnoreCase))
        {
            return LivePlatformType.Migu;
        }

        throw new NotSupportedException(
            "Unable to infer the platform without detection. Please specify a platform override or keep detection enabled.");
    }

    private static ParsedLiveRoom ParseDouyinRoomLocally(string input, bool allowDirectShortNumericId = false)
    {
        var trimmed = input.Trim();
        var roomId = ExtractDouyinRoomId(trimmed);
        if (string.IsNullOrWhiteSpace(roomId) &&
            allowDirectShortNumericId &&
            trimmed.Length >= 4 &&
            trimmed.All(char.IsDigit))
        {
            roomId = trimmed;
        }

        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new InvalidOperationException(
                "Unable to extract the Douyin room id locally. Please keep detection enabled for this link.");
        }

        return new ParsedLiveRoom(
            LivePlatformType.Douyin,
            roomId,
            trimmed,
            $"https://live.douyin.com/{roomId}");
    }

    private static ParsedLiveRoom ParseBilibiliRoomLocally(string input)
    {
        var roomId = ExtractBilibiliRoomId(input);
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new InvalidOperationException(
                "Unable to extract the Bilibili room id locally. Please keep detection enabled for this link.");
        }

        return new ParsedLiveRoom(
            LivePlatformType.Bilibili,
            roomId,
            input.Trim(),
            $"https://live.bilibili.com/{roomId}");
    }

    private static ParsedLiveRoom ParsePathRoomLocally(string input, LivePlatformType platformType, string rootUrl)
    {
        if (!TryExtractPathBasedRoomId(input, out var roomId))
        {
            throw new InvalidOperationException(
                $"Unable to extract the {platformType} room id locally. Please keep detection enabled for this link.");
        }

        return new ParsedLiveRoom(
            platformType,
            roomId,
            input.Trim(),
            $"{rootUrl.TrimEnd('/')}/{roomId}");
    }

    private static ParsedLiveRoom ParseTikTokRoomLocally(string input, bool allowBareHandle = false)
    {
        var trimmed = input.Trim();
        var match = TikTokHandleRegex.Match(trimmed);
        string? handle = match.Success ? match.Groups["handle"].Value : null;
        if (string.IsNullOrWhiteSpace(handle) &&
            allowBareHandle &&
            !trimmed.Contains('/', StringComparison.Ordinal) &&
            !trimmed.Contains(':', StringComparison.Ordinal) &&
            trimmed.Length >= 2)
        {
            handle = trimmed.TrimStart('@');
        }

        if (string.IsNullOrWhiteSpace(handle))
        {
            throw new InvalidOperationException(
                "Unable to extract the TikTok handle locally. Please keep detection enabled for this link.");
        }

        return new ParsedLiveRoom(
            LivePlatformType.TikTok,
            handle,
            trimmed,
            $"https://www.tiktok.com/@{handle}/live");
    }

    private static ParsedLiveRoom ParseYouTubeRoomLocally(string input)
    {
        var roomId = ExtractYouTubeVideoId(input);
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new InvalidOperationException(
                "Unable to extract the YouTube video id locally. Please keep detection enabled for this link.");
        }

        return new ParsedLiveRoom(
            LivePlatformType.YouTube,
            roomId,
            input.Trim(),
            $"https://www.youtube.com/watch?v={roomId}");
    }

    private static ParsedLiveRoom ParseTwitchRoomLocally(string input)
    {
        if (!TryExtractPathBasedRoomId(input, out var roomId))
        {
            roomId = input.Trim().Trim('/');
        }

        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new InvalidOperationException(
                "Unable to extract the Twitch channel login locally. Please keep detection enabled for this link.");
        }

        return new ParsedLiveRoom(
            LivePlatformType.Twitch,
            roomId,
            input.Trim(),
            $"https://www.twitch.tv/{roomId}");
    }

    private static string? ExtractDouyinRoomId(string input)
    {
        var trimmedInput = input.Trim();
        var match = DouyinRoomIdRegex.Match(trimmedInput);
        return match.Success ? match.Groups["id"].Value : null;
    }

    private static string? ExtractBilibiliRoomId(string input)
    {
        var trimmedInput = input.Trim();
        var directMatch = BilibiliRoomIdRegex.Match(trimmedInput);
        if (directMatch.Success)
        {
            return directMatch.Groups["id"].Value;
        }

        if (!Uri.TryCreate(trimmedInput, UriKind.Absolute, out var uri) ||
            !uri.Host.Contains("live.bilibili.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return uri.Segments
            .Select(static item => item.Trim('/'))
            .FirstOrDefault(static item => !string.IsNullOrWhiteSpace(item) && item.All(char.IsDigit));
    }

    private static string? ExtractYouTubeVideoId(string input)
    {
        var trimmedInput = input.Trim();
        var directMatch = YouTubeVideoIdRegex.Match(trimmedInput);
        if (directMatch.Success && directMatch.Index == 0 && directMatch.Length == trimmedInput.Length)
        {
            return directMatch.Value;
        }

        if (Uri.TryCreate(trimmedInput, UriKind.Absolute, out var uri))
        {
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
            if (query.TryGetValue("v", out var videoId) &&
                !string.IsNullOrWhiteSpace(videoId.ToString()) &&
                YouTubeVideoIdRegex.IsMatch(videoId.ToString()))
            {
                return videoId.ToString();
            }

            var segment = uri.Segments
                .Select(static item => item.Trim('/'))
                .FirstOrDefault(static item => !string.IsNullOrWhiteSpace(item) && YouTubeVideoIdRegex.IsMatch(item));
            if (!string.IsNullOrWhiteSpace(segment))
            {
                return segment;
            }
        }

        return null;
    }

    private static bool TryExtractPathBasedRoomId(string input, out string roomId)
    {
        roomId = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var trimmedInput = input.Trim().Trim('/');
        if (!Uri.TryCreate(trimmedInput, UriKind.Absolute, out var uri))
        {
            roomId = trimmedInput;
            return !string.IsNullOrWhiteSpace(roomId);
        }

        roomId = uri.AbsolutePath.Trim('/');
        return !string.IsNullOrWhiteSpace(roomId);
    }

    private async Task<Dictionary<Guid, RecordingExecutionSettings>> BuildEffectiveSettingsLookupAsync(
        IReadOnlyCollection<LiveRoom> rooms,
        CancellationToken cancellationToken)
    {
        if (rooms.Count == 0)
        {
            return [];
        }

        var systemSettings = await _systemSettingsService.GetAsync(cancellationToken);

        return rooms.ToDictionary(item => item.Id, item => _liveRoomRecordingSettingsResolver.Resolve(item, systemSettings));
    }

    private async Task TryAutoStartRecordingAsync(
        LiveRoom liveRoom,
        LiveStatusSnapshot liveStatus,
        CancellationToken cancellationToken)
    {
        if (!liveStatus.IsLive || !liveRoom.IsEnabled)
        {
            return;
        }

        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        if (!settings.AutoStartRecordingOnLive)
        {
            liveRoom.SetLastAutoStartDecision(
                AutoStartDecisionCodes.SkippedDisabled,
                "Auto-start skipped because automatic start is disabled.",
                null,
                DateTimeOffset.UtcNow);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            await _systemLogService.WriteAsync(
                SystemLogLevel.Info,
                "LiveRoom",
                "Live room is already online, but immediate auto-start is disabled by settings.",
                liveRoomId: liveRoom.Id,
                cancellationToken: cancellationToken);
            return;
        }

        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "LiveRoom",
            "Live room is already online. Attempting immediate auto-start after resolve/refresh.",
            liveRoomId: liveRoom.Id,
            cancellationToken: cancellationToken);

        try
        {
            await _recordService.StartAsync(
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
                ex is InvalidOperationException ? SystemLogLevel.Warning : SystemLogLevel.Error,
                "LiveRoom",
                "Immediate auto-start after resolve/refresh did not start a recording session.",
                ex.Message,
                liveRoomId: liveRoom.Id,
                cancellationToken: cancellationToken);
        }
    }

    private LiveRoomDto Map(LiveRoom room, RecordingExecutionSettings effectiveSettings, bool hasActiveSession) => new()
    {
        Id = room.Id,
        Platform = room.Platform,
        PlatformName = room.Platform.ToString(),
        SourceUrl = room.SourceUrl,
        RoomId = room.RoomId,
        NormalizedUrl = room.NormalizedUrl,
        Title = room.Title,
        AnchorName = room.AnchorName,
        AnchorId = room.AnchorId,
        AvatarUrl = room.AvatarUrl,
        CoverUrl = room.CoverUrl,
        Remark = room.Remark,
        IsPinned = room.IsPinned,
        Alias = room.Alias,
        IsPriority = room.IsPriority,
        PollingIntervalSecondsOverride = room.PollingIntervalSecondsOverride,
        OriginalLiveRoomUrl = string.IsNullOrWhiteSpace(room.NormalizedUrl) ? room.SourceUrl : room.NormalizedUrl,
        Overrides = _liveRoomRecordingSettingsResolver.BuildOverridesDto(room),
        EffectiveSettings = _liveRoomRecordingSettingsResolver.BuildEffectiveDto(effectiveSettings),
        IsEnabled = room.IsEnabled,
        AvailabilityStatus = room.AvailabilityStatus,
        CurrentRecordingState = GetCurrentRecordingState(room, hasActiveSession),
        LastAutoStartDecisionCode = room.LastAutoStartDecisionCode,
        LastAutoStartDecisionSummary = room.LastAutoStartDecisionSummary,
        LastAutoStartDecisionDetail = room.LastAutoStartDecisionDetail,
        LastAutoStartDecisionAt = room.LastAutoStartDecisionAt,
        LastCheckedAt = room.LastCheckedAt,
        CreatedAt = room.CreatedAt,
        UpdatedAt = room.UpdatedAt
    };

    private static LiveRoomCurrentRecordingState GetCurrentRecordingState(LiveRoom room, bool hasActiveSession)
    {
        if (room.AvailabilityStatus != LiveRoomAvailabilityStatus.Live)
        {
            return LiveRoomCurrentRecordingState.Offline;
        }

        return hasActiveSession
            ? LiveRoomCurrentRecordingState.Recording
            : LiveRoomCurrentRecordingState.Live;
    }

    private static int? ClampNullable(int? value, int min, int max) =>
        value.HasValue ? Math.Clamp(value.Value, min, max) : null;

    private static BatchLiveRoomsResultDto BuildBatchResult(
        int requestedCount,
        IReadOnlyList<BatchLiveRoomItemResultDto> results)
    {
        var successCount = results.Count(static item => item.Success);
        return new BatchLiveRoomsResultDto
        {
            RequestedCount = requestedCount,
            SuccessCount = successCount,
            FailedCount = results.Count - successCount,
            Items = results
        };
    }

    private static bool TryParseImportLine(
        string rawLine,
        out string url,
        out string? anchorName,
        out string? errorMessage)
    {
        url = string.Empty;
        anchorName = null;
        errorMessage = null;

        var line = rawLine.Trim();
        if (string.IsNullOrWhiteSpace(line))
        {
            errorMessage = "Import line is empty.";
            return false;
        }

        var markerIndex = IndexOfAnchorMarker(line);
        if (markerIndex >= 0)
        {
            var markerLength = line.AsSpan(markerIndex).StartsWith("主播：", StringComparison.OrdinalIgnoreCase)
                ? "主播：".Length
                : "主播:".Length;
            url = line[..markerIndex].Trim().TrimEnd(',', '，', ';', '；', '\t', ' ');
            anchorName = line[(markerIndex + markerLength)..].Trim().Trim(',', '，', ';', '；', '\t', ' ');
        }
        else
        {
            url = line.Trim().TrimEnd(',', '，', ';', '；');
        }

        if (string.IsNullOrWhiteSpace(url))
        {
            errorMessage = "Import line does not contain a live room URL.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(anchorName))
        {
            anchorName = null;
        }

        return true;
    }

    private static int IndexOfAnchorMarker(string line)
    {
        var halfWidthIndex = line.IndexOf("主播:", StringComparison.OrdinalIgnoreCase);
        var fullWidthIndex = line.IndexOf("主播：", StringComparison.OrdinalIgnoreCase);

        if (halfWidthIndex < 0)
        {
            return fullWidthIndex;
        }

        if (fullWidthIndex < 0)
        {
            return halfWidthIndex;
        }

        return Math.Min(halfWidthIndex, fullWidthIndex);
    }

    private static string FormatExportLine(LiveRoom room)
    {
        var url = string.IsNullOrWhiteSpace(room.NormalizedUrl) ? room.SourceUrl : room.NormalizedUrl;
        var anchorName = NormalizeSingleLine(room.AnchorName);
        return string.IsNullOrWhiteSpace(anchorName)
            ? NormalizeSingleLine(url)
            : $"{NormalizeSingleLine(url)},主播: {anchorName}";
    }

    private static string NormalizeSingleLine(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim().Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
