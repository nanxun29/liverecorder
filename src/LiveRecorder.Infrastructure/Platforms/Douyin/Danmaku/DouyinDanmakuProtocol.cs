using System.IO.Compression;
using System.Linq;
using System.Text;
using LiveRecorder.Application.Abstractions.Platforms;

namespace LiveRecorder.Infrastructure.Platforms.Douyin.Danmaku;

internal static class DouyinDanmakuProtocol
{
    public static DouyinDanmakuEnvelope Parse(byte[] payload)
    {
        if (payload.Length == 0)
        {
            return CreateEmptyEnvelope();
        }

        var candidates = new List<byte[]>();
        AddCandidate(candidates, payload);
        DouyinPushFrame? parsedPushFrame = null;

        if (TryGunzip(payload, out var gunzippedPayload))
        {
            AddCandidate(candidates, gunzippedPayload);
        }

        if (TryParsePushFrame(payload, out var pushFrame) &&
            pushFrame.Payload.Length > 0)
        {
            parsedPushFrame = pushFrame;
            AddCandidate(candidates, pushFrame.Payload);

            if (pushFrame.IsGzipEncoded && TryGunzip(pushFrame.Payload, out var gunzippedFramePayload))
            {
                AddCandidate(candidates, gunzippedFramePayload);
            }
        }

        DouyinDanmakuEnvelope? bestEnvelope = null;
        foreach (var candidate in candidates)
        {
            if (!TryParseResponse(candidate, out var envelope))
            {
                continue;
            }

            envelope = ApplyPushFrameMetadata(envelope, parsedPushFrame);

            if (bestEnvelope is null ||
                envelope.Events.Count > bestEnvelope.Events.Count ||
                (envelope.Events.Count == bestEnvelope.Events.Count &&
                 GetEnvelopeScore(envelope) > GetEnvelopeScore(bestEnvelope)))
            {
                bestEnvelope = envelope;
            }

            if (envelope.Events.Count > 0)
            {
                return envelope;
            }
        }

        return bestEnvelope ??
               (parsedPushFrame is { } metadataFrame
                   ? CreateEmptyEnvelope(metadataFrame.Cursor, metadataFrame.InternalExt, metadataFrame.LogId, metadataFrame.PayloadType)
                   : CreateEmptyEnvelope());
    }

    private static DouyinPushFrame ParsePushFrame(ReadOnlySpan<byte> data)
    {
        var payload = ReadOnlySpan<byte>.Empty;
        var payloadEncoding = string.Empty;
        var payloadType = string.Empty;
        string? logId = null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var index = 0;
        while (index < data.Length)
        {
            var tag = ReadVarint(data, ref index);
            var fieldNumber = (int)(tag >> 3);
            var wireType = (int)(tag & 0x07);

            switch (fieldNumber)
            {
                case 2 when wireType == 0:
                    logId = ReadVarint(data, ref index).ToString();
                    break;
                case 5 when wireType == 2:
                    var headerBytes = ReadLengthDelimited(data, ref index);
                    var (key, value) = ParseHeader(headerBytes);
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        headers[key] = value;
                        if (string.Equals(key, "compress_type", StringComparison.OrdinalIgnoreCase))
                        {
                            payloadEncoding = value;
                        }
                    }

                    break;
                case 6 when wireType == 2:
                    payloadEncoding = ReadString(data, ref index);
                    break;
                case 7 when wireType == 2:
                    payloadType = ReadString(data, ref index);
                    break;
                case 8 when wireType == 2:
                    payload = ReadLengthDelimited(data, ref index).ToArray();
                    break;
                default:
                    SkipField(data, ref index, wireType);
                    break;
            }
        }

        if (payload.Length > 0 &&
            (LooksLikeGzip(payload) ||
             payloadEncoding.Contains("gzip", StringComparison.OrdinalIgnoreCase) ||
             payloadType.Contains("response", StringComparison.OrdinalIgnoreCase)))
        {
            payload = TryGunzip(payload, out var decompressedPayload) ? decompressedPayload : payload.ToArray();
        }

        headers.TryGetValue("im-cursor", out var cursor);
        headers.TryGetValue("im-internal_ext", out var internalExt);

        return new DouyinPushFrame(
            payload.ToArray(),
            payloadEncoding.Contains("gzip", StringComparison.OrdinalIgnoreCase) || LooksLikeGzip(payload),
            logId,
            payloadType,
            cursor,
            internalExt);
    }

    private static bool TryParsePushFrame(ReadOnlySpan<byte> data, out DouyinPushFrame pushFrame)
    {
        try
        {
            pushFrame = ParsePushFrame(data);
            return true;
        }
        catch
        {
            pushFrame = default;
            return false;
        }
    }

    private static bool TryParseResponse(byte[] data, out DouyinDanmakuEnvelope envelope)
    {
        try
        {
            envelope = ParseResponse(data);
            return true;
        }
        catch
        {
            envelope = default!;
            return false;
        }
    }

    private static DouyinDanmakuEnvelope ParseResponse(ReadOnlySpan<byte> data)
    {
        var events = new List<DanmakuEvent>();
        string? cursor = null;
        string? internalExt = null;
        string? pushServer = null;
        string? liveCursor = null;
        TimeSpan pollInterval = TimeSpan.FromSeconds(1);
        TimeSpan heartbeatDuration = TimeSpan.Zero;
        var needAck = false;

        var index = 0;
        while (index < data.Length)
        {
            var tag = ReadVarint(data, ref index);
            var fieldNumber = (int)(tag >> 3);
            var wireType = (int)(tag & 0x07);

            switch (fieldNumber)
            {
                case 1 when wireType == 2:
                    var messageBytes = ReadLengthDelimited(data, ref index);
                    var danmakuEvent = ParseEnvelopeMessage(messageBytes);
                    if (danmakuEvent is not null)
                    {
                        events.Add(danmakuEvent);
                    }
                    break;
                case 2 when wireType == 2:
                    cursor = Encoding.UTF8.GetString(ReadLengthDelimited(data, ref index));
                    break;
                case 5 when wireType == 2:
                    internalExt = Encoding.UTF8.GetString(ReadLengthDelimited(data, ref index));
                    break;
                case 3 when wireType == 0:
                    pollInterval = TimeSpan.FromMilliseconds(Math.Max(500, (long)ReadVarint(data, ref index)));
                    break;
                case 8 when wireType == 0:
                    heartbeatDuration = TimeSpan.FromMilliseconds(Math.Max(0, (long)ReadVarint(data, ref index)));
                    break;
                case 9 when wireType == 0:
                    needAck = ReadVarint(data, ref index) != 0;
                    break;
                case 10 when wireType == 2:
                    pushServer = Encoding.UTF8.GetString(ReadLengthDelimited(data, ref index));
                    break;
                case 11 when wireType == 2:
                    liveCursor = Encoding.UTF8.GetString(ReadLengthDelimited(data, ref index));
                    break;
                default:
                    SkipField(data, ref index, wireType);
                    break;
            }
        }

        return new DouyinDanmakuEnvelope(
            events,
            cursor,
            internalExt,
            pollInterval,
            needAck,
            heartbeatDuration,
            pushServer,
            liveCursor,
            null,
            null);
    }

    private static int GetEnvelopeScore(DouyinDanmakuEnvelope envelope)
    {
        var score = 0;
        if (!string.IsNullOrWhiteSpace(envelope.Cursor))
        {
            score += 2;
        }

        if (!string.IsNullOrWhiteSpace(envelope.InternalExt))
        {
            score += 2;
        }

        if (envelope.PollInterval > TimeSpan.Zero)
        {
            score += 1;
        }

        if (!string.IsNullOrWhiteSpace(envelope.PushServer))
        {
            score += 1;
        }

        return score;
    }

    public static byte[] CreateHeartbeatFrame() => CreatePushFrame("hb");

    public static byte[] CreateAckFrame(string? internalExt, string? logId) =>
        CreatePushFrame("ack", string.IsNullOrEmpty(internalExt) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(internalExt), logId);

    private static DanmakuEvent? ParseEnvelopeMessage(ReadOnlySpan<byte> data)
    {
        string? method = null;
        ReadOnlySpan<byte> payload = [];

        var index = 0;
        while (index < data.Length)
        {
            var tag = ReadVarint(data, ref index);
            var fieldNumber = (int)(tag >> 3);
            var wireType = (int)(tag & 0x07);

            switch (fieldNumber)
            {
                case 1 when wireType == 2:
                    method = Encoding.UTF8.GetString(ReadLengthDelimited(data, ref index));
                    break;
                case 2 when wireType == 2:
                    payload = ReadLengthDelimited(data, ref index).ToArray();
                    break;
                default:
                    SkipField(data, ref index, wireType);
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(method) || payload.Length == 0)
        {
            return null;
        }

        var occurredAt = DateTimeOffset.UtcNow;
        return method switch
        {
            "WebcastChatMessage" => ParseChat(payload, occurredAt),
            "WebcastGiftMessage" => ParseGift(payload, occurredAt),
            "WebcastLikeMessage" => ParseLike(payload, occurredAt),
            "WebcastMemberMessage" => ParseMember(payload, occurredAt),
            "WebcastSocialMessage" => ParseSocial(payload, occurredAt),
            _ => new DanmakuEvent("other", null, null, method, occurredAt, Convert.ToBase64String(payload.ToArray()))
        };
    }

    private static DanmakuEvent ParseChat(ReadOnlySpan<byte> data, DateTimeOffset occurredAt)
    {
        string? user = null;
        string? userId = null;
        string? content = null;

        var index = 0;
        while (index < data.Length)
        {
            var tag = ReadVarint(data, ref index);
            var fieldNumber = (int)(tag >> 3);
            var wireType = (int)(tag & 0x07);

            switch (fieldNumber)
            {
                case 2 when wireType == 2:
                    (userId, user) = ParseUser(ReadLengthDelimited(data, ref index));
                    break;
                case 3 when wireType == 2:
                    content = Encoding.UTF8.GetString(ReadLengthDelimited(data, ref index));
                    break;
                default:
                    SkipField(data, ref index, wireType);
                    break;
            }
        }

        return new DanmakuEvent("chat", user, userId, content, occurredAt, Convert.ToBase64String(data.ToArray()));
    }

    private static DanmakuEvent ParseGift(ReadOnlySpan<byte> data, DateTimeOffset occurredAt)
    {
        string? user = null;
        string? userId = null;
        long giftId = 0;
        long repeatCount = 0;

        var index = 0;
        while (index < data.Length)
        {
            var tag = ReadVarint(data, ref index);
            var fieldNumber = (int)(tag >> 3);
            var wireType = (int)(tag & 0x07);

            switch (fieldNumber)
            {
                case 2 when wireType == 0:
                    giftId = (long)ReadVarint(data, ref index);
                    break;
                case 5 when wireType == 0:
                    repeatCount = (long)ReadVarint(data, ref index);
                    break;
                case 7 when wireType == 2:
                    (userId, user) = ParseUser(ReadLengthDelimited(data, ref index));
                    break;
                default:
                    SkipField(data, ref index, wireType);
                    break;
            }
        }

        var extra = new Dictionary<string, string>
        {
            ["giftId"] = giftId.ToString(),
            ["repeatCount"] = repeatCount.ToString()
        };
        return new DanmakuEvent("gift", user, userId, $"gift:{giftId} x{Math.Max(1, repeatCount)}", occurredAt, Convert.ToBase64String(data.ToArray()), extra);
    }

    private static DanmakuEvent ParseLike(ReadOnlySpan<byte> data, DateTimeOffset occurredAt)
    {
        string? user = null;
        string? userId = null;
        long count = 0;

        var index = 0;
        while (index < data.Length)
        {
            var tag = ReadVarint(data, ref index);
            var fieldNumber = (int)(tag >> 3);
            var wireType = (int)(tag & 0x07);

            switch (fieldNumber)
            {
                case 2 when wireType == 0:
                    count = (long)ReadVarint(data, ref index);
                    break;
                case 5 when wireType == 2:
                    (userId, user) = ParseUser(ReadLengthDelimited(data, ref index));
                    break;
                default:
                    SkipField(data, ref index, wireType);
                    break;
            }
        }

        return new DanmakuEvent(
            "like",
            user,
            userId,
            $"like x{Math.Max(1, count)}",
            occurredAt,
            Convert.ToBase64String(data.ToArray()),
            new Dictionary<string, string> { ["count"] = count.ToString() });
    }

    private static DanmakuEvent ParseMember(ReadOnlySpan<byte> data, DateTimeOffset occurredAt)
    {
        string? user = null;
        string? userId = null;

        var index = 0;
        while (index < data.Length)
        {
            var tag = ReadVarint(data, ref index);
            var fieldNumber = (int)(tag >> 3);
            var wireType = (int)(tag & 0x07);

            switch (fieldNumber)
            {
                case 2 when wireType == 2:
                    (userId, user) = ParseUser(ReadLengthDelimited(data, ref index));
                    break;
                default:
                    SkipField(data, ref index, wireType);
                    break;
            }
        }

        return new DanmakuEvent("member", user, userId, "member joined", occurredAt, Convert.ToBase64String(data.ToArray()));
    }

    private static DanmakuEvent ParseSocial(ReadOnlySpan<byte> data, DateTimeOffset occurredAt)
    {
        string? user = null;
        string? userId = null;
        long action = 0;

        var index = 0;
        while (index < data.Length)
        {
            var tag = ReadVarint(data, ref index);
            var fieldNumber = (int)(tag >> 3);
            var wireType = (int)(tag & 0x07);

            switch (fieldNumber)
            {
                case 2 when wireType == 2:
                    (userId, user) = ParseUser(ReadLengthDelimited(data, ref index));
                    break;
                case 4 when wireType == 0:
                    action = (long)ReadVarint(data, ref index);
                    break;
                default:
                    SkipField(data, ref index, wireType);
                    break;
            }
        }

        return new DanmakuEvent(
            "enter",
            user,
            userId,
            $"action:{action}",
            occurredAt,
            Convert.ToBase64String(data.ToArray()),
            new Dictionary<string, string> { ["action"] = action.ToString() });
    }

    private static (string? UserId, string? UserName) ParseUser(ReadOnlySpan<byte> data)
    {
        string? userId = null;
        string? userName = null;
        var index = 0;
        while (index < data.Length)
        {
            var tag = ReadVarint(data, ref index);
            var fieldNumber = (int)(tag >> 3);
            var wireType = (int)(tag & 0x07);

            switch (fieldNumber)
            {
                case 1 when wireType == 0:
                    userId = ReadVarint(data, ref index).ToString();
                    break;
                case 3 when wireType == 2:
                    userName = Encoding.UTF8.GetString(ReadLengthDelimited(data, ref index));
                    break;
                default:
                    SkipField(data, ref index, wireType);
                    break;
            }
        }

        return (userId, userName);
    }

    private static (string Key, string Value) ParseHeader(ReadOnlySpan<byte> data)
    {
        string key = string.Empty;
        string value = string.Empty;
        var index = 0;
        while (index < data.Length)
        {
            var tag = ReadVarint(data, ref index);
            var fieldNumber = (int)(tag >> 3);
            var wireType = (int)(tag & 0x07);

            switch (fieldNumber)
            {
                case 1 when wireType == 2:
                    key = Encoding.UTF8.GetString(ReadLengthDelimited(data, ref index));
                    break;
                case 2 when wireType == 2:
                    value = Encoding.UTF8.GetString(ReadLengthDelimited(data, ref index));
                    break;
                default:
                    SkipField(data, ref index, wireType);
                    break;
            }
        }

        return (key, value);
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> data, ref int index)
    {
        ulong result = 0;
        var shift = 0;
        while (index < data.Length)
        {
            var value = data[index++];
            result |= (ulong)(value & 0x7F) << shift;
            if ((value & 0x80) == 0)
            {
                return result;
            }

            shift += 7;
            if (shift > 63)
            {
                throw new InvalidDataException("Invalid protobuf varint.");
            }
        }

        throw new EndOfStreamException();
    }

    private static ReadOnlySpan<byte> ReadLengthDelimited(ReadOnlySpan<byte> data, ref int index)
    {
        var length = checked((int)ReadVarint(data, ref index));
        if (length < 0 || index + length > data.Length)
        {
            throw new InvalidDataException("Invalid protobuf length-delimited field.");
        }

        var result = data.Slice(index, length);
        index += length;
        return result;
    }

    private static string ReadString(ReadOnlySpan<byte> data, ref int index) =>
        Encoding.UTF8.GetString(ReadLengthDelimited(data, ref index));

    private static void SkipField(ReadOnlySpan<byte> data, ref int index, int wireType)
    {
        switch (wireType)
        {
            case 0:
                ReadVarint(data, ref index);
                return;
            case 1:
                index += 8;
                return;
            case 2:
                _ = ReadLengthDelimited(data, ref index);
                return;
            case 5:
                index += 4;
                return;
            default:
                throw new InvalidDataException($"Unsupported protobuf wire type: {wireType}");
        }
    }

    private static bool LooksLikeGzip(ReadOnlySpan<byte> data) =>
        data.Length >= 2 && data[0] == 0x1F && data[1] == 0x8B;

    private static bool TryGunzip(ReadOnlySpan<byte> data, out byte[] decompressed)
    {
        try
        {
            using var input = new MemoryStream(data.ToArray());
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            decompressed = output.ToArray();
            return true;
        }
        catch
        {
            decompressed = Array.Empty<byte>();
            return false;
        }
    }

    private static void AddCandidate(ICollection<byte[]> candidates, byte[] candidate)
    {
        if (candidate.Length == 0)
        {
            return;
        }

        if (candidates.Any(existing => existing.AsSpan().SequenceEqual(candidate)))
        {
            return;
        }

        candidates.Add(candidate);
    }

    private static DouyinDanmakuEnvelope ApplyPushFrameMetadata(
        DouyinDanmakuEnvelope envelope,
        DouyinPushFrame? pushFrame)
    {
        if (pushFrame is not { } frame)
        {
            return envelope;
        }

        return envelope with
        {
            Cursor = string.IsNullOrWhiteSpace(frame.Cursor) ? envelope.Cursor : frame.Cursor,
            InternalExt = string.IsNullOrWhiteSpace(frame.InternalExt) ? envelope.InternalExt : frame.InternalExt,
            LogId = frame.LogId,
            PayloadType = frame.PayloadType
        };
    }

    private static DouyinDanmakuEnvelope CreateEmptyEnvelope(
        string? cursor = null,
        string? internalExt = null,
        string? logId = null,
        string? payloadType = null) =>
        new([], cursor, internalExt, TimeSpan.FromSeconds(1), false, TimeSpan.Zero, null, null, logId, payloadType);

    private static byte[] CreatePushFrame(string payloadType, byte[]? payload = null, string? logId = null)
    {
        var buffer = new List<byte>(64);
        if (ulong.TryParse(logId, out var parsedLogId))
        {
            WriteVarintField(buffer, 2, parsedLogId);
        }

        WriteStringField(buffer, 7, payloadType);
        if (payload is { Length: > 0 })
        {
            WriteBytesField(buffer, 8, payload);
        }

        return buffer.ToArray();
    }

    private static void WriteVarintField(ICollection<byte> buffer, int fieldNumber, ulong value)
    {
        WriteVarint(buffer, (ulong)((fieldNumber << 3) | 0));
        WriteVarint(buffer, value);
    }

    private static void WriteStringField(ICollection<byte> buffer, int fieldNumber, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteBytesField(buffer, fieldNumber, bytes);
    }

    private static void WriteBytesField(ICollection<byte> buffer, int fieldNumber, byte[] value)
    {
        WriteVarint(buffer, (ulong)((fieldNumber << 3) | 2));
        WriteVarint(buffer, (ulong)value.Length);
        foreach (var item in value)
        {
            buffer.Add(item);
        }
    }

    private static void WriteVarint(ICollection<byte> buffer, ulong value)
    {
        while (value >= 0x80)
        {
            buffer.Add((byte)((value & 0x7F) | 0x80));
            value >>= 7;
        }

        buffer.Add((byte)value);
    }

    internal sealed record DouyinDanmakuEnvelope(
        IReadOnlyList<DanmakuEvent> Events,
        string? Cursor,
        string? InternalExt,
        TimeSpan PollInterval,
        bool NeedAck,
        TimeSpan HeartbeatDuration,
        string? PushServer,
        string? LiveCursor,
        string? LogId,
        string? PayloadType);

    private readonly record struct DouyinPushFrame(
        byte[] Payload,
        bool IsGzipEncoded,
        string? LogId,
        string? PayloadType,
        string? Cursor,
        string? InternalExt);
}
