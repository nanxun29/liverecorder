namespace LiveRecorder.Application.Models.RecordTasks;

public sealed class TranscodeTaskItemDto
{
    public required RecordTaskDto Task { get; init; }

    public RecordResultDto? Result { get; init; }

    public string? SourceFilePath { get; init; }

    public bool CanManualTranscode { get; init; }
}
