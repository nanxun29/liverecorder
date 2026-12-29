using LiveRecorder.Application.Abstractions.Operations;
using LiveRecorder.Application.Models.LiveRooms;
using LiveRecorder.Application.Models.Operations;
using LiveRecorder.Application.Services;

namespace LiveRecorder.Infrastructure.Services.Operations.Handlers;

/// <summary>
/// Resolves short links or URLs that cannot be parsed locally and creates the live room in the background
/// so the HTTP request never hangs waiting for external platform redirects.
/// </summary>
public sealed class LiveRoomCreateOperationHandler : IOperationJobHandler
{
    private readonly LiveRoomService _liveRoomService;

    public LiveRoomCreateOperationHandler(LiveRoomService liveRoomService)
    {
        _liveRoomService = liveRoomService;
    }

    public string Kind => OperationJobKinds.LiveRoomCreate;

    public async Task ExecuteAsync(OperationJobExecutionContext context, CancellationToken cancellationToken)
    {
        var request = context.DeserializePayload<CreateLiveRoomRequest>()
            ?? throw new InvalidOperationException("新增直播间参数无效。");

        context.Report(0, 1, "解析直播间链接", "正在联网解析短链并检测状态...", "个");

        var createRequest = new CreateLiveRoomRequest
        {
            Url = request.Url,
            PlatformOverride = request.PlatformOverride,
            AnchorName = request.AnchorName,
            DetectImmediately = true
        };

        var room = await _liveRoomService.CreateAsync(createRequest, cancellationToken);
        var displayName = string.IsNullOrWhiteSpace(room.AnchorName) ? room.RoomId : $"{room.AnchorName} ({room.RoomId})";
        context.Report(1, 1, "解析直播间链接", $"已添加直播间 {displayName}", "个");
        context.SetResult(room);
    }
}
