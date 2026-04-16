namespace LiveRecorder.Domain.Enums;

public enum RecordSessionStatus
{
    Pending = 0,
    Starting = 1,
    Running = 2,
    Stopping = 3,
    Completed = 4,
    Failed = 5,
    Stopped = 6
}
