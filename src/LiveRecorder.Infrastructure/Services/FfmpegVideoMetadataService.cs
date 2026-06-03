using System.Diagnostics;
using System.Text.Json;
using LiveRecorder.Application.Abstractions.Recording;

namespace LiveRecorder.Infrastructure.Services;

public sealed class FfmpegVideoMetadataService : IVideoMetadataService
{
    private const string ThumbnailsSubDir = ".thumbnails";

    public async Task<VideoMetadata?> ExtractMetadataAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        try
        {
            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = GetFfprobePath(),
                    Arguments = $"-v quiet -print_format json -show_format -show_streams \"{filePath}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();
            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);

            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
            {
                return null;
            }

            return ParseFfprobeOutput(output);
        }
        catch
        {
            return null;
        }
    }

    public async Task<string?> GenerateThumbnailAsync(string filePath, string outputDir, CancellationToken cancellationToken = default)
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

        try
        {
            // Calculate snapshot time: 10% of duration or 30 seconds default
            var metadata = await ExtractMetadataAsync(filePath, cancellationToken);
            var seekSeconds = metadata?.DurationSeconds.HasValue == true && metadata.DurationSeconds.Value > 60
                ? (int)(metadata.DurationSeconds.Value * 0.1)
                : 30;

            Directory.CreateDirectory(thumbDir);

            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = GetFfmpegPath(),
                    Arguments = $"-ss {seekSeconds} -i \"{filePath}\" -vframes 1 -q:v 2 -y \"{thumbPath}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();
            await process.WaitForExitAsync(cancellationToken);

            if (process.ExitCode == 0 && File.Exists(thumbPath) && new FileInfo(thumbPath).Length > 0)
            {
                return thumbPath;
            }
        }
        catch
        {
            // Thumbnail generation failed silently
        }

        return null;
    }

    private static VideoMetadata? ParseFfprobeOutput(string json)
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
                if (format.Value.TryGetProperty("duration", out var dur) && dur.TryGetDouble(out var d))
                    duration = d;
                if (format.Value.TryGetProperty("bit_rate", out var br) && br.TryGetInt64(out var b))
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
                        if (stream.TryGetProperty("width", out var w) && w.TryGetInt32(out var wv))
                            width = wv;
                        if (stream.TryGetProperty("height", out var h) && h.TryGetInt32(out var hv))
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
}
