using LiveRecorder.Application.Abstractions.Operations;
using LiveRecorder.Application.Models.LiveRooms;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Services;

namespace LiveRecorder.Infrastructure.Services.Operations.Handlers;

/// <summary>
/// Imports live rooms (share links) in the background. Each line can hit the platform over HTTP and
/// may even start a recording, which is why this used to block a request for minutes.
/// </summary>
public sealed class LiveRoomImportOperationHandler : IOperationJobHandler
{
    private readonly LiveRoomService _liveRoomService;

    public LiveRoomImportOperationHandler(LiveRoomService liveRoomService)
    {
        _liveRoomService = liveRoomService;
    }

    public string Kind => OperationJobKinds.LiveRoomImport;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var request = context.DeserializePayload<ImportLiveRoomsRequest>()
            ?? throw new InvalidOperationException("导入参数无效。");

        var total = CountLines(request.Content);
        context.Report(0, total, "导入直播间", $"共 {total} 条待处理", "条");

        var progress = new DelegatingProgress<int>(processed =>
            context.Report(processed, total, "导入直播间", $"已处理 {processed}/{total}", "条"));

        var result = await _liveRoomService.ImportAsync(request, cancellationToken, progress);
        foreach (var item in result.Items.Where(static item => !item.Success))
        {
            context.AddWarning($"第 {item.LineNumber} 行：{item.ErrorMessage ?? "导入失败"}");
        }

        context.Report(total, total, "导入直播间", $"成功 {result.SuccessCount} 条，失败 {result.FailedCount} 条", "条");
        context.SetResult(new
        {
            result.TotalCount,
            result.SuccessCount,
            result.FailedCount,
            result.CreatedCount,
            result.UpdatedCount
        });
    }

    private static int CountLines(string? content) =>
        string.IsNullOrWhiteSpace(content)
            ? 0
            : content
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n')
                .Count(static line => !string.IsNullOrWhiteSpace(line));
}
