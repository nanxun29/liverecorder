using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Services;

public sealed class LiveDanmakuAdapterFactory : ILiveDanmakuAdapterFactory
{
    private readonly IReadOnlyDictionary<LivePlatformType, ILiveDanmakuAdapter> _adapterByPlatform;

    public LiveDanmakuAdapterFactory(IEnumerable<ILiveDanmakuAdapter> adapters)
    {
        _adapterByPlatform = adapters.ToDictionary(static item => item.PlatformType);
    }

    public ILiveDanmakuAdapter GetByPlatform(LivePlatformType platformType)
    {
        if (!_adapterByPlatform.TryGetValue(platformType, out var adapter))
        {
            throw new NotSupportedException($"No danmaku adapter is registered for platform {platformType}.");
        }

        return adapter;
    }

    public ILiveDanmakuAdapter? TryGetByPlatform(LivePlatformType platformType) =>
        _adapterByPlatform.TryGetValue(platformType, out var adapter) ? adapter : null;
}
