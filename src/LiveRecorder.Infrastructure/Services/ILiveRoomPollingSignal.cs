namespace LiveRecorder.Infrastructure.Services;

public interface ILiveRoomPollingSignal
{
    void RequestImmediatePoll(Guid liveRoomId, TimeSpan? delay = null);
}
