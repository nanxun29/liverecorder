using LiveRecorder.Application.Abstractions.Logging;
using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Application.Models.LiveRooms;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Services;

public sealed class LiveRoomService
{
    private readonly ILiveRoomRepository _liveRoomRepository;
    private readonly ILivePlatformAdapterFactory _livePlatformAdapterFactory;
    private readonly LiveRoomStatusService _liveRoomStatusService;
    private readonly StoppedOrphanRecordSessionCleanupService _stoppedOrphanRecordSessionCleanupService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISystemLogService _systemLogService;

    public LiveRoomService(
        ILiveRoomRepository liveRoomRepository,
        ILivePlatformAdapterFactory livePlatformAdapterFactory,
        LiveRoomStatusService liveRoomStatusService,
        StoppedOrphanRecordSessionCleanupService stoppedOrphanRecordSessionCleanupService,
        IUnitOfWork unitOfWork,
        ISystemLogService systemLogService)
    {
        _liveRoomRepository = liveRoomRepository;
        _livePlatformAdapterFactory = livePlatformAdapterFactory;
        _liveRoomStatusService = liveRoomStatusService;
        _stoppedOrphanRecordSessionCleanupService = stoppedOrphanRecordSessionCleanupService;
        _unitOfWork = unitOfWork;
        _systemLogService = systemLogService;
    }

    public async Task<IReadOnlyList<LiveRoomDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        var rooms = await _liveRoomRepository.ListAsync(cancellationToken);
        return rooms
            .OrderByDescending(static item => item.UpdatedAt)
            .Select(Map)
            .ToList();
    }

    public async Task<LiveRoomDto?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var room = await _liveRoomRepository.GetByIdAsync(id, cancellationToken);
        return room is null ? null : Map(room);
    }

    public async Task<LiveRoomDto> CreateAsync(CreateLiveRoomRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var input = request.Url.Trim();
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new InvalidOperationException("Live room URL is required.");
        }

        var adapter = request.PlatformOverride.HasValue && request.PlatformOverride.Value != LivePlatformType.Unknown
            ? _livePlatformAdapterFactory.GetByPlatform(request.PlatformOverride.Value)
            : _livePlatformAdapterFactory.GetByInput(input);

        var parsedRoom = await adapter.ParseRoomAsync(input, cancellationToken);
        var liveStatus = await adapter.GetLiveStatusAsync(parsedRoom.RoomId, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        var liveRoom = await _liveRoomRepository.GetByPlatformRoomIdAsync(parsedRoom.PlatformType, parsedRoom.RoomId, cancellationToken);
        if (liveRoom is null)
        {
            liveRoom = new LiveRoom(parsedRoom.PlatformType, parsedRoom.SourceUrl, parsedRoom.RoomId, parsedRoom.NormalizedUrl, now);
            await _liveRoomStatusService.ApplySnapshotAsync(liveRoom, liveStatus, now, cancellationToken);

            await _liveRoomRepository.AddAsync(liveRoom, cancellationToken);
        }
        else
        {
            liveRoom.UpdateSource(parsedRoom.SourceUrl, parsedRoom.NormalizedUrl, now);
            liveRoom.UpdateRoomId(parsedRoom.RoomId, now);
            await _liveRoomStatusService.ApplySnapshotAsync(liveRoom, liveStatus, now, cancellationToken);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "LiveRoom",
            $"Live room resolved: {liveRoom.RoomId} ({liveRoom.Platform}).",
            liveRoomId: liveRoom.Id,
            cancellationToken: cancellationToken);

        return Map(liveRoom);
    }

    public async Task<LiveRoomDto> RefreshStatusAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var room = await _liveRoomRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Live room was not found.");

        var adapter = _livePlatformAdapterFactory.GetByPlatform(room.Platform);
        var liveStatus = await adapter.GetLiveStatusAsync(room.RoomId, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        await _liveRoomStatusService.ApplySnapshotAsync(room, liveStatus, now, cancellationToken);

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _systemLogService.WriteAsync(
            SystemLogLevel.Info,
            "LiveRoom",
            $"Live status refreshed for room {room.RoomId}.",
            detail: $"status={liveStatus.StatusCode}, rawStatus={liveStatus.RawStatus}",
            liveRoomId: room.Id,
            cancellationToken: cancellationToken);

        return Map(room);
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

        return Map(room);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var room = await _liveRoomRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Live room was not found.");

        await _stoppedOrphanRecordSessionCleanupService.CleanupAsync(
            liveRoomId: room.Id,
            treatMatchingLiveRoomAsMissing: true,
            cancellationToken: cancellationToken);

        _liveRoomRepository.Remove(room);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _systemLogService.WriteAsync(
            SystemLogLevel.Warning,
            "LiveRoom",
            $"Live room {room.RoomId} was deleted.",
            liveRoomId: room.Id,
            cancellationToken: cancellationToken);
    }

    private static LiveRoomDto Map(LiveRoom room) => new()
    {
        Id = room.Id,
        Platform = room.Platform,
        PlatformName = room.Platform.ToString(),
        SourceUrl = room.SourceUrl,
        RoomId = room.RoomId,
        NormalizedUrl = room.NormalizedUrl,
        Title = room.Title,
        AnchorName = room.AnchorName,
        CoverUrl = room.CoverUrl,
        IsEnabled = room.IsEnabled,
        AvailabilityStatus = room.AvailabilityStatus,
        LastCheckedAt = room.LastCheckedAt,
        CreatedAt = room.CreatedAt,
        UpdatedAt = room.UpdatedAt
    };
}
