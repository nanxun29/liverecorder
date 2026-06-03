namespace LiveRecorder.Application.Models.RecordTasks;

/// <summary>
/// Bandwidth summary statistics.
/// </summary>
public sealed class BandwidthSummaryDto
{
    public double TotalTrafficMB { get; init; }
    public double AverageBitrateKbps { get; init; }
    public double PeakBitrateKbps { get; init; }
}

/// <summary>
/// Bandwidth timeline for a recording session.
/// </summary>
public sealed class BandwidthTimelineDto
{
    public Guid RecordSessionId { get; init; }
    public required IReadOnlyList<BandwidthPointDto> Points { get; init; }
}

/// <summary>
/// A single bandwidth sample point in time.
/// </summary>
public sealed class BandwidthPointDto
{
    public DateTimeOffset Timestamp { get; init; }
    public long BytesDownloaded { get; init; }
    public double? BitrateKbps { get; init; }
}
