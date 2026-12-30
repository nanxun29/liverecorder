namespace LiveRecorder.Application.Abstractions.Recording;

/// <summary>
/// Service for extracting video metadata and generating thumbnails using ffmpeg/ffprobe.
/// </summary>
public interface IVideoMetadataService
{
    Task<VideoMetadata?> ExtractMetadataAsync(string filePath, CancellationToken cancellationToken = default);

    Task<string?> GenerateThumbnailAsync(string filePath, string outputDir, CancellationToken cancellationToken = default);

    Task<string?> GenerateThumbnailAsync(
        string filePath,
        string outputDir,
        double? knownDurationSeconds,
        CancellationToken cancellationToken = default) =>
        GenerateThumbnailAsync(filePath, outputDir, cancellationToken);
}

public sealed record VideoMetadata(
    double? DurationSeconds,
    int? Width,
    int? Height,
    string? VideoCodec,
    string? AudioCodec,
    double? FrameRate,
    long? BitRate);

public sealed record VideoMetadataDto(
    double? DurationSeconds,
    int? Width,
    int? Height,
    string? VideoCodec,
    string? AudioCodec,
    double? FrameRate,
    long? BitRate);
