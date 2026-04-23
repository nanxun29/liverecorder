using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Abstractions.Platforms;

public interface ILivePlatformAdapter
{
    LivePlatformType PlatformType { get; }

    bool CanHandle(string input);

    Task<ParsedLiveRoom> ParseRoomAsync(string input, CancellationToken cancellationToken = default);

    Task<LiveStatusSnapshot> GetLiveStatusAsync(string roomId, CancellationToken cancellationToken = default);

    Task<StreamUrlResult> GetStreamUrlAsync(
        string roomId,
        string? preferredQuality = null,
        CancellationToken cancellationToken = default);
}

public interface ILivePlatformAdapterFactory
{
    ILivePlatformAdapter GetByPlatform(LivePlatformType platformType);

    ILivePlatformAdapter GetByInput(string input);
}

public sealed record ParsedLiveRoom(
    LivePlatformType PlatformType,
    string RoomId,
    string SourceUrl,
    string NormalizedUrl);

public sealed record LiveStatusSnapshot(
    bool IsLive,
    string? Title,
    string? AnchorName,
    string? AnchorId,
    string? AvatarUrl,
    string? CoverUrl,
    int? StatusCode,
    string? RawStatus);

public sealed record StreamQualityOption(
    string QualityKey,
    string QualityName,
    string Url,
    string Protocol,
    int Rank);

public sealed record StreamInputHeaders(
    string? UserAgent,
    string? Referer,
    string? Cookie,
    IReadOnlyDictionary<string, string>? AdditionalHeaders = null);

public sealed record StreamUrlResult(
    string SelectedQuality,
    string SelectedProtocol,
    string SelectedUrl,
    StreamInputHeaders? InputHeaders,
    IReadOnlyList<StreamQualityOption> AvailableQualities,
    string? SelectedVideoCodec = null);
