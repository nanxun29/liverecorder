using System.Text.Json;

namespace LiveRecorder.Application.Abstractions.Operations;

/// <summary>
/// Executes one kind of <c>OperationJob</c>. Implementations must honour the supplied
/// <see cref="CancellationToken"/> (cooperatively, at least between units of work) so that a
/// client issued cancel request really stops the work.
/// </summary>
public interface IOperationJobHandler
{
    string Kind { get; }

    Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken);
}

public sealed record OperationJobProgressSnapshot(
    double? ProgressCurrent,
    double? ProgressTotal,
    string? Stage,
    string? Message,
    string? ProgressUnit,
    IReadOnlyList<string> Warnings,
    string? ResultJson);

/// <summary>
/// Progress/result sink handed to a handler. Progress writes are throttled and non-blocking so
/// hot loops (ffmpeg progress callbacks) are never stalled by the database; the coordinator always
/// flushes the final state once the handler returns.
/// </summary>
public sealed class OperationJobExecutionContext
{
    private static readonly TimeSpan MinPersistInterval = TimeSpan.FromMilliseconds(300);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly Func<OperationJobProgressSnapshot, CancellationToken, Task> _persist;
    private readonly object _sync = new();
    private readonly List<string> _warnings = [];
    private double _current;
    private double _total;
    private string? _stage;
    private string? _message;
    private string? _unit;
    private string? _resultJson;
    private DateTimeOffset _lastPersistAt = DateTimeOffset.MinValue;
    private bool _persisting;
    private Task? _backgroundPersistTask;

    public OperationJobExecutionContext(
        Guid jobId,
        Guid? requestedByUserId,
        string payloadJson,
        Func<OperationJobProgressSnapshot, CancellationToken, Task> persist)
    {
        JobId = jobId;
        RequestedByUserId = requestedByUserId;
        PayloadJson = string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson;
        _persist = persist;
    }

    public Guid JobId { get; }

    public Guid? RequestedByUserId { get; }

    public string PayloadJson { get; }

    public TPayload? DeserializePayload<TPayload>() where TPayload : class
    {
        try
        {
            return JsonSerializer.Deserialize<TPayload>(PayloadJson, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Records progress. Never throws and never blocks on the database.</summary>
    public void Report(
        double? current = null,
        double? total = null,
        string? stage = null,
        string? message = null,
        string? unit = null)
    {
        lock (_sync)
        {
            if (current.HasValue)
            {
                _current = Math.Max(0, current.Value);
            }

            if (total.HasValue)
            {
                _total = Math.Max(0, total.Value);
            }

            if (_total > 0 && _current > _total)
            {
                _current = _total;
            }

            if (!string.IsNullOrWhiteSpace(stage))
            {
                _stage = stage.Trim();
            }

            if (!string.IsNullOrWhiteSpace(message))
            {
                _message = message.Trim();
            }

            if (!string.IsNullOrWhiteSpace(unit))
            {
                _unit = unit.Trim();
            }
        }

        TryPersistInBackground();
    }

    public void AddWarning(string warning)
    {
        if (string.IsNullOrWhiteSpace(warning))
        {
            return;
        }

        lock (_sync)
        {
            _warnings.Add(warning.Trim());
        }

        TryPersistInBackground(force: true);
    }

    public void SetResult(object? result)
    {
        lock (_sync)
        {
            _resultJson = result is null ? null : JsonSerializer.Serialize(result, JsonOptions);
        }

        TryPersistInBackground(force: true);
    }

    public OperationJobProgressSnapshot Snapshot()
    {
        lock (_sync)
        {
            return new OperationJobProgressSnapshot(
                _current,
                _total,
                _stage,
                _message,
                _unit,
                _warnings.ToArray(),
                _resultJson);
        }
    }

    /// <summary>Writes the current state synchronously (used to guarantee the final state is stored).</summary>
    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        Task? pendingBackgroundTask;
        lock (_sync)
        {
            pendingBackgroundTask = _backgroundPersistTask;
        }

        if (pendingBackgroundTask is not null)
        {
            try
            {
                await pendingBackgroundTask;
            }
            catch
            {
            }
        }

        await PersistSnapshotAsync(cancellationToken);
    }

    private async Task PersistSnapshotAsync(CancellationToken cancellationToken)
    {
        var snapshot = Snapshot();
        try
        {
            await _persist(snapshot, cancellationToken);
            lock (_sync)
            {
                _lastPersistAt = DateTimeOffset.UtcNow;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch
        {
            // Progress persistence must never fail a running job.
        }
    }

    private void TryPersistInBackground(bool force = false)
    {
        lock (_sync)
        {
            if (_persisting)
            {
                return;
            }

            if (!force && DateTimeOffset.UtcNow - _lastPersistAt < MinPersistInterval)
            {
                return;
            }

            _persisting = true;
            _backgroundPersistTask = Task.Run(async () =>
            {
                try
                {
                    await PersistSnapshotAsync(CancellationToken.None);
                }
                finally
                {
                    lock (_sync)
                    {
                        _persisting = false;
                        _backgroundPersistTask = null;
                    }
                }
            });
        }
    }
}
