namespace LiveRecorder.Application.Abstractions.Recording;

public interface IRecordingStartLock
{
    Task<IAsyncDisposable> AcquireAsync(Guid liveRoomId, CancellationToken cancellationToken = default);
}
