using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Platforms.Common;

namespace LiveRecorder.Infrastructure.Platforms.PandaTV;

public sealed class PandaTvLivePlatformAdapter : PathBasedPageLivePlatformAdapterBase
{
    public PandaTvLivePlatformAdapter(PlatformHttpRequestService requestService)
        : base(requestService)
    {
    }

    public override LivePlatformType PlatformType => LivePlatformType.PandaTV;

    protected override IReadOnlyList<string> SupportedHosts => ["pandalive.co.kr"];

    protected override string PlatformRootUrl => "https://www.pandalive.co.kr/";
}
