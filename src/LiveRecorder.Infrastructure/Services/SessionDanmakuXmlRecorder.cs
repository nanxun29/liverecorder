using System.Collections.Concurrent;
using System.Security;
using System.Text;
using LiveRecorder.Application.Abstractions.Platforms;
using LiveRecorder.Domain.Enums;

namespace LiveRecorder.Infrastructure.Services;

internal sealed class SessionDanmakuXmlRecorder : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly LivePlatformType _platformType;
    private readonly Guid _liveRoomId;
    private readonly Guid _recordSessionId;
    private readonly string _roomId;

    private DanmakuSegmentWriter? _currentWriter;
    private readonly ConcurrentDictionary<Guid, DanmakuSegmentSummary> _completedSummaries = new();

    public SessionDanmakuXmlRecorder(
        LivePlatformType platformType,
        Guid liveRoomId,
        Guid recordSessionId,
        string roomId)
    {
        _platformType = platformType;
        _liveRoomId = liveRoomId;
        _recordSessionId = recordSessionId;
        _roomId = roomId;
    }

    public async Task StartSegmentAsync(Guid recordTaskId, int segmentIndex, string videoFilePath, DateTimeOffset startedAt)
    {
        await _gate.WaitAsync();
        try
        {
            if (_currentWriter is not null)
            {
                var summary = await _currentWriter.CloseAsync();
                _completedSummaries[_currentWriter.RecordTaskId] = summary;
            }

            _currentWriter = await DanmakuSegmentWriter.CreateAsync(
                _platformType,
                _liveRoomId,
                _recordSessionId,
                recordTaskId,
                _roomId,
                Math.Max(1, segmentIndex),
                GetDanmakuFilePath(videoFilePath),
                startedAt);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AppendAsync(DanmakuEvent danmakuEvent)
    {
        await _gate.WaitAsync();
        try
        {
            if (_currentWriter is null)
            {
                return;
            }

            await _currentWriter.AppendAsync(danmakuEvent);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<DanmakuSegmentSummary?> CompleteActiveSegmentAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_currentWriter is null)
            {
                return null;
            }

            var summary = await _currentWriter.CloseAsync();
            _completedSummaries[_currentWriter.RecordTaskId] = summary;
            _currentWriter = null;
            return summary;
        }
        finally
        {
            _gate.Release();
        }
    }

    public DanmakuSegmentSummary? TakeSummary(Guid recordTaskId)
    {
        if (_completedSummaries.TryRemove(recordTaskId, out var summary))
        {
            return summary;
        }

        if (_currentWriter is not null && _currentWriter.RecordTaskId == recordTaskId)
        {
            return _currentWriter.ToSummary();
        }

        return null;
    }

    public async ValueTask DisposeAsync()
    {
        await CompleteActiveSegmentAsync();
        _gate.Dispose();
    }

    public static string GetDanmakuFilePath(string videoFilePath) =>
        Path.ChangeExtension(videoFilePath, ".xml");

    internal sealed record DanmakuSegmentSummary(Guid RecordTaskId, string FilePath, int MessageCount);

    private sealed class DanmakuSegmentWriter
    {
        private readonly StreamWriter _writer;
        private readonly DateTimeOffset _startedAt;
        private bool _closed;

        private DanmakuSegmentWriter(
            Guid recordTaskId,
            int segmentIndex,
            string filePath,
            DateTimeOffset startedAt,
            StreamWriter writer)
        {
            RecordTaskId = recordTaskId;
            SegmentIndex = segmentIndex;
            FilePath = filePath;
            _startedAt = startedAt;
            _writer = writer;
        }

        public Guid RecordTaskId { get; }

        public int SegmentIndex { get; }

        public string FilePath { get; }

        public int MessageCount { get; private set; }

        public static async Task<DanmakuSegmentWriter> CreateAsync(
            LivePlatformType platformType,
            Guid liveRoomId,
            Guid recordSessionId,
            Guid recordTaskId,
            string roomId,
            int segmentIndex,
            string filePath,
            DateTimeOffset startedAt)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            var writer = new StreamWriter(filePath, false, new UTF8Encoding(false));
            await writer.WriteLineAsync("""<?xml version="1.0" encoding="UTF-8"?>""");
            await writer.WriteLineAsync(
                $"""<i platform="{Escape(platformType.ToString())}" roomId="{Escape(roomId)}" liveRoomId="{liveRoomId}" recordSessionId="{recordSessionId}" recordTaskId="{recordTaskId}" segmentIndex="{segmentIndex}" startedAt="{startedAt:O}">""");
            await writer.FlushAsync();

            return new DanmakuSegmentWriter(recordTaskId, segmentIndex, filePath, startedAt, writer);
        }

        public async Task AppendAsync(DanmakuEvent danmakuEvent)
        {
            if (_closed)
            {
                return;
            }

            var offsetSeconds = Math.Max(0, (danmakuEvent.OccurredAt - _startedAt).TotalSeconds);
            var timestamp = danmakuEvent.OccurredAt.ToUnixTimeMilliseconds();
            if (string.Equals(danmakuEvent.Type, "chat", StringComparison.OrdinalIgnoreCase))
            {
                var content = Escape(danmakuEvent.Content ?? string.Empty);
                var user = Escape(danmakuEvent.User ?? string.Empty);
                var userId = Escape(danmakuEvent.UserId ?? "0");
                var raw = Escape(CompactRawPayload(danmakuEvent.RawPayload));
                await _writer.WriteLineAsync(
                    $"""  <d p="{offsetSeconds:F1},1,25,16777215,{timestamp},0,{userId},0" user="{user}" type="chat" raw="{raw}">{content}</d>""");
            }
            else
            {
                var extraAttributes = string.Empty;
                if (danmakuEvent.Extra is not null)
                {
                    extraAttributes = string.Join(
                        string.Empty,
                        danmakuEvent.Extra.Select(pair => $" {Escape(pair.Key)}=\"{Escape(pair.Value)}\""));
                }

                await _writer.WriteLineAsync(
                    $"""  <event type="{Escape(danmakuEvent.Type)}" ts="{timestamp}" offset="{offsetSeconds:F1}" user="{Escape(danmakuEvent.User ?? string.Empty)}" userId="{Escape(danmakuEvent.UserId ?? string.Empty)}" content="{Escape(danmakuEvent.Content ?? string.Empty)}" raw="{Escape(CompactRawPayload(danmakuEvent.RawPayload))}"{extraAttributes} />""");
            }

            MessageCount++;
            await _writer.FlushAsync();
        }

        public async Task<DanmakuSegmentSummary> CloseAsync()
        {
            if (!_closed)
            {
                await _writer.WriteLineAsync("</i>");
                await _writer.FlushAsync();
                await _writer.DisposeAsync();
                _closed = true;
            }

            return ToSummary();
        }

        public DanmakuSegmentSummary ToSummary() => new(RecordTaskId, FilePath, MessageCount);

        private static string Escape(string input) => SecurityElement.Escape(input) ?? string.Empty;

        private static string CompactRawPayload(string rawPayload)
        {
            if (string.IsNullOrWhiteSpace(rawPayload))
            {
                return string.Empty;
            }

            var compact = rawPayload.Trim();
            return compact.Length <= 512 ? compact : compact[..512];
        }
    }
}
