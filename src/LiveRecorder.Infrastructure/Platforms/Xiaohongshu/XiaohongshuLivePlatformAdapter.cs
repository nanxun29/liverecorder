using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Platforms.Common;

namespace LiveRecorder.Infrastructure.Platforms.Xiaohongshu;

public sealed class XiaohongshuLivePlatformAdapter : PathBasedPageLivePlatformAdapterBase
{
    public XiaohongshuLivePlatformAdapter(PlatformHttpRequestService requestService)
        : base(requestService)
    {
    }

    public override LivePlatformType PlatformType => LivePlatformType.Xiaohongshu;

    protected override IReadOnlyList<string> SupportedHosts => ["xiaohongshu.com", "xhslink.com"];

    protected override string PlatformRootUrl => "https://www.xiaohongshu.com/";
}
