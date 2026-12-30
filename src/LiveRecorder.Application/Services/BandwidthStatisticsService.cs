using System.Text.Json;
using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Application.Services;

public sealed class BandwidthStatisticsService
{
    private const string BandwidthCategory = "Bandwidth";
    private const string SampleMessage = "bandwidth_sample";

    private readonly ISystemLogRepository _systemLogRepository;

    public BandwidthStatisticsService(ISystemLogRepository systemLogRepository)
    {
        _systemLogRepository = systemLogRepository;
    }

    public async Task<BandwidthTimelineDto?> GetSessionTimelineAsync(Guid recordSessionId, CancellationToken cancellationToken = default)
    {
        var bandwidthLogs = await _systemLogRepository.ListByWindowAsync(
            category: BandwidthCategory,
            message: SampleMessage,
            recordSessionId: recordSessionId,
            limit: 20000,
            cancellationToken: cancellationToken);

        if (bandwidthLogs.Count == 0)
        {
            return null;
        }

        var points = new List<BandwidthPointDto>(bandwidthLogs.Count);
        foreach (var entry in bandwidthLogs)
        {
            if (string.IsNullOrWhiteSpace(entry.Detail))
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(entry.Detail);
                long bytesDownloaded = 0;
                double? bitrateKbps = null;

                if (doc.RootElement.TryGetProperty("bytesDownloaded", out var bd) && bd.TryGetInt64(out var bv))
                    bytesDownloaded = bv;

                if (doc.RootElement.TryGetProperty("bitrateKbps", out var br) && br.TryGetDouble(out var bkv))
                    bitrateKbps = bkv;

                points.Add(new BandwidthPointDto
                {
                    Timestamp = entry.CreatedAt,
                    BytesDownloaded = bytesDownloaded,
                    BitrateKbps = bitrateKbps
                });
            }
            catch
            {
                // Skip malformed entries
            }
        }

        return new BandwidthTimelineDto
        {
            RecordSessionId = recordSessionId,
            Points = points
        };
    }

    public async Task<BandwidthSummaryDto?> GetDailySummaryAsync(DateOnly date, int utcOffsetMinutes, CancellationToken cancellationToken = default)
    {
        var normalizedOffsetMinutes = Math.Clamp(utcOffsetMinutes, -840, 840);
        var offset = TimeSpan.FromMinutes(normalizedOffsetMinutes);
        var localStart = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), offset);
        var windowStartUtc = localStart.ToUniversalTime();
        var windowEndExclusiveUtc = localStart.AddDays(1).ToUniversalTime();

        var bandwidthLogs = await _systemLogRepository.ListByWindowAsync(
            fromUtc: windowStartUtc,
            toUtcExclusive: windowEndExclusiveUtc,
            category: BandwidthCategory,
            message: SampleMessage,
            limit: 50000,
            cancellationToken: cancellationToken);

        if (bandwidthLogs.Count == 0)
        {
            return null;
        }

        var bitrates = new List<double>();
        var maxBytesByTask = new Dictionary<(Guid SessionId, Guid TaskId), long>();

        foreach (var entry in bandwidthLogs)
        {
            if (string.IsNullOrWhiteSpace(entry.Detail))
                continue;

            try
            {
                using var doc = JsonDocument.Parse(entry.Detail);
                if (doc.RootElement.TryGetProperty("bytesDownloaded", out var bd) && bd.TryGetInt64(out var bv) && bv > 0)
                {
                    var key = (entry.RecordSessionId ?? Guid.Empty, entry.RecordTaskId ?? Guid.Empty);
                    if (!maxBytesByTask.TryGetValue(key, out var existing) || bv > existing)
                    {
                        maxBytesByTask[key] = bv;
                    }
                }

                if (doc.RootElement.TryGetProperty("bitrateKbps", out var br) && br.TryGetDouble(out var bkv))
                {
                    bitrates.Add(bkv);
                }
            }
            catch
            {
                // Skip
            }
        }

        var totalBytes = maxBytesByTask.Values.Sum();
        var avgBitrate = bitrates.Count > 0 ? bitrates.Average() : 0;
        var peakBitrate = bitrates.Count > 0 ? bitrates.Max() : 0;

        return new BandwidthSummaryDto
        {
            TotalTrafficMB = totalBytes / (1024.0 * 1024.0),
            AverageBitrateKbps = avgBitrate,
            PeakBitrateKbps = peakBitrate
        };
    }
}
