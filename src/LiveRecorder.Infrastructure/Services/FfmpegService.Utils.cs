using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Domain.Entities;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed partial class FfmpegService
{
    private const string LowStoragePauseErrorPrefix = "MP4 finalization paused because there is not enough temporary disk space.";
    private const string ShutdownFinalizationPauseErrorPrefix = "MP4 finalization paused because the application is shutting down.";
    internal const string CancelledFinalizeError = "MP4 finalization was cancelled by the user.";
    private const string RecorderSegmentsManifestSuffix = ".segments.json";
    private static readonly TimeSpan Mp4FinalizeInactivityTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Mp4FinalizePollInterval = TimeSpan.FromSeconds(1);

    private async Task<(string OutputPath, string? ErrorMessage)> TryFinalizeMp4Async(
        string ffmpegPath,
        int maxConcurrentTranscodeTasks,
        int mp4FinalizeTimeoutMinutes,
        Guid recordSessionId,
        Guid recordTaskId,
        IReadOnlyList<string> sourcePaths,
        string targetPath,
        double? expectedDurationSeconds,
        string? segmentsManifestPath,
        CancellationToken cancellationToken,
        Action<double?, string?>? onProgress = null)
    {
        using var postProcessLinkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            GetPostProcessCancellationToken(recordTaskId));
        using var shutdownLinkedCts = CancellationTokenSource.CreateLinkedTokenSource(postProcessLinkedCts.Token, _shutdownCts.Token);
        cancellationToken = shutdownLinkedCts.Token;
        var normalizedSourcePaths = sourcePaths
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Select(NormalizeAbsolutePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (normalizedSourcePaths.Length == 0 || normalizedSourcePaths.Any(path => !File.Exists(path)))
        {
            return (
                File.Exists(targetPath) ? targetPath : normalizedSourcePaths.FirstOrDefault() ?? targetPath,
                "One or more intermediate recording files were not found for MP4 finalization.");
        }

        var tempPath = Path.Combine(
            Path.GetDirectoryName(targetPath)!,
            $"{Path.GetFileNameWithoutExtension(targetPath)}.remux{Path.GetExtension(targetPath)}");

        if (File.Exists(tempPath))
        {
            File.Delete(tempPath);
        }

        async Task<string?> GetLowStoragePauseMessageAsync()
        {
            using var storageScope = _serviceScopeFactory.CreateScope();
            var settingsService = storageScope.ServiceProvider.GetRequiredService<LiveRecorder.Application.Abstractions.Settings.ISystemSettingsService>();
            var settings = await settingsService.GetAsync(cancellationToken);
            var sourceSizeBytes = normalizedSourcePaths.Sum(path => new FileInfo(path).Length);
            var storageCheck = _storageGuardService.CheckCanFinalize(settings, sourceSizeBytes);
            return !storageCheck.HasEnoughSpace
                ? $"{LowStoragePauseErrorPrefix} {storageCheck.Message}"
                : null;
        }

        var lowStoragePauseMessage = await GetLowStoragePauseMessageAsync();
        if (!string.IsNullOrWhiteSpace(lowStoragePauseMessage))
        {
            SetPostProcessState(recordSessionId, recordTaskId, "Paused: Low storage", null, lowStoragePauseMessage);
            return (normalizedSourcePaths[0], lowStoragePauseMessage);
        }

        SetPostProcessState(
            recordSessionId,
            recordTaskId,
            "Queued",
            null,
            $"Waiting for an available ffmpeg transcode slot (max {Math.Clamp(maxConcurrentTranscodeTasks, 1, 16)}).");

        using var transcodeSlot = await AcquireTranscodeSlotAsync(maxConcurrentTranscodeTasks, cancellationToken);

        lowStoragePauseMessage = await GetLowStoragePauseMessageAsync();
        if (!string.IsNullOrWhiteSpace(lowStoragePauseMessage))
        {
            SetPostProcessState(recordSessionId, recordTaskId, "Paused: Low storage", null, lowStoragePauseMessage);
            return (normalizedSourcePaths[0], lowStoragePauseMessage);
        }

        var stderrLines = new Queue<string>();
        var progressSync = new object();
        double? processedSeconds = null;
        double? lastReportedProgressPercent = null;
        string? lastReportedStage = null;
        string? lastReportedDetail = null;
        var attemptStartedAt = DateTimeOffset.UtcNow;
        var activeStage = "Finalizing MP4";
        var maxDuration = TimeSpan.FromMinutes(Math.Clamp(mp4FinalizeTimeoutMinutes, 1, 1440));
        long lastActivityTicks = attemptStartedAt.UtcTicks;

        void TouchActivity()
        {
            System.Threading.Interlocked.Exchange(ref lastActivityTicks, DateTimeOffset.UtcNow.UtcTicks);
        }

        void ReportProgress(double? seconds, string? stageOverride = null)
        {
            lock (progressSync)
            {
                TouchActivity();
                if (seconds.HasValue)
                {
                    processedSeconds = seconds;
                }

                double? progressPercent = null;
                string? detail = null;

                if (expectedDurationSeconds.HasValue && expectedDurationSeconds.Value > 0 && processedSeconds.HasValue)
                {
                    progressPercent = Math.Clamp(processedSeconds.Value / expectedDurationSeconds.Value * 100d, 0d, 99d);
                    detail = $"Processed {processedSeconds.Value:F1}s / {expectedDurationSeconds.Value:F1}s";
                }
                else if (processedSeconds.HasValue)
                {
                    detail = $"Processed {processedSeconds.Value:F1}s";
                }

                var effectiveStage = stageOverride ?? activeStage;
                var normalizedProgressPercent = progressPercent.HasValue
                    ? Math.Round(progressPercent.Value, 1, MidpointRounding.AwayFromZero)
                    : (double?)null;
                var effectiveDetail = detail ?? $"Optimizing MP4 index for {Path.GetFileName(targetPath)}";

                if (string.Equals(effectiveStage, lastReportedStage, StringComparison.Ordinal) &&
                    string.Equals(effectiveDetail, lastReportedDetail, StringComparison.Ordinal) &&
                    Nullable.Equals(normalizedProgressPercent, lastReportedProgressPercent))
                {
                    return;
                }

                lastReportedStage = effectiveStage;
                lastReportedDetail = effectiveDetail;
                lastReportedProgressPercent = normalizedProgressPercent;
                SetPostProcessState(
                    recordSessionId,
                    recordTaskId,
                    effectiveStage,
                    normalizedProgressPercent,
                    effectiveDetail);
                onProgress?.Invoke(normalizedProgressPercent, effectiveDetail);
            }
        }

        string? GetErrorDetail()
        {
            lock (stderrLines)
            {
                return stderrLines.Count == 0 ? null : string.Join(" | ", stderrLines);
            }
        }

        void ClearErrorDetail()
        {
            lock (stderrLines)
            {
                stderrLines.Clear();
            }
        }

        async Task<string?> RunFinalizeAttemptAsync(
            Mp4FinalizeStrategy strategy,
            string stage,
            string detail,
            RecoveryVideoEncoderSelection? videoEncoder = null)
        {
            videoEncoder ??= RecoveryVideoEncoderSelection.Software;
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }

            ClearErrorDetail();
            activeStage = stage;
            processedSeconds = null;
            lastReportedProgressPercent = null;
            lastReportedStage = null;
            lastReportedDetail = null;
            attemptStartedAt = DateTimeOffset.UtcNow;
            System.Threading.Interlocked.Exchange(ref lastActivityTicks, attemptStartedAt.UtcTicks);

            SetPostProcessState(recordSessionId, recordTaskId, stage, 0, detail);

            var concatInputPath = normalizedSourcePaths.Length > 1
                ? await WriteFfconcatInputAsync(targetPath, recordTaskId, normalizedSourcePaths, cancellationToken)
                : null;

            using var finalizeProcess = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                }
            };

            foreach (var argument in BuildMp4FinalizeArgumentList(
                         concatInputPath ?? normalizedSourcePaths[0],
                         tempPath,
                         strategy,
                         concatInputPath is not null,
                         videoEncoder))
            {
                finalizeProcess.StartInfo.ArgumentList.Add(argument);
            }

            finalizeProcess.OutputDataReceived += (_, args) =>
            {
                if (string.IsNullOrWhiteSpace(args.Data))
                {
                    return;
                }

                TouchActivity();

                if (TryParseFfmpegProgressSeconds(args.Data, out var seconds))
                {
                    ReportProgress(seconds);
                    return;
                }

                if (args.Data.StartsWith("progress=", StringComparison.OrdinalIgnoreCase))
                {
                    ReportProgress(processedSeconds);
                }
            };

            finalizeProcess.ErrorDataReceived += (_, args) =>
            {
                if (string.IsNullOrWhiteSpace(args.Data))
                {
                    return;
                }

                TouchActivity();
                _logger.LogDebug("ffmpeg-postprocess[{RecordTaskId}] {Line}", recordTaskId, args.Data);
                lock (stderrLines)
                {
                    stderrLines.Enqueue(args.Data.Trim());
                    while (stderrLines.Count > 10)
                    {
                        stderrLines.Dequeue();
                    }
                }
            };

            try
            {
                finalizeProcess.Start();
                _postProcessProcesses[recordTaskId] = finalizeProcess;
                finalizeProcess.BeginOutputReadLine();
                finalizeProcess.BeginErrorReadLine();

                while (!finalizeProcess.HasExited)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var now = DateTimeOffset.UtcNow;
                    var lastActivityAt = new DateTimeOffset(System.Threading.Interlocked.Read(ref lastActivityTicks), TimeSpan.Zero);
                    if (now - attemptStartedAt > maxDuration)
                    {
                        throw new TimeoutException($"MP4 finalization exceeded the maximum allowed duration of {maxDuration.TotalMinutes:F0} minutes.");
                    }

                    if (now - lastActivityAt > Mp4FinalizeInactivityTimeout)
                    {
                        throw new TimeoutException($"MP4 finalization did not report progress for more than {Mp4FinalizeInactivityTimeout.TotalMinutes:F0} minutes.");
                    }

                    await Task.Delay(Mp4FinalizePollInterval, cancellationToken);
                }

                await finalizeProcess.WaitForExitAsync(cancellationToken);
            }
            catch (TimeoutException ex)
            {
                TryKillAndWaitProcess(finalizeProcess, recordTaskId, "Timed-out MP4 finalization");
                return ex.Message;
            }
            catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested)
            {
                TryKillAndWaitProcess(finalizeProcess, recordTaskId, "Shutdown-interrupted MP4 finalization");
                return ShutdownFinalizationPauseErrorPrefix;
            }
            catch (OperationCanceledException)
            {
                TryKillAndWaitProcess(finalizeProcess, recordTaskId, "Cancelled MP4 finalization");
                return CancelledFinalizeError;
            }
            catch (Exception ex)
            {
                TryKillAndWaitProcess(finalizeProcess, recordTaskId, "Failed MP4 finalization");
                return ex.Message;
            }
            finally
            {
                _postProcessProcesses.TryRemove(recordTaskId, out _);
                if (!string.IsNullOrWhiteSpace(concatInputPath) && File.Exists(concatInputPath))
                {
                    try { File.Delete(concatInputPath); } catch { }
                }
            }

            if (finalizeProcess.ExitCode == 0 && File.Exists(tempPath))
            {
                return null;
            }

            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }

            return GetErrorDetail() ?? $"ffmpeg exited with code {finalizeProcess.ExitCode}.";
        }

        var movedOutput = false;
        try
        {
            var finalizationError = await RunFinalizeAttemptAsync(
                Mp4FinalizeStrategy.StreamCopy,
                "Finalizing MP4",
                $"Optimizing MP4 index for {Path.GetFileName(targetPath)}");

            if (IsNoSpaceLeftError(finalizationError))
            {
                finalizationError = $"{LowStoragePauseErrorPrefix} {finalizationError}";
            }

            if (!string.IsNullOrWhiteSpace(finalizationError) && IsRepairableMp4FinalizeError(finalizationError))
            {
                var videoEncoder = await ResolveVideoEncoderAsync(ffmpegPath, forceSoftware: false, cancellationToken);
                var repairError = await RunFinalizeAttemptAsync(
                    Mp4FinalizeStrategy.RepairTranscode,
                    "Repairing MP4",
                    $"Repairing stream metadata for {Path.GetFileName(targetPath)} with {videoEncoder.Kind}",
                    videoEncoder);

                if (!string.IsNullOrWhiteSpace(repairError) &&
                    videoEncoder.Kind != RecoveryVideoEncoderKind.Software &&
                    IsHardwareEncoderFailureLine(repairError))
                {
                    DisableVideoEncoder(videoEncoder);
                    await WriteHardwareFallbackLogAsync(recordTaskId, videoEncoder, repairError, cancellationToken);
                    repairError = await RunFinalizeAttemptAsync(
                        Mp4FinalizeStrategy.RepairTranscode,
                        "Repairing MP4",
                        $"Hardware encoding failed; retrying {Path.GetFileName(targetPath)} with libx264",
                        RecoveryVideoEncoderSelection.Software);
                }

                finalizationError = string.IsNullOrWhiteSpace(repairError)
                    ? null
                    : IsNoSpaceLeftError(repairError)
                        ? $"{LowStoragePauseErrorPrefix} {repairError}"
                        : $"{finalizationError} | fallback repair failed: {repairError}";
            }

            if (string.IsNullOrWhiteSpace(finalizationError) && File.Exists(tempPath))
            {
                ReportProgress(expectedDurationSeconds, "Writing MP4 index");
                if (File.Exists(targetPath))
                {
                    File.Replace(tempPath, targetPath, null, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(tempPath, targetPath);
                }

                movedOutput = true;

                foreach (var sourcePath in normalizedSourcePaths)
                {
                    if (!string.Equals(sourcePath, targetPath, StringComparison.OrdinalIgnoreCase) && File.Exists(sourcePath))
                    {
                        try
                        {
                            File.Delete(sourcePath);
                        }
                        catch (Exception deleteEx)
                        {
                            _logger.LogWarning(deleteEx, "Failed to delete source segment {SourcePath} after MP4 finalization for task {RecordTaskId}", sourcePath, recordTaskId);
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(segmentsManifestPath) && File.Exists(segmentsManifestPath))
                {
                    try
                    {
                        File.Delete(segmentsManifestPath);
                    }
                    catch (Exception deleteEx)
                    {
                        _logger.LogWarning(deleteEx, "Failed to delete segments manifest {ManifestPath} after MP4 finalization for task {RecordTaskId}", segmentsManifestPath, recordTaskId);
                    }
                }

                SetPostProcessState(recordSessionId, recordTaskId, "Completed", 100, "MP4 seek index is ready");
                return (targetPath, null);
            }

            var fallbackPath = File.Exists(targetPath) ? targetPath : normalizedSourcePaths[0];
            string? errorDetail;
            lock (stderrLines)
            {
                errorDetail = stderrLines.Count == 0 ? null : string.Join(" | ", stderrLines);
            }

            return (
                fallbackPath,
                string.IsNullOrWhiteSpace(finalizationError ?? errorDetail)
                    ? "The MP4 file could not be finalized into a seekable output."
                    : $"The MP4 file could not be finalized into a seekable output. {finalizationError ?? errorDetail}");
        }
        finally
        {
            if (!movedOutput && File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }

    private void TryKillAndWaitProcess(Process process, Guid recordTaskId, string context)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
                process.WaitForExit(3000);
            }
        }
        catch (Exception killEx)
        {
            _logger.LogWarning(killEx, "{Context} process could not be killed for task {RecordTaskId}", context, recordTaskId);
        }
    }

    private async Task<(string OutputPath, string? ErrorMessage)> TryFinalizeTaskOutputAsync(
        string ffmpegPath,
        int maxConcurrentTranscodeTasks,
        int mp4FinalizeTimeoutMinutes,
        RecordSession recordSession,
        RecordTask recordTask,
        double? expectedDurationSeconds,
        CancellationToken cancellationToken = default)
        => await TryFinalizeTaskOutputAsync(
            ffmpegPath,
            maxConcurrentTranscodeTasks,
            mp4FinalizeTimeoutMinutes,
            recordSession,
            recordTask,
            expectedDurationSeconds,
            recorderSegmentPaths: null,
            cancellationToken);

    private async Task<(string OutputPath, string? ErrorMessage)> TryFinalizeTaskOutputAsync(
        string ffmpegPath,
        int maxConcurrentTranscodeTasks,
        int mp4FinalizeTimeoutMinutes,
        RecordSession recordSession,
        RecordTask recordTask,
        double? expectedDurationSeconds,
        IReadOnlyList<string>? recorderSegmentPaths,
        CancellationToken cancellationToken = default)
    {
        var fallbackOutputPath = recordTask.OutputFilePath ?? string.Empty;
        if (recordSession.OutputFormat != RecordOutputFormat.Mp4)
        {
            return (fallbackOutputPath, null);
        }

        if (recordSession.SaveMode == RecordSaveMode.SingleFile)
        {
            if (string.IsNullOrWhiteSpace(recordSession.OutputPathPattern))
            {
                return (fallbackOutputPath, null);
            }

            var finalOutputPath = NormalizeAbsolutePath(recordSession.OutputPathPattern);
            var recorderOutputPath = GetRecorderOutputPath(finalOutputPath, recordSession.OutputFormat, recordSession.SaveMode);
            if (!File.Exists(recorderOutputPath))
            {
                return (File.Exists(finalOutputPath) ? finalOutputPath : fallbackOutputPath, null);
            }

            return await TryFinalizeMp4Async(
                ffmpegPath,
                maxConcurrentTranscodeTasks,
                mp4FinalizeTimeoutMinutes,
                recordSession.Id,
                recordTask.Id,
                [recorderOutputPath],
                finalOutputPath,
                expectedDurationSeconds,
                segmentsManifestPath: null,
                cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(recordTask.OutputFilePath))
        {
            return (fallbackOutputPath, null);
        }

        var finalSegmentOutputPath = NormalizeAbsolutePath(recordTask.OutputFilePath);
        var normalizedRecorderSegmentPaths = recorderSegmentPaths?
            .Where(static item => !string.IsNullOrWhiteSpace(item))
            .Select(NormalizeAbsolutePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(File.Exists)
            .ToArray();

        if (normalizedRecorderSegmentPaths is null || normalizedRecorderSegmentPaths.Length == 0)
        {
            var manifestSegments = ReadRecorderSegmentsManifest(finalSegmentOutputPath)
                .Where(File.Exists)
                .ToArray();
            normalizedRecorderSegmentPaths = manifestSegments.Length > 0
                ? manifestSegments
                :
                [
                    NormalizeAbsolutePath(
                        GetRecorderOutputPath(finalSegmentOutputPath, recordSession.OutputFormat, recordSession.SaveMode))
                ];
        }

        normalizedRecorderSegmentPaths = normalizedRecorderSegmentPaths
            .Where(File.Exists)
            .ToArray();
        if (normalizedRecorderSegmentPaths.Length == 0)
        {
            return (File.Exists(finalSegmentOutputPath) ? finalSegmentOutputPath : recordTask.OutputFilePath, null);
        }

        var candidateManifestPath = GetRecorderSegmentsManifestPath(finalSegmentOutputPath);
        string? segmentsManifestPath = File.Exists(candidateManifestPath) ? candidateManifestPath : null;
        if (normalizedRecorderSegmentPaths.Length > 1)
        {
            segmentsManifestPath = candidateManifestPath;
            await WriteRecorderSegmentsManifestAsync(
                segmentsManifestPath,
                finalSegmentOutputPath,
                normalizedRecorderSegmentPaths,
                cancellationToken);
        }

        return await TryFinalizeMp4Async(
            ffmpegPath,
            maxConcurrentTranscodeTasks,
            mp4FinalizeTimeoutMinutes,
            recordSession.Id,
            recordTask.Id,
            normalizedRecorderSegmentPaths,
            finalSegmentOutputPath,
            expectedDurationSeconds,
            segmentsManifestPath,
            cancellationToken);
    }

    private static string GetRecorderSegmentsManifestPath(string finalOutputPath) =>
        $"{NormalizeAbsolutePath(finalOutputPath)}{RecorderSegmentsManifestSuffix}";

    private static async Task WriteRecorderSegmentsManifestAsync(
        string manifestPath,
        string finalOutputPath,
        IReadOnlyList<string> recorderSegmentPaths,
        CancellationToken cancellationToken)
    {
        var payload = new RecorderSegmentsManifest(
            NormalizeAbsolutePath(finalOutputPath),
            recorderSegmentPaths.Select(NormalizeAbsolutePath).ToArray(),
            DateTimeOffset.UtcNow);
        var temporaryPath = $"{manifestPath}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(payload), Encoding.UTF8, cancellationToken);
        File.Move(temporaryPath, manifestPath, overwrite: true);
    }

    internal static IReadOnlyList<string> ReadRecorderSegmentsManifest(string finalOutputPath)
    {
        var manifestPath = GetRecorderSegmentsManifestPath(finalOutputPath);
        if (!File.Exists(manifestPath))
        {
            return [];
        }

        try
        {
            var manifest = JsonSerializer.Deserialize<RecorderSegmentsManifest>(File.ReadAllText(manifestPath));
            return manifest?.SourcePaths
                .Where(static path => !string.IsNullOrWhiteSpace(path))
                .Select(NormalizeAbsolutePath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(File.Exists)
                .ToArray() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
        catch (IOException)
        {
            return [];
        }
    }

    private static async Task<string> WriteFfconcatInputAsync(
        string targetPath,
        Guid recordTaskId,
        IReadOnlyList<string> sourcePaths,
        CancellationToken cancellationToken)
    {
        var concatPath = Path.Combine(
            Path.GetDirectoryName(targetPath)!,
            $".{Path.GetFileName(targetPath)}.{recordTaskId:N}.ffconcat");
        var content = new StringBuilder("ffconcat version 1.0\n");
        foreach (var sourcePath in sourcePaths)
        {
            content.Append("file '")
                .Append(NormalizeAbsolutePath(sourcePath)
                    .Replace("\\", "\\\\", StringComparison.Ordinal)
                    .Replace("'", "\\'", StringComparison.Ordinal))
                .Append("'\n");
        }

        await File.WriteAllTextAsync(concatPath, content.ToString(), Encoding.UTF8, cancellationToken);
        return concatPath;
    }

    internal static IReadOnlyList<string> BuildMp4FinalizeArgumentList(
        string sourcePath,
        string targetPath,
        Mp4FinalizeStrategy strategy,
        bool useConcatDemuxer = false,
        RecoveryVideoEncoderSelection? videoEncoder = null)
    {
        videoEncoder ??= RecoveryVideoEncoderSelection.Software;
        var arguments = new List<string>
        {
            "-hide_banner",
            "-y",
            "-nostats",
            "-progress",
            "pipe:1",
            "-analyzeduration",
            "100M",
            "-probesize",
            "100M",
            "-fflags",
            "+genpts+igndts+discardcorrupt",
            "-err_detect",
            "ignore_err"
        };

        if (useConcatDemuxer)
        {
            arguments.AddRange(["-f", "concat", "-safe", "0"]);
        }

        if (strategy == Mp4FinalizeStrategy.RepairTranscode)
        {
            AddRecoveryEncoderDeviceArguments(arguments, videoEncoder);
        }

        arguments.AddRange(
        [
            "-i", sourcePath,
            "-map",
            "0:v:0",
            "-map",
            "0:a:0?",
            "-dn",
            "-sn"
        ]);

        if (strategy == Mp4FinalizeStrategy.RepairTranscode)
        {
            arguments.AddRange(videoEncoder.Kind == RecoveryVideoEncoderKind.Software
                ? BuildSoftwareVideoCodecArguments()
                : BuildRecoveryVideoCodecArguments(videoEncoder));
            arguments.AddRange(["-c:a", "aac", "-b:a", "128k"]);
        }
        else
        {
            arguments.AddRange(["-c", "copy"]);
        }

        arguments.AddRange(
        [
            "-movflags",
            "+faststart",
            "-avoid_negative_ts",
            "make_zero",
            "-f",
            "mp4",
            targetPath
        ]);

        return arguments;
    }

    private async Task<(string OutputPath, string? ErrorMessage)> TryRepairArtifactFileAsync(
        string ffmpegPath,
        int maxConcurrentTranscodeTasks,
        int timeoutMinutes,
        Guid recordTaskId,
        string sourcePath,
        string targetPath,
        CancellationToken cancellationToken)
    {
        if (File.Exists(targetPath))
        {
            var existing = await ValidateMediaArtifactAsync(targetPath, RecordOutputFormat.Mp4, cancellationToken);
            if (existing.IsValid)
            {
                return (targetPath, null);
            }

            File.Delete(targetPath);
        }

        var temporaryPath = $"{targetPath}.repairing";
        string? lastError = null;
        var videoEncoder = await ResolveVideoEncoderAsync(ffmpegPath, forceSoftware: false, cancellationToken);
        var attempts = new List<(Mp4FinalizeStrategy Strategy, RecoveryVideoEncoderSelection Encoder)>
        {
            (Mp4FinalizeStrategy.StreamCopy, RecoveryVideoEncoderSelection.Software),
            (Mp4FinalizeStrategy.RepairTranscode, videoEncoder)
        };
        if (videoEncoder.Kind != RecoveryVideoEncoderKind.Software)
        {
            attempts.Add((Mp4FinalizeStrategy.RepairTranscode, RecoveryVideoEncoderSelection.Software));
        }

        foreach (var attempt in attempts)
        {
            if (attempt.Strategy == Mp4FinalizeStrategy.RepairTranscode &&
                attempt.Encoder.Kind == RecoveryVideoEncoderKind.Software &&
                videoEncoder.Kind != RecoveryVideoEncoderKind.Software &&
                !IsHardwareEncoderFailureLine(lastError ?? string.Empty))
            {
                break;
            }

            if (File.Exists(temporaryPath))
            {
                try { File.Delete(temporaryPath); } catch { }
            }

            using var transcodeSlot = await AcquireTranscodeSlotAsync(maxConcurrentTranscodeTasks, cancellationToken);
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                }
            };
            var processStarted = false;
            foreach (var argument in BuildMp4FinalizeArgumentList(
                         sourcePath,
                         temporaryPath,
                         attempt.Strategy,
                         videoEncoder: attempt.Encoder))
            {
                process.StartInfo.ArgumentList.Add(argument);
            }

            try
            {
                process.Start();
                processStarted = true;
                _postProcessProcesses[recordTaskId] = process;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromMinutes(Math.Clamp(timeoutMinutes, 1, 1440)));
                var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                await stdout;
                lastError = await stderr;

                if (process.ExitCode == 0 && File.Exists(temporaryPath))
                {
                    var validation = await ValidateMediaArtifactAsync(
                        temporaryPath,
                        RecordOutputFormat.Mp4,
                        cancellationToken);
                    if (validation.IsValid)
                    {
                        File.Move(temporaryPath, targetPath, overwrite: true);
                        return (targetPath, null);
                    }

                    lastError = validation.ErrorMessage;
                }

                if (attempt.Strategy == Mp4FinalizeStrategy.RepairTranscode &&
                    attempt.Encoder.Kind != RecoveryVideoEncoderKind.Software &&
                    !string.IsNullOrWhiteSpace(lastError) &&
                    IsHardwareEncoderFailureLine(lastError))
                {
                    DisableVideoEncoder(attempt.Encoder);
                    await WriteHardwareFallbackLogAsync(recordTaskId, attempt.Encoder, lastError, cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                lastError = $"FFmpeg 修复超过 {Math.Clamp(timeoutMinutes, 1, 1440)} 分钟限制。";
            }
            finally
            {
                _postProcessProcesses.TryRemove(recordTaskId, out _);
                if (processStarted && !process.HasExited)
                {
                    TryKillAndWaitProcess(process, recordTaskId, "Artifact repair");
                }

                if (File.Exists(temporaryPath))
                {
                    try { File.Delete(temporaryPath); } catch { }
                }
            }
        }

        return (
            targetPath,
            string.IsNullOrWhiteSpace(lastError)
                ? "FFmpeg 无法从该文件生成可读取的视频。"
                : lastError.Trim());
    }

    internal static bool IsRepairableMp4FinalizeError(string errorDetail)
    {
        if (IsLowStoragePauseError(errorDetail))
        {
            return false;
        }

        return errorDetail.Contains("dimensions not set", StringComparison.OrdinalIgnoreCase) ||
               errorDetail.Contains("Could not write header", StringComparison.OrdinalIgnoreCase) ||
               errorDetail.Contains("incorrect codec parameters", StringComparison.OrdinalIgnoreCase) ||
               errorDetail.Contains("codec parameters", StringComparison.OrdinalIgnoreCase) ||
               errorDetail.Contains("Invalid data found when processing input", StringComparison.OrdinalIgnoreCase) ||
               errorDetail.Contains("Error initializing output stream", StringComparison.OrdinalIgnoreCase) ||
               errorDetail.Contains("Error writing trailer", StringComparison.OrdinalIgnoreCase) ||
               errorDetail.Contains("Error muxing a packet", StringComparison.OrdinalIgnoreCase) ||
               errorDetail.Contains("Conversion failed", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLowStoragePauseError(string? errorDetail) =>
        !string.IsNullOrWhiteSpace(errorDetail) &&
        errorDetail.Contains(LowStoragePauseErrorPrefix, StringComparison.OrdinalIgnoreCase);

    private static bool IsShutdownFinalizationPauseError(string? errorDetail) =>
        !string.IsNullOrWhiteSpace(errorDetail) &&
        errorDetail.Contains(ShutdownFinalizationPauseErrorPrefix, StringComparison.OrdinalIgnoreCase);

    private static bool IsCancelledFinalizeError(string? errorDetail) =>
        !string.IsNullOrWhiteSpace(errorDetail) &&
        errorDetail.Contains(CancelledFinalizeError, StringComparison.OrdinalIgnoreCase);

    private static bool IsNoSpaceLeftError(string? errorDetail) =>
        !string.IsNullOrWhiteSpace(errorDetail) &&
        (errorDetail.Contains("No space left on device", StringComparison.OrdinalIgnoreCase) ||
         errorDetail.Contains("database or disk is full", StringComparison.OrdinalIgnoreCase));

    internal enum Mp4FinalizeStrategy
    {
        StreamCopy,
        RepairTranscode
    }

    private sealed record RecorderSegmentsManifest(
        string TargetPath,
        IReadOnlyList<string> SourcePaths,
        DateTimeOffset CreatedAt);

    internal static IReadOnlyList<string> BuildArgumentList(
        string streamUrl,
        string outputFilePath,
        RecordOutputFormat outputFormat,
        RecordSaveMode saveMode,
        int startingSegmentIndex,
        RecordingTemplateType recordingTemplate,
        bool enableReconnect,
        int reconnectDelayMaxSeconds,
        int readWriteTimeoutMilliseconds,
        int segmentDurationMinutes,
        StreamInputHeaders? inputHeaders,
        string? selectedProtocol,
        string? selectedVideoCodec,
        FfmpegInputOptionProfile inputOptionProfile,
        RecoveryVideoEncoderSelection? recoveryVideoEncoder = null,
        bool useCurlFallback = false)
    {
        var arguments = new List<string> { "-hide_banner", "-n", "-progress", "pipe:1" };
        recoveryVideoEncoder ??= RecoveryVideoEncoderSelection.Software;
        var useIntermediateTransportStream = ShouldUseIntermediateTransportStream(outputFilePath, outputFormat, saveMode);

        var effectiveStreamUrl = streamUrl;
        var isPipeInput = ShouldUseCurlPipe(streamUrl, selectedProtocol, useCurlFallback);
        if (isPipeInput)
        {
            // When the input is HTTP, use pipe:0 so that curl handles the HTTP connection.
            // This avoids FFmpeg's built-in HTTP handler which has a hard-coded 4096-byte
            // response header buffer (MAX_URL_SIZE) that triggers "overlong headers" errors
            // when CDNs like Douyin return oversized headers.
            effectiveStreamUrl = "pipe:0";
        }

        if (enableReconnect &&
            inputOptionProfile != FfmpegInputOptionProfile.Minimal &&
            !isPipeInput &&
            ShouldEnableReconnect(streamUrl, selectedProtocol))
        {
            arguments.AddRange(
            [
                "-reconnect", "1",
                "-reconnect_streamed", "1",
                "-reconnect_at_eof", "1",
                "-reconnect_delay_max", reconnectDelayMaxSeconds.ToString()
            ]);
        }

        if (!isPipeInput)
        {
            AddNativeHttpInputHeaders(arguments, streamUrl, inputHeaders);
        }

        if (recoveryVideoEncoder.Kind != RecoveryVideoEncoderKind.Software &&
            (inputOptionProfile == FfmpegInputOptionProfile.TimestampTranscode ||
             recordingTemplate == RecordingTemplateType.BalancedMp4))
        {
            AddRecoveryEncoderDeviceArguments(arguments, recoveryVideoEncoder);
        }

        var inputFlags = inputOptionProfile is FfmpegInputOptionProfile.TimestampRepair or FfmpegInputOptionProfile.TimestampTranscode
            ? "+discardcorrupt+genpts+igndts"
            : "+discardcorrupt+genpts";
        arguments.AddRange(["-rw_timeout", readWriteTimeoutMilliseconds.ToString(), "-fflags", inputFlags, "-i", effectiveStreamUrl]);
        arguments.AddRange(BuildCodecArguments(recordingTemplate, inputOptionProfile, recoveryVideoEncoder));

        var writesTransportStream = useIntermediateTransportStream || outputFormat == RecordOutputFormat.Ts;
        var bitstreamFilter = ResolveTransportStreamBitstreamFilter(recordingTemplate, writesTransportStream, selectedVideoCodec);
        if (!string.IsNullOrWhiteSpace(bitstreamFilter))
        {
            arguments.AddRange(["-bsf:v", bitstreamFilter]);
        }

        if (saveMode == RecordSaveMode.Segmented)
        {
            var segmentFormat = writesTransportStream
                ? "mpegts"
                : "mp4";
            arguments.AddRange(
            [
                "-f", "segment",
                "-segment_start_number", Math.Max(1, startingSegmentIndex).ToString(),
                "-segment_time", Math.Max(60, segmentDurationMinutes * 60).ToString(),
                "-break_non_keyframes", "0",
                "-reset_timestamps", "1",
                "-strftime", "0",
                "-segment_format", segmentFormat
            ]);

            if (!useIntermediateTransportStream && outputFormat == RecordOutputFormat.Mp4)
            {
                arguments.AddRange(["-segment_format_options", $"movflags={BuildSegmentedMp4MovFlags()}"]);
            }
        }
        else if (useIntermediateTransportStream)
        {
            arguments.AddRange(["-f", "mpegts"]);
        }
        else if (outputFormat == RecordOutputFormat.Mp4)
        {
            arguments.AddRange(["-movflags", BuildSingleFileMp4MovFlags()]);
        }

        arguments.Add(outputFilePath);
        return arguments;
    }

    private static IReadOnlyList<string> BuildCodecArguments(
        RecordingTemplateType recordingTemplate,
        FfmpegInputOptionProfile inputOptionProfile,
        RecoveryVideoEncoderSelection recoveryVideoEncoder)
    {
        if (inputOptionProfile == FfmpegInputOptionProfile.TimestampTranscode)
        {
            var arguments = new List<string>
            {
                "-map", "0:v:0",
                "-map", "0:a:0?",
            };
            arguments.AddRange(BuildRecoveryVideoCodecArguments(recoveryVideoEncoder));
            arguments.AddRange(
            [
                "-af", "aresample=async=1:first_pts=0,asetpts=PTS-STARTPTS",
                "-c:a", "aac",
                "-b:a", "128k",
                "-avoid_negative_ts", "make_zero"
            ]);
            return arguments;
        }

        if (inputOptionProfile == FfmpegInputOptionProfile.TimestampRepair)
        {
            return recordingTemplate switch
            {
                RecordingTemplateType.BalancedMp4 => BuildBalancedMp4CodecArguments(recoveryVideoEncoder, repairTimestamps: true),
                RecordingTemplateType.ArchiveTs =>
                [
                    "-map", "0",
                    "-c", "copy",
                    "-c:a", "aac",
                    "-af", "aresample=async=1:first_pts=0",
                    "-b:a", "128k"
                ],
                _ =>
                [
                    "-map", "0:v:0",
                    "-map", "0:a:0?",
                    "-c:v", "copy",
                    "-c:a", "aac",
                    "-af", "aresample=async=1:first_pts=0",
                    "-b:a", "128k"
                ]
            };
        }

        return recordingTemplate switch
        {
            RecordingTemplateType.BalancedMp4 => BuildBalancedMp4CodecArguments(recoveryVideoEncoder, repairTimestamps: false),
            RecordingTemplateType.ArchiveTs =>
            [
                "-map", "0",
                "-c", "copy"
            ],
            _ =>
            [
                "-c", "copy"
            ]
        };
    }

    private static IReadOnlyList<string> BuildBalancedMp4CodecArguments(
        RecoveryVideoEncoderSelection videoEncoder,
        bool repairTimestamps)
    {
        var arguments = new List<string>();
        arguments.AddRange(videoEncoder.Kind == RecoveryVideoEncoderKind.Software
            ? BuildSoftwareVideoCodecArguments()
            : BuildRecoveryVideoCodecArguments(videoEncoder));
        arguments.AddRange(["-c:a", "aac"]);
        if (repairTimestamps)
        {
            arguments.AddRange(["-af", "aresample=async=1:first_pts=0"]);
        }
        arguments.AddRange(["-b:a", "128k"]);
        return arguments;
    }

    private static IReadOnlyList<string> BuildSoftwareVideoCodecArguments() =>
    [
        "-c:v", "libx264",
        "-preset", "veryfast",
        "-crf", "23"
    ];

    internal static void AddRecoveryEncoderDeviceArguments(
        ICollection<string> arguments,
        RecoveryVideoEncoderSelection encoder)
    {
        if (string.IsNullOrWhiteSpace(encoder.DevicePath))
        {
            return;
        }

        if (encoder.Kind == RecoveryVideoEncoderKind.Qsv)
        {
            arguments.Add("-qsv_device");
            arguments.Add(encoder.DevicePath);
        }
        else if (encoder.Kind == RecoveryVideoEncoderKind.Vaapi)
        {
            arguments.Add("-vaapi_device");
            arguments.Add(encoder.DevicePath);
        }
    }

    internal static IReadOnlyList<string> BuildRecoveryVideoCodecArguments(
        RecoveryVideoEncoderSelection encoder) =>
        encoder.Kind switch
        {
            RecoveryVideoEncoderKind.Nvenc =>
            [
                "-vf", "settb=AVTB,setpts=PTS-STARTPTS,format=yuv420p",
                "-c:v", "h264_nvenc",
                "-preset", "p4",
                "-cq", "23",
                "-b:v", "0",
                "-fps_mode", "vfr"
            ],
            RecoveryVideoEncoderKind.Qsv =>
            [
                "-vf", "settb=AVTB,setpts=PTS-STARTPTS,format=nv12",
                "-c:v", "h264_qsv",
                "-preset", "veryfast",
                "-global_quality", "23",
                "-fps_mode", "vfr"
            ],
            RecoveryVideoEncoderKind.Vaapi =>
            [
                "-vf", "settb=AVTB,setpts=PTS-STARTPTS,format=nv12,hwupload",
                "-c:v", "h264_vaapi",
                "-qp", "23",
                "-fps_mode", "vfr"
            ],
            _ =>
            [
                "-vf", "settb=AVTB,setpts=PTS-STARTPTS",
                "-c:v", "libx264",
                "-preset", "veryfast",
                "-crf", "23",
                "-fps_mode", "vfr"
            ]
        };

    private static string? ResolveTransportStreamBitstreamFilter(
        RecordingTemplateType recordingTemplate,
        bool writesTransportStream,
        string? selectedVideoCodec)
    {
        if (!writesTransportStream || !UsesStreamCopy(recordingTemplate) || string.IsNullOrWhiteSpace(selectedVideoCodec))
        {
            return null;
        }

        var normalizedCodec = selectedVideoCodec.Trim();
        if (normalizedCodec.Contains("h264", StringComparison.OrdinalIgnoreCase) ||
            normalizedCodec.Contains("avc", StringComparison.OrdinalIgnoreCase))
        {
            return "h264_mp4toannexb";
        }

        if (normalizedCodec.Contains("hevc", StringComparison.OrdinalIgnoreCase) ||
            normalizedCodec.Contains("h265", StringComparison.OrdinalIgnoreCase))
        {
            return "hevc_mp4toannexb";
        }

        return null;
    }

    private static bool UsesStreamCopy(RecordingTemplateType recordingTemplate) =>
        recordingTemplate is RecordingTemplateType.StreamCopy or RecordingTemplateType.ArchiveTs;

    private static long? CalculateFileSize(string? outputPath)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return null;
        }

        if (File.Exists(outputPath))
        {
            return new FileInfo(outputPath).Length;
        }

        if (Directory.Exists(outputPath))
        {
            return new DirectoryInfo(outputPath)
                .EnumerateFiles("*", SearchOption.TopDirectoryOnly)
                .Sum(static file => file.Length);
        }

        return null;
    }

    private static bool HasUsableOutput(string? outputPath, long? fileSize)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return false;
        }

        if (File.Exists(outputPath))
        {
            return fileSize.GetValueOrDefault() > 0;
        }

        if (Directory.Exists(outputPath))
        {
            return Directory.EnumerateFiles(outputPath, "*", SearchOption.TopDirectoryOnly).Any();
        }

        return false;
    }

    private async Task<MediaArtifactValidation> ValidateMediaArtifactAsync(
        string? outputPath,
        RecordOutputFormat outputFormat,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(outputPath) || !File.Exists(outputPath))
        {
            return MediaArtifactValidation.Invalid("The recorded media file does not exist.");
        }

        var fileInfo = new FileInfo(outputPath);
        if (fileInfo.Length <= 0)
        {
            return MediaArtifactValidation.Invalid("The recorded media file is empty.");
        }

        if (outputFormat == RecordOutputFormat.Mp4 &&
            !outputPath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            return MediaArtifactValidation.Invalid(
                "MP4 finalization did not produce an MP4 file. The intermediate recording was kept locally.");
        }

        using var scope = _serviceScopeFactory.CreateScope();
        var metadataService = scope.ServiceProvider.GetRequiredService<IVideoMetadataService>();
        var metadata = await metadataService.ExtractMetadataAsync(outputPath, cancellationToken);
        if (metadata is null)
        {
            return MediaArtifactValidation.Invalid(FfprobeUnreadableArtifactError);
        }

        if (string.IsNullOrWhiteSpace(metadata.VideoCodec))
        {
            return MediaArtifactValidation.Invalid("The recorded media file does not contain a video stream.", metadata.DurationSeconds);
        }

        if (!IsReadableMediaDuration(metadata.DurationSeconds))
        {
            return MediaArtifactValidation.Invalid("The recorded media file has no readable duration.", metadata.DurationSeconds);
        }

        return new MediaArtifactValidation(
            true,
            metadata.DurationSeconds,
            IsStandaloneMediaDuration(metadata.DurationSeconds),
            !IsStandaloneMediaDuration(metadata.DurationSeconds)
                ? ShortUnexpectedExitArtifactError
                : null);
    }

    private static async Task UpsertRecordResultAsync(
        RecordTask recordTask,
        LiveRecorderDbContext dbContext,
        string? effectiveOutputPath,
        long? fileSize,
        double? durationSeconds,
        string? danmakuFilePath,
        int danmakuMessageCount,
        DateTimeOffset endedAt,
        bool mediaValidatedForDispatch = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(effectiveOutputPath))
        {
            effectiveOutputPath = recordTask.OutputFilePath ?? string.Empty;
        }

        var resultId = Guid.NewGuid();
        var dispatchId = Guid.NewGuid();
        var normalizedDanmakuCount = Math.Max(0, danmakuMessageCount);
        var finalStatus = (int)recordTask.Status;
        var shouldCreateCompletionDispatch = IsCompletionDispatchEligible(
            recordTask,
            effectiveOutputPath,
            fileSize) && mediaValidatedForDispatch;

        // Multiple background paths can reconcile the same segment after ffmpeg exits.
        // Use the database's atomic upsert instead of EF Add-or-Update to avoid
        // RecordTaskId unique constraint races between scoped DbContext instances.
        await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "RecordResults"
                ("Id", "RecordTaskId", "FilePath", "FileSizeBytes", "DurationSeconds", "DanmakuFilePath", "DanmakuMessageCount", "FinalStatus", "ErrorMessage", "UploadStatus", "DeletedLocalFilesAfterUpload", "CreatedAt")
            VALUES
                ({resultId}, {recordTask.Id}, {effectiveOutputPath}, {fileSize}, {durationSeconds}, {danmakuFilePath}, {normalizedDanmakuCount}, {finalStatus}, {recordTask.ErrorMessage}, {(int)RecordArtifactUploadStatus.NotUploaded}, {false}, {endedAt})
            ON CONFLICT("RecordTaskId") DO UPDATE SET
                "FilePath" = excluded."FilePath",
                "FileSizeBytes" = excluded."FileSizeBytes",
                "DurationSeconds" = excluded."DurationSeconds",
                "DanmakuFilePath" = excluded."DanmakuFilePath",
                "DanmakuMessageCount" = excluded."DanmakuMessageCount",
                "FinalStatus" = excluded."FinalStatus",
                "ErrorMessage" = excluded."ErrorMessage",
                "UploadStatus" = COALESCE("RecordResults"."UploadStatus", excluded."UploadStatus"),
                "DeletedLocalFilesAfterUpload" = COALESCE("RecordResults"."DeletedLocalFilesAfterUpload", excluded."DeletedLocalFilesAfterUpload");

            INSERT INTO "RecordCompletionDispatches"
                ("Id", "RecordTaskId", "ScriptDispatched", "UploadDispatched", "AttemptCount", "LastError", "CreatedAt", "UpdatedAt", "NextAttemptAt", "CompletedAt")
            SELECT
                {dispatchId}, {recordTask.Id}, FALSE, FALSE, 0, NULL, {endedAt}, {endedAt}, {endedAt}, NULL
            WHERE {shouldCreateCompletionDispatch}
            ON CONFLICT("RecordTaskId") DO NOTHING;
            """, cancellationToken);
    }

    internal static bool IsCompletionDispatchEligible(
        RecordTask recordTask,
        string? effectiveOutputPath,
        long? fileSize)
    {
        if (recordTask.Status is not (RecordTaskStatus.Completed or RecordTaskStatus.Stopped) ||
            string.IsNullOrWhiteSpace(effectiveOutputPath) ||
            (recordTask.OutputFormat == RecordOutputFormat.Mp4 &&
             !effectiveOutputPath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return HasUsableOutput(effectiveOutputPath, fileSize);
    }

    private static Task<RecordResult?> LoadRecordResultAsync(
        LiveRecorderDbContext dbContext,
        Guid recordTaskId,
        CancellationToken cancellationToken = default) =>
        dbContext.RecordResults
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.RecordTaskId == recordTaskId, cancellationToken);

    private static string BuildSingleFileMp4MovFlags() =>
        "+faststart+frag_keyframe+empty_moov+default_base_moof";

    private static string BuildSegmentedMp4MovFlags() =>
        "+faststart";

    private static string GetRecorderOutputPath(
        string finalOutputPath,
        RecordOutputFormat outputFormat,
        RecordSaveMode saveMode)
    {
        if (outputFormat != RecordOutputFormat.Mp4)
        {
            return finalOutputPath;
        }

        if (saveMode == RecordSaveMode.SingleFile)
        {
            return Path.Combine(
                Path.GetDirectoryName(finalOutputPath)!,
                $"{Path.GetFileNameWithoutExtension(finalOutputPath)}.recording.ts");
        }

        return Path.ChangeExtension(finalOutputPath, ".ts");
    }

    private static bool ShouldUseIntermediateTransportStream(
        string outputPath,
        RecordOutputFormat outputFormat,
        RecordSaveMode saveMode) =>
        outputFormat == RecordOutputFormat.Mp4 &&
        (saveMode == RecordSaveMode.SingleFile || saveMode == RecordSaveMode.Segmented) &&
        outputPath.EndsWith(".ts", StringComparison.OrdinalIgnoreCase);

    private static string ResolveSegmentOutputPath(
        string outputPathPattern,
        RecordSaveMode saveMode,
        int segmentIndex)
    {
        if (saveMode != RecordSaveMode.Segmented)
        {
            return outputPathPattern;
        }

        return outputPathPattern.Replace("%05d", $"{Math.Max(1, segmentIndex):D5}", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveRecorderSegmentOutputPath(
        string outputPathPattern,
        RecordOutputFormat outputFormat,
        RecordSaveMode saveMode,
        int segmentIndex) =>
        NormalizeAbsolutePath(GetRecorderOutputPath(
            ResolveSegmentOutputPath(outputPathPattern, saveMode, segmentIndex),
            outputFormat,
            saveMode));

    private static bool IsHttpInput(string streamUrl) =>
        streamUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        streamUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    internal static bool ShouldUseCurlPipe(
        string streamUrl,
        string? selectedProtocol,
        bool useCurlFallback = false) =>
        useCurlFallback && IsHttpInput(streamUrl) && !IsHlsInput(streamUrl, selectedProtocol);

    private static bool IsHlsInput(string streamUrl, string? selectedProtocol) =>
        string.Equals(selectedProtocol, "hls", StringComparison.OrdinalIgnoreCase) ||
        streamUrl.Contains(".m3u8", StringComparison.OrdinalIgnoreCase);

    private static void AddNativeHttpInputHeaders(
        ICollection<string> arguments,
        string streamUrl,
        StreamInputHeaders? inputHeaders)
    {
        if (!IsHttpInput(streamUrl) || inputHeaders is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(inputHeaders.UserAgent))
        {
            arguments.Add("-user_agent");
            arguments.Add(inputHeaders.UserAgent.Trim());
        }

        if (!string.IsNullOrWhiteSpace(inputHeaders.Referer))
        {
            arguments.Add("-referer");
            arguments.Add(inputHeaders.Referer.Trim());
        }

        var customHeaders = BuildCustomHeaderArgument(inputHeaders);
        if (!string.IsNullOrWhiteSpace(customHeaders))
        {
            arguments.Add("-headers");
            arguments.Add(customHeaders);
        }
    }

    private static bool ShouldEnableReconnect(string streamUrl, string? selectedProtocol)
    {
        if (!string.IsNullOrWhiteSpace(selectedProtocol) &&
            selectedProtocol.Equals("hls", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !streamUrl.Contains(".m3u8", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeAbsolutePath(string path) =>
        Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(path, AppContext.BaseDirectory);

    private static string? BuildCustomHeaderArgument(StreamInputHeaders? inputHeaders)
    {
        if (inputHeaders is null)
        {
            return null;
        }

        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(inputHeaders.Cookie))
        {
            builder.Append("Cookie: ");
            builder.Append(inputHeaders.Cookie.Trim());
            builder.Append("\r\n");
        }

        if (inputHeaders.AdditionalHeaders is not null)
        {
            foreach (var pair in inputHeaders.AdditionalHeaders.Where(static pair => !string.IsNullOrWhiteSpace(pair.Key)))
            {
                builder.Append(pair.Key.Trim());
                builder.Append(": ");
                builder.Append(pair.Value?.Trim() ?? string.Empty);
                builder.Append("\r\n");
            }
        }

        return builder.Length == 0 ? null : builder.ToString();
    }

    /// <summary>
    /// Builds the curl command-line arguments for piping an HTTP stream to FFmpeg.
    /// Curl does not have FFmpeg's 4096-byte response header limit, so it avoids
    /// the "overlong headers" error that occurs when CDNs return oversized headers.
    /// </summary>
    internal static IReadOnlyList<string> BuildCurlArgumentList(
        string streamUrl,
        StreamInputHeaders? inputHeaders)
    {
        var args = new List<string>
        {
            "--silent",
            "--show-error",
            "--location",
            "--fail",
            "--retry", "3",
            "--retry-all-errors",
            "--retry-delay", "2",
            "--retry-max-time", "20"
        };

        if (!string.IsNullOrWhiteSpace(inputHeaders?.UserAgent))
        {
            args.AddRange(["-A", inputHeaders.UserAgent]);
        }

        if (!string.IsNullOrWhiteSpace(inputHeaders?.Referer))
        {
            args.AddRange(["-e", inputHeaders.Referer]);
        }

        if (!string.IsNullOrWhiteSpace(inputHeaders?.Cookie))
        {
            args.AddRange(["-b", inputHeaders.Cookie.Trim()]);
        }

        if (inputHeaders?.AdditionalHeaders is not null)
        {
            foreach (var pair in inputHeaders.AdditionalHeaders.Where(static p => !string.IsNullOrWhiteSpace(p.Key)))
            {
                args.AddRange(["-H", $"{pair.Key.Trim()}: {pair.Value?.Trim() ?? ""}"]);
            }
        }

        args.Add(streamUrl);
        return args;
    }

    private static bool TryParseSegmentOpenPath(string line, out string openedPath)
    {
        var match = SegmentOpeningRegex.Match(line);
        if (match.Success)
        {
            openedPath = match.Groups[1].Value;
            return true;
        }

        openedPath = string.Empty;
        return false;
    }

    private static int? ExtractSegmentIndex(string openedPath)
    {
        var fileName = Path.GetFileNameWithoutExtension(openedPath);
        var lastUnderscore = fileName.LastIndexOf('_');
        if (lastUnderscore < 0 || lastUnderscore == fileName.Length - 1)
        {
            return null;
        }

        var suffix = fileName[(lastUnderscore + 1)..];
        return int.TryParse(suffix, out var value) ? value : null;
    }

    private static string? GuessDanmakuPath(string? outputFilePath)
    {
        if (string.IsNullOrWhiteSpace(outputFilePath))
        {
            return null;
        }

        var fullPath = Path.IsPathRooted(outputFilePath)
            ? outputFilePath
            : Path.GetFullPath(outputFilePath, AppContext.BaseDirectory);
        return SessionDanmakuXmlRecorder.GetDanmakuFilePath(fullPath);
    }

    private static int CountDanmakuMessages(string? danmakuPath)
    {
        if (string.IsNullOrWhiteSpace(danmakuPath) || !File.Exists(danmakuPath))
        {
            return 0;
        }

        var count = 0;
        foreach (var line in File.ReadLines(danmakuPath))
        {
            if (line.Contains("<d ", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("<event ", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return count;
    }

    private static async Task WaitForFileToStabilizeAsync(string? path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var absolutePath = NormalizeAbsolutePath(path);
        if (!File.Exists(absolutePath))
        {
            return;
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));

        long? previousLength = null;
        DateTime previousWriteTimeUtc = default;
        var stableChecks = 0;

        try
        {
            while (true)
            {
                timeoutCts.Token.ThrowIfCancellationRequested();

                var fileInfo = new FileInfo(absolutePath);
                if (!fileInfo.Exists)
                {
                    return;
                }

                if (previousLength == fileInfo.Length && previousWriteTimeUtc == fileInfo.LastWriteTimeUtc)
                {
                    stableChecks++;
                    if (stableChecks >= 2)
                    {
                        return;
                    }
                }
                else
                {
                    previousLength = fileInfo.Length;
                    previousWriteTimeUtc = fileInfo.LastWriteTimeUtc;
                    stableChecks = 0;
                }

                await Task.Delay(250, timeoutCts.Token);
            }
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
        }
    }

    private static bool IsActiveTaskStatus(RecordTaskStatus status) =>
        status is RecordTaskStatus.Pending or RecordTaskStatus.Starting or RecordTaskStatus.Running or RecordTaskStatus.Stopping;

    private static bool IsActiveSessionStatus(RecordSessionStatus status) =>
        status is RecordSessionStatus.Pending or RecordSessionStatus.Starting or RecordSessionStatus.Running or RecordSessionStatus.Stopping;

    internal static string ResolveTranscodeTargetPath(string absoluteSourcePath)
    {
        if (absoluteSourcePath.EndsWith(".recording.ts", StringComparison.OrdinalIgnoreCase))
        {
            return absoluteSourcePath[..^".recording.ts".Length] + ".mp4";
        }

        return Path.ChangeExtension(absoluteSourcePath, ".mp4");
    }

    private static bool IsTerminalSessionStatus(RecordSessionStatus status) =>
        status is RecordSessionStatus.Completed or RecordSessionStatus.Failed or RecordSessionStatus.Stopped;

    internal static bool IsReadableMediaDuration(double? durationSeconds) => durationSeconds is > 0;

    internal static bool IsStandaloneMediaDuration(double? durationSeconds) => durationSeconds is >= 5;

    private static bool TryParseFfmpegProgressSeconds(string line, out double seconds)
    {
        if (line.StartsWith("out_time=", StringComparison.OrdinalIgnoreCase))
        {
            if (TimeSpan.TryParse(
                    line["out_time=".Length..],
                    CultureInfo.InvariantCulture,
                    out var timeSpan))
            {
                seconds = Math.Max(0, timeSpan.TotalSeconds);
                return true;
            }
        }

        if (line.StartsWith("out_time_ms=", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith("out_time_us=", StringComparison.OrdinalIgnoreCase))
        {
            var raw = line[(line.IndexOf('=') + 1)..];
            if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                seconds = Math.Max(0, value / 1_000_000d);
                return true;
            }
        }

        seconds = 0;
        return false;
    }

    internal enum FfmpegInputOptionProfile
    {
        Baseline = 0,
        Minimal = 1,
        TimestampRepair = 2,
        TimestampTranscode = 3
    }

    private sealed record MediaArtifactValidation(
        bool IsValid,
        double? DurationSeconds,
        bool IsStandaloneEligible,
        string? ErrorMessage)
    {
        public static MediaArtifactValidation Invalid(string errorMessage, double? durationSeconds = null) =>
            new(false, durationSeconds, false, errorMessage);
    }

    private enum StartupFailureKind
    {
        None = 0,
        InputOptionCompatibility = 1,
        StreamHandshake = 2,
        HardwareEncoderUnavailable = 3
    }
}
