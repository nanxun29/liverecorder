using System.Text.RegularExpressions;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Platforms.Common;

namespace LiveRecorder.Infrastructure.Platforms.Kuaishou;

public sealed class KuaishouLivePlatformAdapter : PathBasedPageLivePlatformAdapterBase
{
    public KuaishouLivePlatformAdapter(PlatformHttpRequestService requestService)
        : base(requestService)
    {
    }

    public override LivePlatformType PlatformType => LivePlatformType.Kuaishou;

    protected override IReadOnlyList<string> SupportedHosts => ["live.kuaishou.com", "v.kuaishou.com"];

    protected override string PlatformRootUrl => "https://live.kuaishou.com/";

    protected override string? ExtractAnchorName(string html)
    {
        var title = ExtractTitle(html);
        if (string.IsNullOrWhiteSpace(title))
        {
            return base.ExtractAnchorName(html);
        }

        var match = Regex.Match(title, @"^(?<name>.+?)(?:的直播|直播中| - 快手直播)", RegexOptions.CultureInvariant);
        return match.Success ? match.Groups["name"].Value.Trim() : base.ExtractAnchorName(html);
    }
}
