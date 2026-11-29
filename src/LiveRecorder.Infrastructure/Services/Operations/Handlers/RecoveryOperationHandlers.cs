using LiveRecorder.Application.Abstractions.Operations;
using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Models.Operations;

namespace LiveRecorder.Infrastructure.Services.Operations.Handlers;

/// <summary>
/// Retries auto-started recordings for every recoverable live room. The old foreground version issued
/// one platform round trip per room inside a single HTTP request.
/// </summary>
public sealed class RecoveryRetryLiveRoomsOperationHandler : IOperationJobHandler
{
    private readonly RecoveryService _recoveryService;

    public RecoveryRetryLiveRoomsOperationHandler(RecoveryService recoveryService)
    {
        _recoveryService = recoveryService;
    }

    public string Kind => OperationJobKinds.RecoveryRetryLiveRooms;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var overview = await _recoveryService.GetOverviewAsync(cancellationToken);
        var rooms = overview.LiveRooms;
        var total = rooms.Count;
        context.Report(0, total, "重试开录", $"共 {total} 个直播间", "个");

        var success = 0;
        var failure = 0;
        var processed = 0;
        foreach (var room in rooms)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await _recoveryService.RetryLiveRoomAsync(room.LiveRoomId, cancellationToken);
            success += result.SuccessCount;
            failure += result.FailedCount;
            foreach (var message in result.Messages)
            {
                context.AddWarning(message);
            }

            processed++;
            context.Report(processed, total, "重试开录", $"已处理 {processed}/{total}", "个");
        }

        context.Report(total, total, "重试开录", $"成功 {success}，失败 {failure}", "个");
        context.SetResult(new { RequestedCount = total, SuccessCount = success, FailedCount = failure });
    }
}

/// <summary>Resumes every recoverable MP4 finalization in the background.</summary>
public sealed class RecoveryResumeFinalizationsOperationHandler : IOperationJobHandler
{
    private readonly RecoveryService _recoveryService;

    public RecoveryResumeFinalizationsOperationHandler(RecoveryService recoveryService)
    {
        _recoveryService = recoveryService;
    }

    public string Kind => OperationJobKinds.RecoveryResumeFinalizations;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var overview = await _recoveryService.GetOverviewAsync(cancellationToken);
        var finalizations = overview.Finalizations;
        var total = finalizations.Count;
        context.Report(0, total, "恢复转码", $"共 {total} 个任务", "个");

        var success = 0;
        var failure = 0;
        var processed = 0;
        foreach (var item in finalizations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await _recoveryService.ResumeFinalizationAsync(item.RecordTaskId, cancellationToken);
            success += result.SuccessCount;
            failure += result.FailedCount;
            foreach (var message in result.Messages)
            {
                context.AddWarning(message);
            }

            processed++;
            context.Report(processed, total, "恢复转码", $"已处理 {processed}/{total}", "个");
        }

        context.Report(total, total, "恢复转码", $"成功 {success}，失败 {failure}", "个");
        context.SetResult(new { RequestedCount = total, SuccessCount = success, FailedCount = failure });
    }
}

/// <summary>Resumes (or recovers) the finalization of a single record task.</summary>
public sealed class RecoveryResumeFinalizationOperationHandler : IOperationJobHandler
{
    private readonly RecoveryService _recoveryService;

    public RecoveryResumeFinalizationOperationHandler(RecoveryService recoveryService)
    {
        _recoveryService = recoveryService;
    }

    public string Kind => OperationJobKinds.RecoveryResumeFinalization;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var payload = context.DeserializePayload<RecordTaskOperationPayload>()
            ?? throw new InvalidOperationException("恢复参数无效。");
        if (payload.TaskId == Guid.Empty)
        {
            throw new InvalidOperationException("恢复参数缺少任务 ID。");
        }

        context.Report(0, 0, "恢复转码", $"任务 {payload.TaskId}");
        var result = await _recoveryService.ResumeFinalizationAsync(payload.TaskId, cancellationToken);
        if (result.SuccessCount == 0)
        {
            throw new InvalidOperationException(result.Messages.FirstOrDefault() ?? "无法恢复该任务的转码。");
        }

        context.Report(100, 100, "恢复转码", "转码已恢复", "%");
        context.SetResult(result);
    }
}

/// <summary>
/// Non destructive artifact repair, awaited with progress. Cancelling restores the repairable state
/// instead of reporting a failure.
/// </summary>
public sealed class RecoveryRepairArtifactOperationHandler : IOperationJobHandler
{
    private readonly IFfmpegService _ffmpegService;

    public RecoveryRepairArtifactOperationHandler(IFfmpegService ffmpegService)
    {
        _ffmpegService = ffmpegService;
    }

    public string Kind => OperationJobKinds.RecoveryRepairArtifact;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var payload = context.DeserializePayload<RecordTaskOperationPayload>()
            ?? throw new InvalidOperationException("修复参数无效。");
        if (payload.TaskId == Guid.Empty)
        {
            throw new InvalidOperationException("修复参数缺少任务 ID。");
        }

        context.Report(0, 0, "修复录制产物", $"任务 {payload.TaskId}");

        var work = _ffmpegService.ExecuteArtifactRepairAsync(payload.TaskId, cancellationToken);
        await PostProcessProgressMonitor.MonitorAsync(
            _ffmpegService,
            payload.TaskId,
            (percent, stage, detail) => context.Report(percent, percent.HasValue ? 100 : null, stage, detail),
            "修复中",
            work,
            cancellationToken);

        if (!await work)
        {
            throw new InvalidOperationException("无法启动修复：任务可能正在处理、文件缺失或可用空间不足。");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("修复已取消。", cancellationToken);
        }

        context.Report(100, 100, "修复完成", "非破坏性修复已完成", "%");
        context.SetResult(new { payload.TaskId, Repaired = true });
    }
}
