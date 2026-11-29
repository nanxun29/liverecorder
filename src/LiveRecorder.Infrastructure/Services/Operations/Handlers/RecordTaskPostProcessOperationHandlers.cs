using LiveRecorder.Application.Abstractions.Operations;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Services;

namespace LiveRecorder.Infrastructure.Services.Operations.Handlers;

/// <summary>Payload carrying a single record task id.</summary>
public sealed class RecordTaskOperationPayload
{
    public Guid TaskId { get; set; }
}

/// <summary>
/// Manual MP4 finalization for one record task, awaited with live progress and a working cancel
/// (which kills the ffmpeg process and keeps the task retryable).
/// </summary>
public sealed class RecordTaskTranscodeOperationHandler : IOperationJobHandler
{
    private readonly IFfmpegService _ffmpegService;

    public RecordTaskTranscodeOperationHandler(IFfmpegService ffmpegService)
    {
        _ffmpegService = ffmpegService;
    }

    public string Kind => OperationJobKinds.RecordTaskTranscode;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var payload = context.DeserializePayload<RecordTaskOperationPayload>()
            ?? throw new InvalidOperationException("转码参数无效。");
        if (payload.TaskId == Guid.Empty)
        {
            throw new InvalidOperationException("转码参数缺少任务 ID。");
        }

        context.Report(0, 0, "准备转码", $"任务 {payload.TaskId}");

        var work = _ffmpegService.ExecuteManualFinalizeTaskAsync(payload.TaskId, cancellationToken);
        await PostProcessProgressMonitor.MonitorAsync(
            _ffmpegService,
            payload.TaskId,
            (percent, stage, detail) => context.Report(percent, percent.HasValue ? 100 : null, stage, detail),
            "转码中",
            work,
            cancellationToken);

        if (!await work)
        {
            throw new InvalidOperationException("无法启动手动转码：任务正在处理、文件缺失或磁盘空间不足。");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("转码已取消。", cancellationToken);
        }

        context.Report(100, 100, "转码完成", "MP4 转码已完成", "%");
        context.SetResult(new { payload.TaskId, Completed = true });
    }
}

/// <summary>Runs the segment-completed event script for one record task in the background.</summary>
public sealed class RecordTaskEventScriptOperationHandler : IOperationJobHandler
{
    private readonly RecordService _recordService;

    public RecordTaskEventScriptOperationHandler(RecordService recordService)
    {
        _recordService = recordService;
    }

    public string Kind => OperationJobKinds.RecordTaskEventScript;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var payload = context.DeserializePayload<RecordTaskOperationPayload>()
            ?? throw new InvalidOperationException("脚本参数无效。");
        if (payload.TaskId == Guid.Empty)
        {
            throw new InvalidOperationException("脚本参数缺少任务 ID。");
        }

        context.Report(0, 0, "执行事件脚本", $"任务 {payload.TaskId}");
        var result = await _recordService.TriggerSegmentCompletedEventAsync(payload.TaskId, cancellationToken);
        if (!result.Success)
        {
            context.AddWarning(result.Message);
        }

        context.Report(0, 0, "执行事件脚本", "事件脚本已执行");
        context.SetResult(result);
    }
}
