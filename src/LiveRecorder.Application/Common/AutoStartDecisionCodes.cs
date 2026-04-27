namespace LiveRecorder.Application.Common;

public static class AutoStartDecisionCodes
{
    public const string Started = "started";

    public const string SkippedDisabled = "skipped_disabled";

    public const string SkippedStorage = "skipped_storage";

    public const string SkippedActiveSession = "skipped_active_session";

    public const string SkippedOffline = "skipped_offline";

    public const string SkippedDebounce = "skipped_debounce";

    public const string FailedStartup = "failed_startup";

    public const string PollFailedTransient = "poll_failed_transient";

    public const string PollFailed = "poll_failed";
}
