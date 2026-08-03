using LiveRecorder.Application.Abstractions.Recording;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class FfmpegShutdownHostedService : IHostedService
{
    private static readonly TimeSpan GracefulTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ForceKillTimeout = TimeSpan.FromSeconds(10);
    private readonly IFfmpegService _ffmpegService;
    private readonly ILogger<FfmpegShutdownHostedService> _logger;

    public FfmpegShutdownHostedService(
        IFfmpegService ffmpegService,
        ILogger<FfmpegShutdownHostedService> logger)
    {
        _ffmpegService = ffmpegService;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Stopping active recording and post-processing child processes.");
        var stopped = await _ffmpegService.StopAllAndWaitAsync(
            GracefulTimeout,
            ForceKillTimeout,
            cancellationToken);
        _logger.LogInformation("Recording shutdown coordination completed for {SessionCount} sessions.", stopped);
    }
}
