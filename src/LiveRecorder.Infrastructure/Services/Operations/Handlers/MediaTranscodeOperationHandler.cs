using LiveRecorder.Application.Abstractions.Operations;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Models.Media;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Services;

namespace LiveRecorder.Infrastructure.Services.Operations.Handlers;

/// <summary>Payload for the manual .ts → .mp4 media browser transcode.</summary>
public sealed class MediaTranscodeFileOperationPayload
{
    public string RelativePath { get; set; } = string.Empty;
}

/// <summary>
/// Transcodes a .ts file found in the media browser into MP4. The ffmpeg run is awaited (instead of
/// fired and forgotten) so the client gets real progress and a working cancel button.
/// </summary>
public sealed class MediaTranscodeOperationHandler : IOperationJobHandler
{
    private readonly MediaBrowserService _mediaBrowserService;
    private readonly IFfmpegService _ffmpegService;

    public MediaTranscodeOperationHandler(MediaBrowserService mediaBrowserService, IFfmpegService ffmpegService)
    {
        _mediaBrowserService = mediaBrowserService;
        _ffmpegService = ffmpegService;
    }

    public string Kind => OperationJobKinds.MediaTranscodeFile;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var payload = context.DeserializePayload<MediaTranscodeFileOperationPayload>()
            ?? throw new InvalidOperationException("转码参数无效。");
        if (string.IsNullOrWhiteSpace(payload.RelativePath))
        {
            throw new InvalidOperationException("转码参数缺少文件路径。");
        }

        context.Report(0, 0, "准备转码", payload.RelativePath);

        var sourcePath = await _mediaBrowserService.ResolveFilePathAsync(payload.RelativePath, cancellationToken);
        if (!sourcePath.EndsWith(".ts", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("只有 .ts 文件可以从文件浏览器转码。");
        }

        var result = await _ffmpegService.ExecuteManualFinalizeFileAsync(
            sourcePath,
            (percent, detail) => context.Report(percent, 100, "转码中", detail ?? "正在转码…", "%"),
            cancellationToken);

        if (result.Cancelled)
        {
            throw new OperationCanceledException("转码已取消。", cancellationToken);
        }

        if (!result.Success)
        {
            throw new InvalidOperationException(result.Message);
        }

        context.Report(100, 100, "转码完成", result.OutputPath, "%");
        context.SetResult(new TranscodeMediaFileResultDto
        {
            Success = true,
            Message = result.Message,
            SourcePath = result.SourcePath,
            OutputPath = result.OutputPath
        });
    }
}
