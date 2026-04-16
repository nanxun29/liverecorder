using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Infrastructure.Platforms.Huya;

public sealed class HuyaLivePlatformAdapter : ILivePlatformAdapter
{
    public LivePlatformType PlatformType => LivePlatformType.Huya;

    public bool CanHandle(string input) =>
        !string.IsNullOrWhiteSpace(input) &&
        input.Contains("huya.com", StringComparison.OrdinalIgnoreCase);

    public Task<ParsedLiveRoom> ParseRoomAsync(string input, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Huya 适配器尚未实现。");

    public Task<LiveStatusSnapshot> GetLiveStatusAsync(string roomId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Huya 适配器尚未实现。");

    public Task<StreamUrlResult> GetStreamUrlAsync(
        string roomId,
        string? preferredQuality = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Huya 适配器尚未实现。");
}
