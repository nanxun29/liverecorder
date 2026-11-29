using System.Collections.Concurrent;
using System.Threading.Channels;
using LiveRecorder.Application.Models.Operations;

namespace LiveRecorder.Infrastructure.Services.Operations;

/// <summary>
/// In-process fan-out of operation job state changes to connected SSE clients, so the frontend and
/// the mobile app can follow long operations without hammering the REST polling endpoints.
/// </summary>
public sealed class OperationJobBroadcaster
{
    private const int SubscriberCapacity = 128;
    private readonly ConcurrentDictionary<Guid, Channel<OperationJobDto>> _subscribers = new();

    public OperationJobSubscription Subscribe()
    {
        var channel = Channel.CreateBounded<OperationJobDto>(new BoundedChannelOptions(SubscriberCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

        var id = Guid.NewGuid();
        _subscribers[id] = channel;
        return new OperationJobSubscription(this, id, channel);
    }

    public void Publish(OperationJobDto job)
    {
        foreach (var channel in _subscribers.Values)
        {
            channel.Writer.TryWrite(job);
        }
    }

    private void Unsubscribe(Guid id)
    {
        if (_subscribers.TryRemove(id, out var channel))
        {
            channel.Writer.TryComplete();
        }
    }

    public sealed class OperationJobSubscription : IDisposable
    {
        private readonly OperationJobBroadcaster _broadcaster;
        private readonly Guid _id;
        private bool _disposed;

        internal OperationJobSubscription(
            OperationJobBroadcaster broadcaster,
            Guid id,
            Channel<OperationJobDto> channel)
        {
            _broadcaster = broadcaster;
            _id = id;
            Channel = channel;
        }

        public Channel<OperationJobDto> Channel { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _broadcaster.Unsubscribe(_id);
        }
    }
}
