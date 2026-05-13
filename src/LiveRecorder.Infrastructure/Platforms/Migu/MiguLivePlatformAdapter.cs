using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Platforms.Common;

namespace LiveRecorder.Infrastructure.Platforms.Migu;

public sealed class MiguLivePlatformAdapter : PathBasedPageLivePlatformAdapterBase
{
    public MiguLivePlatformAdapter(PlatformHttpRequestService requestService)
        : base(requestService)
    {
    }

    public override LivePlatformType PlatformType => LivePlatformType.Migu;

    protected override IReadOnlyList<string> SupportedHosts => ["miguvideo.com"];

    protected override string PlatformRootUrl => "https://www.miguvideo.com/";
}
