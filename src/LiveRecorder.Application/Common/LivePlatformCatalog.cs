using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Common;

public sealed record LivePlatformDefinition(
    LivePlatformType Type,
    string Key,
    string DisplayName,
    string DefaultReferer,
    string DefaultUserAgent);

public static class LivePlatformCatalog
{
    public const string GenericDesktopUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/132.0.0.0 Safari/537.36 Edg/132.0.0.0";

    private static readonly LivePlatformDefinition[] Definitions =
    [
        new(LivePlatformType.Douyin, "douyin", "Douyin", "https://live.douyin.com/", GenericDesktopUserAgent),
        new(LivePlatformType.Bilibili, "bilibili", "Bilibili", "https://live.bilibili.com/", GenericDesktopUserAgent),
        new(LivePlatformType.Huya, "huya", "Huya", "https://www.huya.com/", GenericDesktopUserAgent),
        new(LivePlatformType.Douyu, "douyu", "Douyu", "https://www.douyu.com/", GenericDesktopUserAgent),
        new(LivePlatformType.Kuaishou, "kuaishou", "Kuaishou", "https://live.kuaishou.com/", GenericDesktopUserAgent),
        new(LivePlatformType.TikTok, "tiktok", "TikTok", "https://www.tiktok.com/", GenericDesktopUserAgent),
        new(LivePlatformType.Xiaohongshu, "xiaohongshu", "Xiaohongshu", "https://www.xiaohongshu.com/", GenericDesktopUserAgent),
        new(LivePlatformType.YouTube, "youtube", "YouTube", "https://www.youtube.com/", GenericDesktopUserAgent),
        new(LivePlatformType.Twitch, "twitch", "Twitch", "https://www.twitch.tv/", GenericDesktopUserAgent),
        new(LivePlatformType.PandaTV, "pandatv", "PandaTV", "https://www.pandalive.co.kr/", GenericDesktopUserAgent),
        new(LivePlatformType.Migu, "migu", "Migu", "https://www.miguvideo.com/", GenericDesktopUserAgent)
    ];

    private static readonly IReadOnlyDictionary<LivePlatformType, LivePlatformDefinition> DefinitionByType =
        Definitions.ToDictionary(static item => item.Type);

    private static readonly IReadOnlyDictionary<string, LivePlatformDefinition> DefinitionByKey =
        Definitions.ToDictionary(static item => item.Key, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<LivePlatformDefinition> All => Definitions;

    public static LivePlatformDefinition Get(LivePlatformType platformType)
    {
        if (!TryGet(platformType, out var definition))
        {
            throw new NotSupportedException($"Unsupported live platform: {platformType}.");
        }

        return definition;
    }

    public static bool TryGet(LivePlatformType platformType, out LivePlatformDefinition definition) =>
        DefinitionByType.TryGetValue(platformType, out definition!);

    public static bool TryGetByKey(string? key, out LivePlatformDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            definition = default!;
            return false;
        }

        return DefinitionByKey.TryGetValue(key.Trim(), out definition!);
    }

    public static string GetKey(LivePlatformType platformType) => Get(platformType).Key;

    public static string GetDisplayName(LivePlatformType platformType) =>
        TryGet(platformType, out var definition)
            ? definition.DisplayName
            : platformType.ToString();
}
