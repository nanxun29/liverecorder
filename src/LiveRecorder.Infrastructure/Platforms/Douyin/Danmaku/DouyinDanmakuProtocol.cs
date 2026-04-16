using System.IO.Compression;
using System.Text;
using LiveRecorder.Application.Abstractions.Platforms;

namespace LiveRecorder.Infrastructure.Platforms.Douyin.Danmaku;

internal static class DouyinDanmakuProtocol
{
    public static DouyinDanmakuEnvelope Parse(byte[] payload)
    {
        if (payload.Length == 0)
        {
            return new DouyinDanmakuEnvelope([], null, null, TimeSpan.FromSeconds(1));
        }

        var responseBytes = payload.AsSpan();
        var pushFrame = TryParsePushFrame(responseBytes);
        if (pushFrame.Payload.Length > 0)
        {
            responseBytes = pushFrame.Payload;
        }

        if (LooksLikeGzip(responseBytes))
        {
            responseBytes = Decompress(responseBytes);
        }

        var response = ParseResponse(responseBytes);
        return response;
    }

    private static DouyinPushFrame ParsePushFrame(ReadOnlySpan<byte> data)
    {
        var payload = ReadOnlySpan<byte>.Empty;
        var payloadEncoding = string.Empty;
        var payloadType = string.Empty;

        var index = 0;
        while (index < data.Length)
        {
            var tag = ReadVarint(data, ref index);
            var fieldNumber = (int)(tag >> 3);
            var wireType = (int)(tag & 0x07);

            switch (fieldNumber)
            {
                case 5 when wireType == 2:
                    var headerBytes = ReadLengthDelimited(data, ref index);
                    var (key, value) = ParseHeader(headerBytes);
                    if (string.Equals(key, "compress_type", StringComparison.OrdinalIgnoreCase))
                    {
                        payloadEncoding = value;
                    }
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
            payload = Decompress(payload);
        }

        return new DouyinPushFrame(payload.ToArray());
    }

    private static DouyinPushFrame TryParsePushFrame(ReadOnlySpan<byte> data)
    {
        try
        {
            return ParsePushFrame(data);
        }
        catch
        {
            return new DouyinPushFrame(Array.Empty<byte>());
        }
    }

    private static DouyinDanmakuEnvelope ParseResponse(ReadOnlySpan<byte> data)
    {
        var events = new List<DanmakuEvent>();
        string? cursor = null;
        string? internalExt = null;
        TimeSpan pollInterval = TimeSpan.FromSeconds(1);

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
                case 8 when wireType == 0:
                    pollInterval = TimeSpan.FromMilliseconds(Math.Max(500, (long)ReadVarint(data, ref index)));
                    break;
                default:
                    SkipField(data, ref index, wireType);
                    break;
            }
        }

        return new DouyinDanmakuEnvelope(events, cursor, internalExt, pollInterval);
    }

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

    private static byte[] Decompress(ReadOnlySpan<byte> data)
    {
        using var input = new MemoryStream(data.ToArray());
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }

    internal sealed record DouyinDanmakuEnvelope(
        IReadOnlyList<DanmakuEvent> Events,
        string? Cursor,
        string? InternalExt,
        TimeSpan PollInterval);

    private readonly record struct DouyinPushFrame(byte[] Payload);
}
