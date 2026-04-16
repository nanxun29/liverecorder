using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Infrastructure.Platforms.Bilibili;

public sealed class BilibiliLivePlatformAdapter : ILivePlatformAdapter
{
    public LivePlatformType PlatformType => LivePlatformType.Bilibili;

    public bool CanHandle(string input) =>
        !string.IsNullOrWhiteSpace(input) &&
        input.Contains("bilibili.com", StringComparison.OrdinalIgnoreCase);

    public Task<ParsedLiveRoom> ParseRoomAsync(string input, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Bilibili 适配器尚未实现。");

    public Task<LiveStatusSnapshot> GetLiveStatusAsync(string roomId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Bilibili 适配器尚未实现。");

    public Task<StreamUrlResult> GetStreamUrlAsync(
        string roomId,
        string? preferredQuality = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Bilibili 适配器尚未实现。");
}
