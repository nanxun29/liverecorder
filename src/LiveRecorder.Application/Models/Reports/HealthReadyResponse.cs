namespace LiveRecorder.Application.Models.Reports;

public sealed class HealthReadyResponse
{
    public string Status { get; set; } = "ready";
    public DateTimeOffset Timestamp { get; set; }
    public DatabaseHealthStatus Database { get; set; } = new();
}

public sealed class DatabaseHealthStatus
{
    public bool Reachable { get; set; }
    public string? Reason { get; set; }
    public int ConsecutiveFailures { get; set; }
}
