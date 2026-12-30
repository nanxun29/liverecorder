using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiveRecorder.Application.Abstractions.Recording;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Services;

public sealed class FfmpegVideoMetadataService : IVideoMetadataService
{
    private const string ThumbnailsSubDir = ".thumbnails";
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(60);
    private readonly ILogger<FfmpegVideoMetadataService> _logger;

    public FfmpegVideoMetadataService(ILogger<FfmpegVideoMetadataService> logger)
    {
        _logger = logger;
    }

    public async Task<VideoMetadata?> ExtractMetadataAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = GetFfprobePath(),
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            foreach (var argument in new[] { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", filePath })
            {
                process.StartInfo.ArgumentList.Add(argument);
            }

            SanitizeFfprobeProcessEnvironment(process.StartInfo);

            process.Start();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(ProbeTimeout);
            try
            {
                var outputTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
                var errorTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
                await process.WaitForExitAsync(timeoutCts.Token);
                var output = await outputTask;
                var error = await errorTask;

                if (process.ExitCode == 0 && !string.IsNullOrWhiteSpace(output))
                {
                    var metadata = ParseFfprobeOutput(output);
                    if (metadata is not null)
                    {
                        return metadata;
                    }
                }
                else
                {
                    _logger.LogWarning(
                        "ffprobe failed for {FilePath}: exitCode={ExitCode}; stderr={Error}",
                        filePath,
                        process.ExitCode,
                        string.IsNullOrWhiteSpace(error) ? "(empty)" : error.Trim());
                }
            }
            catch
            {
                TryKillProcess(process);
                throw;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("ffprobe timed out after {TimeoutSeconds}s for {FilePath}", ProbeTimeout.TotalSeconds, filePath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ffprobe could not be started or read media metadata for {FilePath}", filePath);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        _logger.LogWarning("Falling back to ffmpeg header probing for {FilePath}", filePath);
        return await ExtractMetadataWithFfmpegAsync(filePath, cancellationToken);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> ThumbnailLocks =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim ThumbnailConcurrencyGate = new(2, 2);

    public Task<string?> GenerateThumbnailAsync(
        string filePath,
        string outputDir,
        CancellationToken cancellationToken = default) =>
        GenerateThumbnailAsync(filePath, outputDir, knownDurationSeconds: null, cancellationToken);

    public async Task<string?> GenerateThumbnailAsync(
        string filePath,
        string outputDir,
        double? knownDurationSeconds,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        var relativePath = Path.GetRelativePath(Path.GetFullPath(outputDir, AppContext.BaseDirectory), filePath);
        // Sanitize: replace directory separators with safe characters
        var safeRelativePath = relativePath
            .Replace('\\', '/')
            .TrimStart('/')
            .Replace('/', '_');
        var thumbDir = Path.Combine(outputDir, ThumbnailsSubDir);
        var thumbPath = Path.Combine(thumbDir, $"{safeRelativePath}.jpg");

        // Return cached thumbnail if it exists
        if (File.Exists(thumbPath) && new FileInfo(thumbPath).Length > 0)
        {
            return thumbPath;
        }

        var pathLock = ThumbnailLocks.GetOrAdd(thumbPath, static _ => new SemaphoreSlim(1, 1));
        await pathLock.WaitAsync(cancellationToken);
        string? tempThumbPath = null;
        try
        {
            if (File.Exists(thumbPath) && new FileInfo(thumbPath).Length > 0)
            {
                return thumbPath;
            }

            await ThumbnailConcurrencyGate.WaitAsync(cancellationToken);
            try
            {
                double? durationSeconds = knownDurationSeconds;
                if (!durationSeconds.HasValue)
                {
                    var metadata = await ExtractMetadataAsync(filePath, cancellationToken);
                    durationSeconds = metadata?.DurationSeconds;
                }

                var seekSeconds = durationSeconds.HasValue && durationSeconds.Value > 60
                    ? (int)(durationSeconds.Value * 0.1)
                    : durationSeconds.HasValue && durationSeconds.Value > 2
                        ? Math.Max(1, (int)(durationSeconds.Value * 0.1))
                        : 1;

                Directory.CreateDirectory(thumbDir);
                tempThumbPath = Path.Combine(thumbDir, $"{safeRelativePath}.{Guid.NewGuid():N}.tmp.jpg");

                using var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = GetFfmpegPath(),
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }
                };

                foreach (var argument in new[]
                {
                    "-ss", seekSeconds.ToString(CultureInfo.InvariantCulture),
                    "-i", filePath,
                    "-vframes", "1",
                    "-q:v", "2",
                    "-y", tempThumbPath
                })
                {
                    process.StartInfo.ArgumentList.Add(argument);
                }

                process.Start();
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
                try
                {
                    var outputTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
                    var errorTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
                    await process.WaitForExitAsync(timeoutCts.Token);
                    await Task.WhenAll(outputTask, errorTask);
                }
                catch
                {
                    TryKillProcess(process);
                    try { process.WaitForExit(2000); } catch { }
                    throw;
                }

                if (process.ExitCode == 0 && File.Exists(tempThumbPath) && new FileInfo(tempThumbPath).Length > 0)
                {
                    File.Move(tempThumbPath, thumbPath, overwrite: true);
                    tempThumbPath = null;
                    return thumbPath;
                }
            }
            finally
            {
                ThumbnailConcurrencyGate.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Thumbnail generation failed silently
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(tempThumbPath))
            {
                try { if (File.Exists(tempThumbPath)) File.Delete(tempThumbPath); } catch { }
            }

            pathLock.Release();
        }

        return null;
    }

    internal static VideoMetadata? ParseFfprobeOutput(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);

            var format = doc.RootElement.TryGetProperty("format", out var fmt) ? fmt : (JsonElement?)null;
            var streams = doc.RootElement.TryGetProperty("streams", out var str) ? str : (JsonElement?)null;

            double? duration = null;
            long? bitRate = null;
            if (format.HasValue)
            {
                if (format.Value.TryGetProperty("duration", out var dur) && TryReadDouble(dur, out var d))
                    duration = d;
                if (format.Value.TryGetProperty("bit_rate", out var br) && TryReadInt64(br, out var b))
                    bitRate = b;
            }

            int? width = null;
            int? height = null;
            string? videoCodec = null;
            string? audioCodec = null;
            double? frameRate = null;

            if (streams.HasValue && streams.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var stream in streams.Value.EnumerateArray())
                {
                    var codecType = stream.TryGetProperty("codec_type", out var ct) ? ct.GetString() : null;
                    var codecName = stream.TryGetProperty("codec_name", out var cn) ? cn.GetString() : null;

                    if (codecType == "video")
                    {
                        if (stream.TryGetProperty("width", out var w) && TryReadInt32(w, out var wv))
                            width = wv;
                        if (stream.TryGetProperty("height", out var h) && TryReadInt32(h, out var hv))
                            height = hv;
                        videoCodec = codecName;
                        if (stream.TryGetProperty("r_frame_rate", out var fr) && fr.GetString() is { } frStr)
                            frameRate = ParseFrameRate(frStr);
                    }
                    else if (codecType == "audio")
                    {
                        audioCodec = codecName;
                    }
                }
            }

            return new VideoMetadata(duration, width, height, videoCodec, audioCodec, frameRate, bitRate);
        }
        catch
        {
            return null;
        }
    }

    private static bool TryReadDouble(JsonElement element, out double value)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            return element.TryGetDouble(out value);
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            return double.TryParse(element.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        value = default;
        return false;
    }

    private static bool TryReadInt64(JsonElement element, out long value)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            return element.TryGetInt64(out value);
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            return long.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        value = default;
        return false;
    }

    private static bool TryReadInt32(JsonElement element, out int value)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            return element.TryGetInt32(out value);
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            return int.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        value = default;
        return false;
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Ignore best-effort cleanup errors.
        }
    }

    private async Task<VideoMetadata?> ExtractMetadataWithFfmpegAsync(
        string filePath,
        CancellationToken cancellationToken)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = GetFfmpegPath(),
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            foreach (var argument in new[] { "-hide_banner", "-i", filePath, "-t", "0", "-f", "null", "-" })
            {
                process.StartInfo.ArgumentList.Add(argument);
            }

            // The recorder already proves that fnOS can launch this ffmpeg with
            // the inherited application environment. Do not apply the ffprobe-
            // specific library cleanup to this compatibility fallback.
            process.Start();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(ProbeTimeout);
            string error;
            try
            {
                var outputTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
                var errorTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
                await process.WaitForExitAsync(timeoutCts.Token);
                await outputTask;
                error = await errorTask;
            }
            catch
            {
                TryKillProcess(process);
                throw;
            }

            var metadata = ParseFfmpegHeaderOutput(error);
            if (process.ExitCode == 0 && metadata is not null)
            {
                _logger.LogInformation("ffmpeg header probing succeeded for {FilePath}", filePath);
                return metadata;
            }

            _logger.LogWarning(
                "ffmpeg header probing failed for {FilePath}: exitCode={ExitCode}; stderr={Error}",
                filePath,
                process.ExitCode,
                string.IsNullOrWhiteSpace(error) ? "(empty)" : error.Trim());
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(
                "ffmpeg header probing timed out after {TimeoutSeconds}s for {FilePath}",
                ProbeTimeout.TotalSeconds,
                filePath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ffmpeg header probing could not read media metadata for {FilePath}", filePath);
        }

        return null;
    }

    internal static VideoMetadata? ParseFfmpegHeaderOutput(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var durationMatch = Regex.Match(
            output,
            @"Duration:\s*(?<hours>\d+):(?<minutes>\d{2}):(?<seconds>\d{2}(?:\.\d+)?)",
            RegexOptions.CultureInvariant);
        if (!durationMatch.Success ||
            !double.TryParse(durationMatch.Groups["hours"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var hours) ||
            !double.TryParse(durationMatch.Groups["minutes"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) ||
            !double.TryParse(durationMatch.Groups["seconds"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
        {
            return null;
        }

        var durationSeconds = hours * 3600 + minutes * 60 + seconds;
        if (durationSeconds <= 0)
        {
            return null;
        }

        string? videoLine = null;
        string? audioLine = null;
        foreach (var line in output.Split('\n'))
        {
            if (line.Contains("Stream mapping:", StringComparison.Ordinal))
            {
                break;
            }

            if (videoLine is null && line.Contains("Video:", StringComparison.Ordinal))
            {
                videoLine = line;
            }
            else if (audioLine is null && line.Contains("Audio:", StringComparison.Ordinal))
            {
                audioLine = line;
            }
        }

        var videoCodec = MatchValue(videoLine, @"Video:\s*(?<value>[^\s,(]+)");
        var audioCodec = MatchValue(audioLine, @"Audio:\s*(?<value>[^\s,(]+)");
        var dimensions = videoLine is null
            ? Match.Empty
            : Regex.Match(videoLine, @"(?<!\d)(?<width>\d{2,5})x(?<height>\d{2,5})(?!\d)", RegexOptions.CultureInvariant);
        var frameRate = MatchDouble(videoLine, @",\s*(?<value>\d+(?:\.\d+)?)\s+fps(?:,|\s)");
        var bitRateKbps = MatchDouble(
            output,
            @"Duration:[^\r\n]*bitrate:\s*(?<value>\d+(?:\.\d+)?)\s*kb/s");

        int? width = dimensions.Success && int.TryParse(dimensions.Groups["width"].Value, out var parsedWidth)
            ? parsedWidth
            : null;
        int? height = dimensions.Success && int.TryParse(dimensions.Groups["height"].Value, out var parsedHeight)
            ? parsedHeight
            : null;
        long? bitRate = bitRateKbps.HasValue
            ? (long)Math.Round(bitRateKbps.Value * 1000, MidpointRounding.AwayFromZero)
            : null;

        return new VideoMetadata(durationSeconds, width, height, videoCodec, audioCodec, frameRate, bitRate);
    }

    private static string? MatchValue(string? input, string pattern)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var match = Regex.Match(input, pattern, RegexOptions.CultureInvariant);
        return match.Success ? match.Groups["value"].Value : null;
    }

    private static double? MatchDouble(string? input, string pattern)
    {
        var value = MatchValue(input, pattern);
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static double? ParseFrameRate(string fraction)
    {
        var parts = fraction.Split('/');
        if (parts.Length == 2 &&
            double.TryParse(parts[0], out var num) &&
            double.TryParse(parts[1], out var den) &&
            den > 0)
        {
            return num / den;
        }

        return null;
    }

    private static string GetFfmpegPath() => "ffmpeg";
    private static string GetFfprobePath() => "ffprobe";

    internal static void SanitizeFfprobeProcessEnvironment(ProcessStartInfo startInfo)
    {
        // The fnOS package ships private Debian libraries for its bundled curl.
        // Inheriting that LD_LIBRARY_PATH into the host's ffmpeg/ffprobe can make
        // otherwise valid system binaries fail with incompatible shared libraries.
        startInfo.Environment.Remove("LD_LIBRARY_PATH");
    }
}
