using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Infrastructure.Platforms.Bilibili;

public sealed class BilibiliLivePlatformAdapter : ILivePlatformAdapter
{
    private readonly BilibiliHttpClient _bilibiliHttpClient;

    public BilibiliLivePlatformAdapter(BilibiliHttpClient bilibiliHttpClient)
    {
        _bilibiliHttpClient = bilibiliHttpClient;
    }

    public LivePlatformType PlatformType => LivePlatformType.Bilibili;

    public bool CanHandle(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        return input.Contains("live.bilibili.com", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<ParsedLiveRoom> ParseRoomAsync(string input, CancellationToken cancellationToken = default)
    {
        var resolvedRoom = await _bilibiliHttpClient.ResolveRoomAsync(input, cancellationToken);
        return new ParsedLiveRoom(
            PlatformType,
            resolvedRoom.RoomId,
            input.Trim(),
            resolvedRoom.NormalizedUrl);
    }

    public async Task<LiveStatusSnapshot> GetLiveStatusAsync(string roomId, CancellationToken cancellationToken = default)
    {
        var roomInfo = await _bilibiliHttpClient.GetRoomInfoAsync(roomId, cancellationToken);
        return new LiveStatusSnapshot(
            roomInfo.LiveStatus == 1,
            roomInfo.Title,
            roomInfo.AnchorName,
            roomInfo.AnchorId,
            roomInfo.AvatarUrl,
            roomInfo.CoverUrl,
            roomInfo.LiveStatus,
            roomInfo.LiveStatus.ToString());
    }

    public async Task<StreamUrlResult> GetStreamUrlAsync(
        string roomId,
        string? preferredQuality = null,
        CancellationToken cancellationToken = default)
    {
        var selection = await _bilibiliHttpClient.GetStreamUrlAsync(roomId, preferredQuality, cancellationToken);
        return new StreamUrlResult(
            selection.Selected.QualityKey,
            selection.Selected.Protocol,
            selection.Selected.Url,
            selection.InputHeaders,
            selection.AvailableQualities,
            selection.Selected.CodecName);
    }
}
