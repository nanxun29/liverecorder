using System.Diagnostics;
using System.Text.RegularExpressions;
using LiveRecorder.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed partial class FfmpegService
{
    internal static readonly FfmpegRecoveryContext InitialRecoveryContext = new(
        FfmpegInputOptionProfile.Baseline,
        AttemptCount: 0,
        HasRetriedWithCompatibilityProfile: false,
        HasRetriedWithRefreshedStream: false,
        HasRetriedWithAlternateProtocol: false,
        UseCurlFallback: false,
        HasTriedCurlFallback: false,
        ForceSoftwareEncoder: false,
        HasRetriedWithSoftwareEncoder: false);

    internal static FfmpegRecoveryContext AdvanceRecoveryContext(
        FfmpegRecoveryContext current,
        FfmpegInputOptionProfile inputOptionProfile,
        string currentProtocol,
        string nextProtocol,
        bool refreshedStream = false) =>
        current with
        {
            InputOptionProfile = inputOptionProfile,
            UseCurlFallback = false,
            AttemptCount = current.AttemptCount + 1,
            HasRetriedWithRefreshedStream = current.HasRetriedWithRefreshedStream || refreshedStream,
            HasRetriedWithAlternateProtocol = current.HasRetriedWithAlternateProtocol ||
                !string.Equals(currentProtocol, nextProtocol, StringComparison.OrdinalIgnoreCase)
        };

    internal static bool ShouldImmediatelyFallbackFromHls(
        string selectedProtocol,
        bool hasHlsOverlongHeadersFailure) =>
        hasHlsOverlongHeadersFailure &&
        string.Equals(selectedProtocol, "hls", StringComparison.OrdinalIgnoreCase);

    internal static bool ShouldFallbackToCurl(
        string selectedProtocol,
        bool hasOverlongHeadersFailure,
        bool hasTriedCurlFallback) =>
        hasOverlongHeadersFailure &&
        !hasTriedCurlFallback &&
        string.Equals(selectedProtocol, "flv", StringComparison.OrdinalIgnoreCase);

    internal static FfmpegRecoveryContext PrepareRefreshedStreamRecoveryContext(
        FfmpegRecoveryContext current,
        string selectedProtocol,
        bool hasOverlongHeadersFailure)
    {
        var useCurlFallback = hasOverlongHeadersFailure &&
            string.Equals(selectedProtocol, "flv", StringComparison.OrdinalIgnoreCase);

        return current with
        {
            UseCurlFallback = useCurlFallback,
            HasTriedCurlFallback = current.HasTriedCurlFallback || useCurlFallback
        };
    }

    internal static bool ShouldApplyRuntimeFailureBackoff(
        RecordSessionStatus status,
        TimeSpan processRuntime) =>
        status == RecordSessionStatus.Failed && processRuntime < StableRuntimeResetThreshold;

    private async Task<RecoveryVideoEncoderSelection> ResolveVideoEncoderAsync(
        string ffmpegPath,
        bool forceSoftware,
        CancellationToken cancellationToken)
    {
        if (forceSoftware)
        {
            return RecoveryVideoEncoderSelection.Software;
        }

        if (_hasProbedRecoveryVideoEncoder)
        {
            return _cachedRecoveryVideoEncoder;
        }

        await _recoveryEncoderProbeGate.WaitAsync(cancellationToken);
        try
        {
            if (_hasProbedRecoveryVideoEncoder)
            {
                return _cachedRecoveryVideoEncoder;
            }

            IReadOnlyList<string> renderDevices = [];
            try
            {
                if (Directory.Exists("/dev/dri"))
                {
                    renderDevices = Directory.EnumerateFileSystemEntries("/dev/dri", "renderD*")
                        .OrderBy(static path => path)
                        .ToList();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "Unable to enumerate /dev/dri render devices for hardware encoding.");
            }

            var candidates = BuildIntelVideoEncoderCandidates(renderDevices);

            foreach (var candidate in candidates)
            {
                if (await ProbeRecoveryVideoEncoderAsync(ffmpegPath, candidate, cancellationToken))
                {
                    _cachedRecoveryVideoEncoder = candidate;
                    _hasProbedRecoveryVideoEncoder = true;
                    _logger.LogInformation(
                        "Video encoder probe selected {EncoderKind} using device {DevicePath}",
                        candidate.Kind,
                        candidate.DevicePath ?? "default");
                    await WriteVideoEncoderSelectionLogAsync(candidate, null, cancellationToken);
                    return candidate;
                }
            }

            _cachedRecoveryVideoEncoder = RecoveryVideoEncoderSelection.Software;
            _hasProbedRecoveryVideoEncoder = true;
            _logger.LogInformation("No usable Intel hardware video encoder was detected; libx264 will be used.");
            await WriteVideoEncoderSelectionLogAsync(
                _cachedRecoveryVideoEncoder,
                "No usable QSV or VAAPI encoder was detected.",
                cancellationToken);
            return _cachedRecoveryVideoEncoder;
        }
        finally
        {
            _recoveryEncoderProbeGate.Release();
        }
    }

    private async Task<bool> ProbeRecoveryVideoEncoderAsync(
        string ffmpegPath,
        RecoveryVideoEncoderSelection encoder,
        CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };

        foreach (var argument in BuildRecoveryEncoderProbeArgumentList(encoder))
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        try
        {
            if (!process.Start())
            {
                return false;
            }

            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));
            await process.WaitForExitAsync(timeoutCts.Token);
            await Task.WhenAll(outputTask, errorTask);
            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }
            }
            catch
            {
            }

            _logger.LogDebug(
                ex,
                "Recovery video encoder probe failed for {EncoderKind} using device {DevicePath}",
                encoder.Kind,
                encoder.DevicePath ?? "default");
            return false;
        }
    }

    internal static IReadOnlyList<RecoveryVideoEncoderSelection> BuildIntelVideoEncoderCandidates(
        IReadOnlyList<string> renderDevices) =>
        renderDevices
            .Select(devicePath => new RecoveryVideoEncoderSelection(RecoveryVideoEncoderKind.Qsv, devicePath))
            .Concat(renderDevices.Select(devicePath =>
                new RecoveryVideoEncoderSelection(RecoveryVideoEncoderKind.Vaapi, devicePath)))
            .ToArray();

    private async Task WriteVideoEncoderSelectionLogAsync(
        RecoveryVideoEncoderSelection encoder,
        string? reason,
        CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _serviceScopeFactory.CreateScope();
            var logService = scope.ServiceProvider.GetRequiredService<LiveRecorder.Application.Abstractions.Logging.ISystemLogService>();
            await logService.WriteAsync(
                Domain.Enums.SystemLogLevel.Info,
                "FFmpeg",
                encoder.Kind == RecoveryVideoEncoderKind.Software
                    ? "FFmpeg hardware encoding is unavailable; using libx264."
                    : $"FFmpeg hardware encoding selected {encoder.Kind}.",
                $"encoder={encoder.Kind}; device={encoder.DevicePath ?? "default"}; reason={reason ?? "probe succeeded"}",
                cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Unable to persist the FFmpeg encoder selection log.");
        }
    }

    private async Task WriteHardwareFallbackLogAsync(
        Guid recordTaskId,
        RecoveryVideoEncoderSelection encoder,
        string error,
        CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _serviceScopeFactory.CreateScope();
            var logService = scope.ServiceProvider.GetRequiredService<LiveRecorder.Application.Abstractions.Logging.ISystemLogService>();
            await logService.WriteAsync(
                Domain.Enums.SystemLogLevel.Warning,
                "FFmpeg",
                $"Hardware encoder {encoder.Kind} failed; retrying once with libx264.",
                $"encoder={encoder.Kind}; device={encoder.DevicePath ?? "default"}; error={error}",
                recordTaskId: recordTaskId,
                cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Unable to persist the FFmpeg hardware fallback log.");
        }
    }

    private void DisableVideoEncoder(RecoveryVideoEncoderSelection encoder)
    {
        if (encoder.Kind == RecoveryVideoEncoderKind.Software ||
            _cachedRecoveryVideoEncoder != encoder)
        {
            return;
        }

        _cachedRecoveryVideoEncoder = RecoveryVideoEncoderSelection.Software;
        _hasProbedRecoveryVideoEncoder = true;
        _logger.LogWarning(
            "Video encoder {EncoderKind} failed and was disabled until the service restarts.",
            encoder.Kind);
    }

    internal static IReadOnlyList<string> BuildRecoveryEncoderProbeArgumentList(
        RecoveryVideoEncoderSelection encoder)
    {
        var arguments = new List<string> { "-hide_banner", "-loglevel", "error" };
        AddRecoveryEncoderDeviceArguments(arguments, encoder);
        arguments.AddRange(["-f", "lavfi", "-i", "color=c=black:s=128x128:r=1", "-frames:v", "1"]);
        arguments.AddRange(BuildRecoveryVideoCodecArguments(encoder));
        arguments.AddRange(["-an", "-f", "null", "-"]);
        return arguments;
    }

    internal static IReadOnlyList<RecoverableRecorderSegment> DiscoverRecoverableSegments(
        string? outputPathPattern,
        RecordOutputFormat outputFormat,
        RecordSaveMode saveMode)
    {
        if (string.IsNullOrWhiteSpace(outputPathPattern) ||
            outputFormat != RecordOutputFormat.Mp4 ||
            saveMode != RecordSaveMode.Segmented ||
            !outputPathPattern.Contains("%05d", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var absoluteOutputPattern = NormalizeAbsolutePath(outputPathPattern);
        var recorderPattern = GetRecorderOutputPath(absoluteOutputPattern, outputFormat, saveMode);
        var directory = Path.GetDirectoryName(recorderPattern);
        var filePattern = Path.GetFileName(recorderPattern);
        if (string.IsNullOrWhiteSpace(directory) ||
            string.IsNullOrWhiteSpace(filePattern) ||
            !Directory.Exists(directory))
        {
            return [];
        }

        var tokenIndex = filePattern.IndexOf("%05d", StringComparison.OrdinalIgnoreCase);
        if (tokenIndex < 0)
        {
            return [];
        }

        var prefix = filePattern[..tokenIndex];
        var suffix = filePattern[(tokenIndex + 4)..];
        var matcher = new Regex(
            $"^{Regex.Escape(prefix)}(?<segment>[0-9]{{5}}){Regex.Escape(suffix)}$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        try
        {
            return Directory.EnumerateFiles(directory, $"{prefix}*{suffix}", SearchOption.TopDirectoryOnly)
                .Select(path => (Path: path, Match: matcher.Match(Path.GetFileName(path))))
                .Where(item => item.Match.Success && new FileInfo(item.Path).Length > 0)
                .Select(item => new
                {
                    RecorderPath = NormalizeAbsolutePath(item.Path),
                    SegmentIndex = int.Parse(item.Match.Groups["segment"].Value)
                })
                .Where(item => item.SegmentIndex > 0)
                .GroupBy(item => item.SegmentIndex)
                .Select(group => group.First())
                .OrderBy(item => item.SegmentIndex)
                .Select(item => new RecoverableRecorderSegment(
                    item.SegmentIndex,
                    item.RecorderPath,
                    NormalizeAbsolutePath(ResolveSegmentOutputPath(absoluteOutputPattern, saveMode, item.SegmentIndex))))
                .ToList();
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }
}

internal sealed record FfmpegRecoveryContext(
    FfmpegService.FfmpegInputOptionProfile InputOptionProfile,
    int AttemptCount,
    bool HasRetriedWithCompatibilityProfile,
    bool HasRetriedWithRefreshedStream,
    bool HasRetriedWithAlternateProtocol,
    bool UseCurlFallback,
    bool HasTriedCurlFallback,
    bool ForceSoftwareEncoder,
    bool HasRetriedWithSoftwareEncoder);

internal enum RecoveryVideoEncoderKind
{
    Software = 0,
    Nvenc = 1,
    Qsv = 2,
    Vaapi = 3
}

internal sealed record RecoveryVideoEncoderSelection(RecoveryVideoEncoderKind Kind, string? DevicePath)
{
    public static RecoveryVideoEncoderSelection Software { get; } = new(RecoveryVideoEncoderKind.Software, null);
}

internal sealed record RecoverableRecorderSegment(int SegmentIndex, string RecorderPath, string OutputPath);
