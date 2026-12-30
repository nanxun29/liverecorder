namespace LiveRecorder.Application.Models.Media;

public sealed class MediaBrowserBreadcrumbDto
{
    public required string Label { get; init; }

    public string RelativePath { get; init; } = string.Empty;
}

public sealed class MediaBrowserItemDto
{
    public required string Name { get; init; }

    public required string RelativePath { get; init; }

    public required string Type { get; init; }

    public long? SizeBytes { get; init; }

    public DateTimeOffset? ModifiedAt { get; init; }

    public bool CanTranscode { get; init; }

    public bool CanPreview { get; init; }

    /// <summary>
    /// Video metadata (only populated when includeMetadata is requested and item is a video file).
    /// </summary>
    public Abstractions.Recording.VideoMetadataDto? Metadata { get; init; }

    /// <summary>
    /// Thumbnail URL relative path (only populated when includeMetadata is requested and item is a video file).
    /// </summary>
    public string? ThumbnailUrl { get; init; }
}

public sealed class MediaBrowserResponseDto
{
    public required string CurrentPath { get; init; }

    public string? ParentPath { get; init; }

    public required IReadOnlyList<MediaBrowserBreadcrumbDto> Breadcrumbs { get; init; }

    public required IReadOnlyList<MediaBrowserItemDto> Items { get; init; }
}

/// <summary>
/// Metadata for a single media file, fetched lazily per visible row so listing a directory never has
/// to run ffprobe for every file in it.
/// </summary>
public sealed class MediaFileMetadataDto
{
    public required string RelativePath { get; init; }

    public Abstractions.Recording.VideoMetadataDto? Metadata { get; init; }

    public string? ThumbnailUrl { get; init; }
}

public sealed class TranscodeMediaFileRequest
{
    public string RelativePath { get; set; } = string.Empty;
}

public sealed class TranscodeMediaFileResultDto
{
    public bool Success { get; init; }

    public required string Message { get; init; }

    public string? SourcePath { get; init; }

    public string? OutputPath { get; init; }

    /// <summary>True when the transcode was stopped by a user issued cancel request.</summary>
    public bool Cancelled { get; init; }
}

public sealed class CreateMediaTicketRequest
{
    public string RelativePath { get; set; } = string.Empty;

    public bool Download { get; set; }
}

public sealed class MediaTicketDto
{
    public required string Ticket { get; init; }

    public required string Url { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }
}
