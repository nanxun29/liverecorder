using LiveRecorder.Application.Abstractions.Operations;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Domain.Enums;
using LiveRecorder.Infrastructure.Services;

namespace LiveRecorder.Infrastructure.Services.Operations.Handlers;

/// <summary>Payload carrying a record session id (artifact upload).</summary>
public sealed class RecordSessionOperationPayload
{
    public Guid SessionId { get; set; }
}

/// <summary>
/// Uploads all artifacts of a record session. OpenList targets only enqueue (as before); synchronous
/// targets (WebDAV/S3) really transfer here, so this must never run inside a request.
/// </summary>
public sealed class UploadSessionOperationHandler : IOperationJobHandler
{
    private readonly RecordUploadService _recordUploadService;

    public UploadSessionOperationHandler(RecordUploadService recordUploadService)
    {
        _recordUploadService = recordUploadService;
    }

    public string Kind => OperationJobKinds.UploadSession;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var payload = context.DeserializePayload<RecordSessionOperationPayload>()
            ?? throw new InvalidOperationException("上传参数无效。");
        if (payload.SessionId == Guid.Empty)
        {
            throw new InvalidOperationException("上传参数缺少会话 ID。");
        }

        context.Report(0, 0, "上传会话产物", $"会话 {payload.SessionId}");
        var result = await _recordUploadService.UploadSessionAsync(payload.SessionId, cancellationToken);

        var queued = result.Items.Count(static item =>
            item.Success && item.UploadStatus is RecordArtifactUploadStatus.Queued or RecordArtifactUploadStatus.WaitingRetry);
        var failed = result.Items.Count(static item => !item.Success || item.UploadStatus == RecordArtifactUploadStatus.Failed);
        foreach (var item in result.Items.Where(static item => !item.Success || item.UploadStatus == RecordArtifactUploadStatus.Failed).Take(20))
        {
            context.AddWarning($"{item.RecordTaskId}：{item.Message}");
        }

        context.Report(0, 0, "上传会话产物", $"已提交 {result.Items.Count} 个产物（排队 {queued}，失败 {failed}）");
        context.SetResult(result);
    }
}

/// <summary>Uploads (or retries) the artifacts of one record task.</summary>
public sealed class UploadTaskOperationHandler : IOperationJobHandler
{
    private readonly RecordUploadService _recordUploadService;

    public UploadTaskOperationHandler(RecordUploadService recordUploadService)
    {
        _recordUploadService = recordUploadService;
    }

    public string Kind => OperationJobKinds.UploadTask;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var payload = context.DeserializePayload<RecordTaskOperationPayload>()
            ?? throw new InvalidOperationException("上传参数无效。");
        if (payload.TaskId == Guid.Empty)
        {
            throw new InvalidOperationException("上传参数缺少任务 ID。");
        }

        context.Report(0, 0, "上传分片产物", $"任务 {payload.TaskId}");
        var result = await _recordUploadService.UploadTaskAsync(payload.TaskId, cancellationToken);
        if (!result.Success)
        {
            throw new InvalidOperationException(result.Message);
        }

        context.Report(0, 0, "上传分片产物", result.UploadStatus.ToString());
        context.SetResult(result);
    }
}

/// <summary>Retries every upload that matches the given filter, in the background.</summary>
public sealed class UploadRetryMatchingOperationHandler : IOperationJobHandler
{
    private readonly RecordUploadService _recordUploadService;

    public UploadRetryMatchingOperationHandler(RecordUploadService recordUploadService)
    {
        _recordUploadService = recordUploadService;
    }

    public string Kind => OperationJobKinds.UploadRetryMatching;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var request = context.DeserializePayload<RetryRecordArtifactUploadsRequest>()
            ?? new RetryRecordArtifactUploadsRequest();

        context.Report(0, 0, "重试上传", "正在重试匹配的上传…");
        var result = await _recordUploadService.RetryMatchingAsync(request, cancellationToken);
        foreach (var item in result.Items.Where(static item => !item.Success).Take(20))
        {
            context.AddWarning($"{item.RecordTaskId}：{item.Message}");
        }

        context.Report(0, 0, "重试上传", $"成功 {result.SuccessCount}，失败 {result.FailedCount}");
        context.SetResult(result);
    }
}

/// <summary>Builds and pushes the daily review report to the configured channels.</summary>
public sealed class DailyReportPushOperationHandler : IOperationJobHandler
{
    private readonly Application.Services.DailyReviewPushService _dailyReviewPushService;

    public DailyReportPushOperationHandler(Application.Services.DailyReviewPushService dailyReviewPushService)
    {
        _dailyReviewPushService = dailyReviewPushService;
    }

    public string Kind => OperationJobKinds.DailyReportPush;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var request = context.DeserializePayload<Application.Models.Reports.PushDailyReviewRequest>()
            ?? throw new InvalidOperationException("推送参数无效。");

        var channels = Application.Services.DailyReviewPushService.ResolveChannels(request.Channels);
        var total = channels.Count;
        context.Report(0, total, "生成日报", "正在汇总当日录制数据…", "个");

        var progress = new DelegatingProgress<int>(processed =>
            context.Report(processed, total, "推送日报", $"已推送 {processed}/{total} 个渠道", "个"));

        var result = await _dailyReviewPushService.PushAsync(request, progress, cancellationToken);
        foreach (var channelResult in result.Results.Where(static item => !item.Success))
        {
            context.AddWarning($"{channelResult.Channel}：{channelResult.Message}");
        }

        context.Report(total, total, "推送日报", "推送完成", "个");
        context.SetResult(result);
    }
}
