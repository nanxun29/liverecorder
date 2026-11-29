using System.Collections.Concurrent;

namespace LiveRecorder.Infrastructure.Services.Operations;

/// <summary>
/// Maps a running background operation to the <see cref="CancellationTokenSource"/> that its handler
/// observes, so a client issued cancel request can interrupt work that is already in flight.
/// Shared by the generic operation queue and the cleanup operation queue.
/// </summary>
public sealed class OperationCancellationRegistry
{
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _sources = new();

    public OperationCancellationRegistration Register(Guid jobId)
    {
        var source = new CancellationTokenSource();
        _sources[jobId] = source;
        return new OperationCancellationRegistration(this, jobId, source);
    }

    public bool TryCancel(Guid jobId)
    {
        if (!_sources.TryGetValue(jobId, out var source))
        {
            return false;
        }

        try
        {
            source.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    private void Unregister(Guid jobId, CancellationTokenSource source)
    {
        if (_sources.TryGetValue(jobId, out var current) && ReferenceEquals(current, source))
        {
            _sources.TryRemove(jobId, out _);
        }

        try
        {
            source.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public sealed class OperationCancellationRegistration : IDisposable
    {
        private readonly OperationCancellationRegistry _registry;
        private readonly Guid _jobId;
        private readonly CancellationTokenSource _source;
        private bool _disposed;

        internal OperationCancellationRegistration(
            OperationCancellationRegistry registry,
            Guid jobId,
            CancellationTokenSource source)
        {
            _registry = registry;
            _jobId = jobId;
            _source = source;
        }

        public CancellationToken Token => _source.Token;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _registry.Unregister(_jobId, _source);
        }
    }
}
