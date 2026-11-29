namespace LiveRecorder.Infrastructure.Services.Operations.Handlers;

/// <summary>Synchronous <see cref="IProgress{T}"/> adapter (no thread-pool hop, ordering preserved).</summary>
internal sealed class DelegatingProgress<T> : IProgress<T>
{
    private readonly Action<T> _callback;

    public DelegatingProgress(Action<T> callback)
    {
        _callback = callback;
    }

    public void Report(T value) => _callback(value);
}
