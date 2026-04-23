using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using LiveRecorder.Application.Abstractions.Platforms;

namespace LiveRecorder.Infrastructure.Platforms.Bilibili.Danmaku;

internal static class BilibiliDanmakuProtocol
{
    private const short HeaderLength = 16;
    private const int OperationHeartbeat = 2;
    private const int OperationAuth = 7;
    private const int OperationMessage = 5;

    public static byte[] CreateAuthenticationPacket(string roomId, string token, string buvid3, long uid)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            uid,
            roomid = long.Parse(roomId),
            protover = 3,
            buvid = buvid3,
            platform = "web",
            type = 2,
            key = token
        });

        return CreatePacket(OperationAuth, payload);
    }

    public static byte[] CreateHeartbeatPacket() => CreatePacket(OperationHeartbeat, Array.Empty<byte>());

    public static IReadOnlyList<DanmakuEvent> Parse(byte[] payload)
    {
        var events = new List<DanmakuEvent>();
        ParsePackets(payload, events);
        return events;
    }

    private static byte[] CreatePacket(int operation, byte[] payload)
    {
        var buffer = new byte[HeaderLength + payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(0, 4), buffer.Length);
        BinaryPrimitives.WriteInt16BigEndian(buffer.AsSpan(4, 2), HeaderLength);
        BinaryPrimitives.WriteInt16BigEndian(buffer.AsSpan(6, 2), 1);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(8, 4), operation);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(12, 4), 1);
        payload.CopyTo(buffer.AsSpan(HeaderLength));
        return buffer;
    }

    private static void ParsePackets(ReadOnlySpan<byte> buffer, ICollection<DanmakuEvent> events)
    {
        var offset = 0;
        while (offset + HeaderLength <= buffer.Length)
        {
            var packetLength = BinaryPrimitives.ReadInt32BigEndian(buffer.Slice(offset, 4));
            if (packetLength <= HeaderLength || offset + packetLength > buffer.Length)
            {
                break;
            }

            var headerLength = BinaryPrimitives.ReadInt16BigEndian(buffer.Slice(offset + 4, 2));
            var version = BinaryPrimitives.ReadInt16BigEndian(buffer.Slice(offset + 6, 2));
            var operation = BinaryPrimitives.ReadInt32BigEndian(buffer.Slice(offset + 8, 4));
            var bodyOffset = offset + headerLength;
            var bodyLength = packetLength - headerLength;
            if (bodyLength > 0)
            {
                var body = buffer.Slice(bodyOffset, bodyLength);
                if (operation == OperationMessage)
                {
                    if (version == 2)
                    {
                        ParsePackets(DecompressZlib(body), events);
                    }
                    else if (version == 3)
                    {
                        ParsePackets(DecompressBrotli(body), events);
                    }
                    else
                    {
                        var danmakuEvent = ParseJsonEvent(body);
                        if (danmakuEvent is not null)
                        {
                            events.Add(danmakuEvent);
                        }
                    }
                }
            }

            offset += packetLength;
        }
    }

    private static DanmakuEvent? ParseJsonEvent(ReadOnlySpan<byte> payload)
    {
        var json = Encoding.UTF8.GetString(payload);
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var cmd = GetString(root, "cmd") ?? "UNKNOWN";
        var normalizedCmd = cmd.Split(':', 2)[0];
        var occurredAt = ResolveOccurredAt(root);

        return normalizedCmd switch
        {
            "DANMU_MSG" => ParseChatEvent(root, cmd, json, occurredAt),
            "SEND_GIFT" => ParseGiftEvent(root, cmd, json, occurredAt),
            "GUARD_BUY" => ParseGuardEvent(root, cmd, json, occurredAt),
            "INTERACT_WORD" => ParseInteractEvent(root, cmd, json, occurredAt),
            "LIKE_INFO_V3_CLICK" or "LIKE_INFO_V3_UPDATE" or "LIKE_INFO_V3_NOTICE" => ParseLikeEvent(root, cmd, json, occurredAt),
            "SUPER_CHAT_MESSAGE" => ParseSuperChatEvent(root, cmd, json, occurredAt),
            "LIVE" or "PREPARING" or "ROOM_CHANGE" or "ROOM_BLOCK_MSG" or "WARNING" => ParseStatusEvent(normalizedCmd.ToLowerInvariant(), cmd, json, occurredAt),
            _ => ParseOtherEvent(root, normalizedCmd.ToLowerInvariant(), cmd, json, occurredAt)
        };
    }

    private static DanmakuEvent ParseChatEvent(JsonElement root, string cmd, string rawPayload, DateTimeOffset occurredAt)
    {
        var info = TryGetArrayIndex(root, "info", 0);
        var content = TryGetArrayString(GetPropertyOrDefault(root, "info"), 1);
        var userElement = TryGetArrayIndex(GetPropertyOrDefault(root, "info"), 2) ?? default;
        var user = TryGetArrayString(userElement, 1);
        var userId = TryGetArrayString(userElement, 0);

        return new DanmakuEvent(
            "chat",
            user,
            userId,
            content,
            occurredAt,
            rawPayload,
            CreateExtra(("cmd", cmd), ("infoPresent", (info is not null).ToString())));
    }

    private static DanmakuEvent ParseGiftEvent(JsonElement root, string cmd, string rawPayload, DateTimeOffset occurredAt)
    {
        var data = GetPropertyOrDefault(root, "data");
        var giftName = GetString(data, "giftName");
        var count = GetString(data, "num") ?? "1";
        var content = string.IsNullOrWhiteSpace(giftName) ? null : $"{giftName} x{count}";

        return new DanmakuEvent(
            "gift",
            GetString(data, "uname"),
            GetString(data, "uid"),
            content,
            occurredAt,
            rawPayload,
            CreateExtra(("cmd", cmd), ("giftName", giftName), ("count", count)));
    }

    private static DanmakuEvent ParseGuardEvent(JsonElement root, string cmd, string rawPayload, DateTimeOffset occurredAt)
    {
        var data = GetPropertyOrDefault(root, "data");
        return new DanmakuEvent(
            "member",
            GetString(data, "username"),
            GetString(data, "uid"),
            $"guard x{GetString(data, "num") ?? "1"}",
            occurredAt,
            rawPayload,
            CreateExtra(("cmd", cmd), ("guardLevel", GetString(data, "guard_level"))));
    }

    private static DanmakuEvent ParseInteractEvent(JsonElement root, string cmd, string rawPayload, DateTimeOffset occurredAt)
    {
        var data = GetPropertyOrDefault(root, "data");
        var msgType = GetInt(data, "msg_type") ?? 0;
        var content = msgType switch
        {
            1 => "entered the room",
            2 => "followed the room",
            3 => "shared the room",
            _ => "interacted"
        };

        return new DanmakuEvent(
            msgType is 1 ? "enter" : "member",
            GetString(data, "uname"),
            GetString(data, "uid"),
            content,
            occurredAt,
            rawPayload,
            CreateExtra(("cmd", cmd), ("msgType", msgType.ToString())));
    }

    private static DanmakuEvent ParseLikeEvent(JsonElement root, string cmd, string rawPayload, DateTimeOffset occurredAt)
    {
        var data = GetPropertyOrDefault(root, "data");
        return new DanmakuEvent(
            "like",
            GetString(data, "uname"),
            GetString(data, "uid"),
            GetString(data, "like_text") ?? GetString(data, "click_count") ?? "liked",
            occurredAt,
            rawPayload,
            CreateExtra(("cmd", cmd)));
    }

    private static DanmakuEvent ParseSuperChatEvent(JsonElement root, string cmd, string rawPayload, DateTimeOffset occurredAt)
    {
        var data = GetPropertyOrDefault(root, "data");
        var userInfo = GetPropertyOrDefault(data, "user_info");
        return new DanmakuEvent(
            "superchat",
            GetString(userInfo, "uname"),
            GetString(data, "uid"),
            GetString(data, "message"),
            occurredAt,
            rawPayload,
            CreateExtra(("cmd", cmd), ("price", GetString(data, "price"))));
    }

    private static DanmakuEvent ParseStatusEvent(string type, string cmd, string rawPayload, DateTimeOffset occurredAt)
    {
        return new DanmakuEvent(
            type,
            null,
            null,
            null,
            occurredAt,
            rawPayload,
            CreateExtra(("cmd", cmd)));
    }

    private static DanmakuEvent ParseOtherEvent(JsonElement root, string type, string cmd, string rawPayload, DateTimeOffset occurredAt)
    {
        var data = GetPropertyOrDefault(root, "data");
        return new DanmakuEvent(
            string.IsNullOrWhiteSpace(type) ? "other" : type,
            GetString(data, "uname") ?? GetString(data, "username"),
            GetString(data, "uid"),
            GetString(data, "msg") ?? GetString(data, "giftName") ?? GetString(data, "message"),
            occurredAt,
            rawPayload,
            CreateExtra(("cmd", cmd)));
    }

    private static DateTimeOffset ResolveOccurredAt(JsonElement root)
    {
        var candidates = new[]
        {
            GetInt64(root, "timestamp"),
            GetInt64(root, "ts"),
            GetNestedInt64(root, "data", "timestamp"),
            GetNestedInt64(root, "data", "send_time"),
            GetNestedInt64(root, "data", "start_time"),
            GetNestedInt64(root, "data", "time")
        };

        foreach (var candidate in candidates)
        {
            if (!candidate.HasValue || candidate <= 0)
            {
                continue;
            }

            return candidate > 9_999_999_999
                ? DateTimeOffset.FromUnixTimeMilliseconds(candidate.Value)
                : DateTimeOffset.FromUnixTimeSeconds(candidate.Value);
        }

        return DateTimeOffset.UtcNow;
    }

    private static byte[] DecompressZlib(ReadOnlySpan<byte> payload)
    {
        using var input = payload.Length > 2 && payload[0] == 0x78
            ? new MemoryStream(payload[2..].ToArray(), writable: false)
            : new MemoryStream(payload.ToArray(), writable: false);
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        deflate.CopyTo(output);
        return output.ToArray();
    }

    private static byte[] DecompressBrotli(ReadOnlySpan<byte> payload)
    {
        using var input = new MemoryStream(payload.ToArray(), writable: false);
        using var brotli = new BrotliStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        brotli.CopyTo(output);
        return output.ToArray();
    }

    private static IReadOnlyDictionary<string, string>? CreateExtra(params (string Key, string? Value)[] pairs)
    {
        var dictionary = pairs
            .Where(static pair => !string.IsNullOrWhiteSpace(pair.Value))
            .ToDictionary(static pair => pair.Key, static pair => pair.Value!, StringComparer.OrdinalIgnoreCase);
        return dictionary.Count == 0 ? null : dictionary;
    }

    private static bool TryGetProperty(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    private static JsonElement GetPropertyOrDefault(JsonElement element, string propertyName) =>
        TryGetProperty(element, propertyName, out var value) ? value : default;

    private static JsonElement? TryGetArrayIndex(JsonElement element, string propertyName, int index)
    {
        if (!TryGetProperty(element, propertyName, out var value) || value.ValueKind != JsonValueKind.Array || value.GetArrayLength() <= index)
        {
            return null;
        }

        return value[index];
    }

    private static JsonElement? TryGetArrayIndex(JsonElement element, int index)
    {
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() <= index)
        {
            return null;
        }

        return element[index];
    }

    private static string? TryGetArrayString(JsonElement element, int index)
    {
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() <= index)
        {
            return null;
        }

        return ReadScalarString(element[index]);
    }

    private static string? GetString(JsonElement element, string propertyName) =>
        TryGetProperty(element, propertyName, out var value) ? ReadScalarString(value) : null;

    private static int? GetInt(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var intValue)
            ? intValue
            : int.TryParse(ReadScalarString(value), out intValue)
                ? intValue
                : null;
    }

    private static long? GetInt64(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var longValue)
            ? longValue
            : long.TryParse(ReadScalarString(value), out longValue)
                ? longValue
                : null;
    }

    private static long? GetNestedInt64(JsonElement element, string parentPropertyName, string propertyName)
    {
        if (!TryGetProperty(element, parentPropertyName, out var parent))
        {
            return null;
        }

        return GetInt64(parent, propertyName);
    }

    private static string? ReadScalarString(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => bool.TrueString.ToLowerInvariant(),
            JsonValueKind.False => bool.FalseString.ToLowerInvariant(),
            _ => null
        };
}
