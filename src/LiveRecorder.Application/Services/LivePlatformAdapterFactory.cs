using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Services;

public sealed class LivePlatformAdapterFactory : ILivePlatformAdapterFactory
{
    private readonly IReadOnlyDictionary<LivePlatformType, ILivePlatformAdapter> _adapterByPlatform;
    private readonly IReadOnlyList<ILivePlatformAdapter> _adapters;

    public LivePlatformAdapterFactory(IEnumerable<ILivePlatformAdapter> adapters)
    {
        _adapters = adapters.ToList();
        _adapterByPlatform = _adapters.ToDictionary(static item => item.PlatformType);
    }

    public ILivePlatformAdapter GetByPlatform(LivePlatformType platformType)
    {
        if (!_adapterByPlatform.TryGetValue(platformType, out var adapter))
        {
            throw new NotSupportedException($"未找到平台适配器: {platformType}。");
        }

        return adapter;
    }

    public ILivePlatformAdapter GetByInput(string input)
    {
        var adapter = _adapters.FirstOrDefault(item => item.CanHandle(input));
        if (adapter is null)
        {
            throw new NotSupportedException("无法根据输入识别直播平台，请指定平台后重试。");
        }

        return adapter;
    }
}
