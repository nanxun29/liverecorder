namespace LiveRecorder.Application.Abstractions.Recording;

public interface ILiveRoomPollingSignal
{
    void RequestImmediatePoll(Guid liveRoomId, TimeSpan? delay = null);
}
