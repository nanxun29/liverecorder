using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Models.LiveRooms;

public sealed class CreateLiveRoomRequest
{
    public string Url { get; set; } = string.Empty;

    public LivePlatformType? PlatformOverride { get; set; }
}

public sealed class LiveRoomDto
{
    public Guid Id { get; init; }

    public required LivePlatformType Platform { get; init; }

    public required string PlatformName { get; init; }

    public required string SourceUrl { get; init; }

    public required string RoomId { get; init; }

    public required string NormalizedUrl { get; init; }

    public string? Title { get; init; }

    public string? AnchorName { get; init; }

    public string? CoverUrl { get; init; }

    public bool IsEnabled { get; init; }

    public required LiveRoomAvailabilityStatus AvailabilityStatus { get; init; }

    public DateTimeOffset? LastCheckedAt { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed class SetLiveRoomEnabledRequest
{
    public bool IsEnabled { get; set; }
}
