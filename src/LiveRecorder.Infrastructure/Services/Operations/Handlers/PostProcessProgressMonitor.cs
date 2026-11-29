using LiveRecorder.Application.Abstractions.Recording;

namespace LiveRecorder.Infrastructure.Services.Operations.Handlers;

/// <summary>
/// Mirrors the live ffmpeg post-process state (stage + percentage) of a record task into the
/// operation job, so the client sees real progress while the work is awaited.
/// </summary>
internal static class PostProcessProgressMonitor
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(700);

    public static async Task MonitorAsync(
        IFfmpegService ffmpegService,
        Guid recordTaskId,
        Action<double?, string?, string?> report,
        string fallbackStage,
        Task work,
        CancellationToken cancellationToken)
    {
        while (!work.IsCompleted)
        {
            try
            {
                var states = ffmpegService.GetTaskRuntimeStates([recordTaskId]);
                if (states.TryGetValue(recordTaskId, out var state))
                {
                    report(
                        state.ProgressPercent,
                        state.Stage ?? fallbackStage,
                        state.Detail);
                }
            }
            catch
            {
                // Progress is best effort only.
            }

            var delay = Task.Delay(PollInterval, cancellationToken);
            await Task.WhenAny(work, delay);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}
