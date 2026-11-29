using LiveRecorder.Application.Abstractions.Operations;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Services;

namespace LiveRecorder.Infrastructure.Services.Operations.Handlers;

/// <summary>
/// Deletes recording tasks (and optionally their files) in the background. File deletion is where the
/// old foreground version used to hang for a long time on slow storage.
/// </summary>
public sealed class RecordTaskDeleteOperationHandler : IOperationJobHandler
{
    private readonly RecordService _recordService;

    public RecordTaskDeleteOperationHandler(RecordService recordService)
    {
        _recordService = recordService;
    }

    public string Kind => OperationJobKinds.RecordTaskDelete;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var request = context.DeserializePayload<DeleteCompletedRecordTasksRequest>()
            ?? throw new InvalidOperationException("删除参数无效。");

        var total = request.TaskIds.Count;
        context.Report(0, total, "删除录制任务", $"共 {total} 个任务", "个");

        var progress = new DelegatingProgress<int>(processed =>
            context.Report(processed, total, "删除录制任务", $"已处理 {processed}/{total}", "个"));

        var result = await _recordService.DeleteTasksAsync(request, cancellationToken, progress);
        foreach (var warning in result.Warnings.Take(20))
        {
            context.AddWarning(warning);
        }

        context.Report(total, total, "删除录制任务", $"已删除 {result.DeletedTaskIds.Count} 个任务", "个");
        context.SetResult(new
        {
            DeletedTaskCount = result.DeletedTaskIds.Count,
            DeletedSessionCount = result.DeletedSessionIds.Count,
            DeletedFileCount = result.DeletedFilePaths.Count,
            DeletedDanmakuFileCount = result.DeletedDanmakuPaths.Count,
            WarningCount = result.Warnings.Count
        });
    }
}

/// <summary>Deletes every task whose media file has disappeared, in the background.</summary>
public sealed class RecordTaskDeleteMissingFilesOperationHandler : IOperationJobHandler
{
    private readonly RecordService _recordService;

    public RecordTaskDeleteMissingFilesOperationHandler(RecordService recordService)
    {
        _recordService = recordService;
    }

    public string Kind => OperationJobKinds.RecordTaskDeleteMissingFiles;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var request = context.DeserializePayload<DeleteMissingFileRecordTasksRequest>()
            ?? new DeleteMissingFileRecordTasksRequest();

        context.Report(0, 0, "扫描缺失文件", "正在扫描录制任务…");

        var progress = new DelegatingProgress<int>(processed =>
            context.Report(processed, 0, "删除缺失文件任务", $"已处理 {processed} 个任务", "个"));

        var result = await _recordService.DeleteMissingFileTasksAsync(request, cancellationToken, progress);
        foreach (var warning in result.Warnings.Take(20))
        {
            context.AddWarning(warning);
        }

        context.Report(0, 0, "删除缺失文件任务", $"已删除 {result.DeletedTaskIds.Count} 个任务");
        context.SetResult(new
        {
            DeletedTaskCount = result.DeletedTaskIds.Count,
            DeletedFileCount = result.DeletedFilePaths.Count,
            WarningCount = result.Warnings.Count
        });
    }
}
