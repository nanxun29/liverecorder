using LiveRecorder.Application.Abstractions.Operations;
using LiveRecorder.Application.Abstractions.Scripting;
using LiveRecorder.Application.Models.LiveRooms;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Models.RecordTasks;
using LiveRecorder.Application.Models.Settings;
using LiveRecorder.Application.Services;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Infrastructure.Services.Operations.Handlers;

public sealed class LiveRoomIdOperationPayload
{
    public Guid LiveRoomId { get; set; }
}

public sealed class RecoveryAcceptArtifactOperationPayload
{
    public Guid TaskId { get; set; }

    public bool ConfirmShortArtifact { get; set; }
}

/// <summary>Starts a manual recording session in the background so UI buttons never block on upstream probes or FFmpeg startup.</summary>
public sealed class RecordTaskStartOperationHandler : IOperationJobHandler
{
    private readonly RecordService _recordService;

    public RecordTaskStartOperationHandler(RecordService recordService)
    {
        _recordService = recordService;
    }

    public string Kind => OperationJobKinds.RecordTaskStart;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var request = context.DeserializePayload<StartRecordTaskRequest>()
            ?? throw new InvalidOperationException("启动录制参数无效。");
        if (request.LiveRoomId == Guid.Empty)
        {
            throw new InvalidOperationException("启动录制缺少直播间 ID。");
        }

        context.Report(0, 1, "启动录制", "正在检测直播状态并拉起录制进程…", "个");
        var task = await _recordService.StartAsync(request, cancellationToken);
        context.Report(1, 1, "启动录制", "录制已启动", "个");
        context.SetResult(task);
    }
}

/// <summary>Refreshes a single live room's online status and metadata in the background.</summary>
public sealed class LiveRoomRefreshOperationHandler : IOperationJobHandler
{
    private readonly LiveRoomService _liveRoomService;

    public LiveRoomRefreshOperationHandler(LiveRoomService liveRoomService)
    {
        _liveRoomService = liveRoomService;
    }

    public string Kind => OperationJobKinds.LiveRoomRefresh;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var payload = context.DeserializePayload<LiveRoomIdOperationPayload>()
            ?? throw new InvalidOperationException("检测参数无效。");
        if (payload.LiveRoomId == Guid.Empty)
        {
            throw new InvalidOperationException("检测参数缺少直播间 ID。");
        }

        context.Report(0, 1, "检测开播状态", "正在联网检测直播间信息…", "个");
        var updated = await _liveRoomService.RefreshStatusAsync(payload.LiveRoomId, cancellationToken);
        var stateLabel = updated.AvailabilityStatus == LiveRoomAvailabilityStatus.Live ? "直播中" : "未开播";
        context.Report(1, 1, "检测完成", $"{updated.AnchorName ?? updated.RoomId}：{stateLabel}", "个");
        context.SetResult(updated);
    }
}

/// <summary>Deletes one or more live rooms (gracefully stopping any active FFmpeg session and optionally cleaning local files).</summary>
public sealed class LiveRoomDeleteOperationHandler : IOperationJobHandler
{
    private readonly LiveRoomService _liveRoomService;

    public LiveRoomDeleteOperationHandler(LiveRoomService liveRoomService)
    {
        _liveRoomService = liveRoomService;
    }

    public string Kind => OperationJobKinds.LiveRoomDelete;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var request = context.DeserializePayload<BatchDeleteLiveRoomsRequest>()
            ?? throw new InvalidOperationException("删除直播间参数无效。");
        var ids = request.LiveRoomIds.Where(static id => id != Guid.Empty).Distinct().ToArray();
        if (ids.Length == 0)
        {
            throw new InvalidOperationException("未指定要删除的直播间。");
        }

        context.Report(0, ids.Length, "删除直播间", $"共 {ids.Length} 个直播间", "个");
        var progress = new DelegatingProgress<int>(processed =>
            context.Report(processed, ids.Length, "删除直播间", $"已处理 {processed}/{ids.Length}", "个"));

        var result = await _liveRoomService.DeleteBatchAsync(
            new BatchDeleteLiveRoomsRequest
            {
                LiveRoomIds = ids,
                DeleteFiles = request.DeleteFiles
            },
            progress,
            cancellationToken);

        foreach (var item in result.Items.Where(static item => !item.Success).Take(20))
        {
            context.AddWarning(item.ErrorMessage ?? $"直播间 {item.LiveRoomId} 删除失败");
        }

        if (result.SuccessCount == 0 && result.FailedCount > 0)
        {
            throw new InvalidOperationException(result.Items.FirstOrDefault(static item => !item.Success)?.ErrorMessage ?? "删除直播间失败。");
        }

        context.Report(ids.Length, ids.Length, "删除完成", $"成功 {result.SuccessCount}，失败 {result.FailedCount}", "个");
        context.SetResult(result);
    }
}

/// <summary>Submits or runs uploads for a batch of record tasks in a single cancellable background job.</summary>
public sealed class UploadBatchTasksOperationHandler : IOperationJobHandler
{
    private readonly RecordUploadService _recordUploadService;

    public UploadBatchTasksOperationHandler(RecordUploadService recordUploadService)
    {
        _recordUploadService = recordUploadService;
    }

    public string Kind => OperationJobKinds.UploadBatchTasks;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var request = context.DeserializePayload<BatchUploadRecordTasksRequest>()
            ?? throw new InvalidOperationException("批量上传参数无效。");
        var taskIds = request.TaskIds.Where(static id => id != Guid.Empty).Distinct().ToArray();
        if (taskIds.Length == 0)
        {
            throw new InvalidOperationException("没有待上传的录制任务。");
        }

        context.Report(0, taskIds.Length, "批量上传", $"共 {taskIds.Length} 个产物", "个");
        var items = new List<RecordArtifactUploadItemResultDto>(taskIds.Length);
        var success = 0;
        var failed = 0;
        var processed = 0;

        foreach (var taskId in taskIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var itemResult = await _recordUploadService.UploadTaskAsync(taskId, cancellationToken);
                items.Add(itemResult);
                if (itemResult.Success)
                {
                    success++;
                }
                else
                {
                    failed++;
                    context.AddWarning($"{taskId}：{itemResult.Message}");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                context.AddWarning($"{taskId}：{ex.Message}");
                items.Add(new RecordArtifactUploadItemResultDto
                {
                    RecordTaskId = taskId,
                    Success = false,
                    Message = ex.Message,
                    UploadStatus = RecordArtifactUploadStatus.Failed
                });
            }

            processed++;
            context.Report(processed, taskIds.Length, "批量上传", $"已处理 {processed}/{taskIds.Length}", "个");
        }

        context.Report(taskIds.Length, taskIds.Length, "批量上传完成", $"成功 {success}，失败 {failed}", "个");
        context.SetResult(new
        {
            RequestedCount = taskIds.Length,
            SuccessCount = success,
            FailedCount = failed,
            Items = items
        });
    }
}

/// <summary>Retries auto-starting a single recoverable live room in the background.</summary>
public sealed class RecoveryRetryLiveRoomOperationHandler : IOperationJobHandler
{
    private readonly RecoveryService _recoveryService;

    public RecoveryRetryLiveRoomOperationHandler(RecoveryService recoveryService)
    {
        _recoveryService = recoveryService;
    }

    public string Kind => OperationJobKinds.RecoveryRetryLiveRoom;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var payload = context.DeserializePayload<LiveRoomIdOperationPayload>()
            ?? throw new InvalidOperationException("重试开录参数无效。");
        if (payload.LiveRoomId == Guid.Empty)
        {
            throw new InvalidOperationException("重试开录缺少直播间 ID。");
        }

        context.Report(0, 1, "重试开录", "正在检测直播间并尝试开录…", "个");
        var result = await _recoveryService.RetryLiveRoomAsync(payload.LiveRoomId, cancellationToken);
        foreach (var message in result.Messages.Take(10))
        {
            if (result.SuccessCount == 0)
            {
                context.AddWarning(message);
            }
        }

        if (result.SuccessCount == 0)
        {
            throw new InvalidOperationException(result.Messages.FirstOrDefault() ?? "重试开录未成功。");
        }

        context.Report(1, 1, "重试开录", result.Messages.FirstOrDefault() ?? "已重试开录", "个");
        context.SetResult(result);
    }
}

/// <summary>Accepts a failed recording artifact after ffprobe validation in the background.</summary>
public sealed class RecoveryAcceptArtifactOperationHandler : IOperationJobHandler
{
    private readonly RecoveryService _recoveryService;

    public RecoveryAcceptArtifactOperationHandler(RecoveryService recoveryService)
    {
        _recoveryService = recoveryService;
    }

    public string Kind => OperationJobKinds.RecoveryAcceptArtifact;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var payload = context.DeserializePayload<RecoveryAcceptArtifactOperationPayload>()
            ?? throw new InvalidOperationException("确认产物参数无效。");
        if (payload.TaskId == Guid.Empty)
        {
            throw new InvalidOperationException("确认产物缺少任务 ID。");
        }

        context.Report(0, 1, "验证产物", "正在使用 ffprobe 校验录制文件…", "个");
        var result = await _recoveryService.AcceptRecordingArtifactAsync(
            payload.TaskId,
            payload.ConfirmShortArtifact,
            cancellationToken);
        if (result.SuccessCount == 0)
        {
            throw new InvalidOperationException(result.Messages.FirstOrDefault() ?? "产物未能通过验证。");
        }

        context.Report(1, 1, "确认有效", result.Messages.FirstOrDefault() ?? "已确认为有效产物", "个");
        context.SetResult(result);
    }
}

/// <summary>Runs the user's event script test as a cancellable background operation (kills child process on cancel).</summary>
public sealed class SettingsTestEventScriptOperationHandler : IOperationJobHandler
{
    private readonly IEventScriptService _eventScriptService;

    public SettingsTestEventScriptOperationHandler(IEventScriptService eventScriptService)
    {
        _eventScriptService = eventScriptService;
    }

    public string Kind => OperationJobKinds.SettingsTestEventScript;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var request = context.DeserializePayload<TestEventScriptRequest>()
            ?? throw new InvalidOperationException("测试脚本参数无效。");

        context.Report(0, 1, "执行测试脚本", "正在运行事件脚本…", "个");
        var result = await _eventScriptService.TestAsync(request, cancellationToken);
        context.SetResult(result);

        if (!result.Success)
        {
            throw new InvalidOperationException(result.Message);
        }

        context.Report(1, 1, "测试脚本完成", result.Message, "个");
    }
}
