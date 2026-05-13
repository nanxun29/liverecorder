using LiveRecorder.Application.Common;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Tests;

public sealed class LivePlatformCatalogTests
{
    [Fact]
    public void All_contains_expected_new_platforms()
    {
        var platforms = LivePlatformCatalog.All.ToDictionary(static item => item.Type);

        Assert.Contains(LivePlatformType.Douyu, platforms.Keys);
        Assert.Contains(LivePlatformType.Kuaishou, platforms.Keys);
        Assert.Contains(LivePlatformType.TikTok, platforms.Keys);
        Assert.Contains(LivePlatformType.Xiaohongshu, platforms.Keys);
        Assert.Contains(LivePlatformType.YouTube, platforms.Keys);
        Assert.Contains(LivePlatformType.Twitch, platforms.Keys);
        Assert.Contains(LivePlatformType.PandaTV, platforms.Keys);
        Assert.Contains(LivePlatformType.Migu, platforms.Keys);
        Assert.Equal("youtube", LivePlatformCatalog.GetKey(LivePlatformType.YouTube));
        Assert.Equal("Twitch", LivePlatformCatalog.GetDisplayName(LivePlatformType.Twitch));
    }
}
