namespace LiveRecorder.Application.Models.Cleanup;

public static class CleanupOperationKinds
{
    public const string Selected = "selected";

    public const string Conditional = "conditional";

    public const string Empty = "empty";

    public const string Retention = "retention";
}

public static class CleanupOperationStatuses
{
    public const string Queued = "queued";

    public const string Running = "running";

    public const string Completed = "completed";

    public const string Failed = "failed";

    public const string Cancelled = "cancelled";
}

public static class CleanupVideoFileConditions
{
    public const string Any = "any";

    public const string AllMissing = "allMissing";

    public const string AllPresent = "allPresent";
}

public sealed class CleanupOperationDto
{
    public Guid Id { get; init; }

    public required string Kind { get; init; }

    public required string Status { get; init; }

    public bool DeleteFiles { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? CompletedAt { get; init; }

    public int TotalSessionCount { get; init; }

    public int ProcessedSessionCount { get; init; }

    public int DeletedSessionCount { get; init; }

    public int DeletedTaskCount { get; init; }

    public int DeletedResultCount { get; init; }

    public int DeletedLogCount { get; init; }

    public int DeletedFileCount { get; init; }

    public int DeletedDanmakuFileCount { get; init; }

    public required IReadOnlyList<string> Warnings { get; init; }

    public string? ErrorMessage { get; init; }

    public DateTimeOffset? CancelRequestedAt { get; init; }

    public bool CanCancel { get; init; }
}
