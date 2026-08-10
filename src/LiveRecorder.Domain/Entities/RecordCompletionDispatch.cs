namespace LiveRecorder.Domain.Entities;

public sealed class RecordCompletionDispatch
{
    private RecordCompletionDispatch()
    {
    }

    public RecordCompletionDispatch(Guid recordTaskId, DateTimeOffset createdAt)
    {
        Id = Guid.NewGuid();
        RecordTaskId = recordTaskId;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
        NextAttemptAt = createdAt;
    }

    public Guid Id { get; private set; }
    public Guid RecordTaskId { get; private set; }
    public RecordTask? RecordTask { get; private set; }
    public bool ScriptDispatched { get; private set; }
    public bool UploadDispatched { get; private set; }
    public int AttemptCount { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? NextAttemptAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    public void MarkScriptDispatched(DateTimeOffset updatedAt)
    {
        ScriptDispatched = true;
        UpdatedAt = updatedAt;
        CompleteIfReady(updatedAt);
    }

    public void MarkUploadDispatched(DateTimeOffset updatedAt)
    {
        UploadDispatched = true;
        UpdatedAt = updatedAt;
        CompleteIfReady(updatedAt);
    }

    public void ScheduleRetry(string error, DateTimeOffset nextAttemptAt, DateTimeOffset updatedAt)
    {
        AttemptCount++;
        LastError = string.IsNullOrWhiteSpace(error) ? null : error.Trim();
        NextAttemptAt = nextAttemptAt;
        UpdatedAt = updatedAt;
    }

    public void MarkSkipped(string reason, DateTimeOffset updatedAt)
    {
        ScriptDispatched = true;
        UploadDispatched = true;
        LastError = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        NextAttemptAt = null;
        CompletedAt = updatedAt;
        UpdatedAt = updatedAt;
    }

    private void CompleteIfReady(DateTimeOffset updatedAt)
    {
        if (!ScriptDispatched || !UploadDispatched)
        {
            return;
        }

        LastError = null;
        NextAttemptAt = null;
        CompletedAt = updatedAt;
    }
}
