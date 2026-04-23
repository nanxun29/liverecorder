namespace LiveRecorder.Domain.Enums;

public enum RecordTaskStatus
{
    Pending = 0,
    Starting = 1,
    Running = 2,
    Stopping = 3,
    Completed = 4,
    Failed = 5,
    Stopped = 6,
    Processing = 7
}
