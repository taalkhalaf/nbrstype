using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NbrsType.BrowserIntegration;

public sealed record SessionMessage
{
    public int Version { get; init; } = 2;
    public required string Type { get; init; }
    public string? Id { get; init; }
    public string? SessionId { get; init; }
    public long? Sequence { get; init; }
    public string? Operation { get; init; }
    public string? Text { get; init; }
    public bool? Success { get; init; }
    public string? Code { get; init; }
    public int[]? Versions { get; init; }
    public string[]? Capabilities { get; init; }
    public int? SelectedVersion { get; init; }
    public override string ToString() => $"Browser protocol v{Version}: {Type}"; // never include text in diagnostics
}

public static class SessionProtocol
{
    public const int MaxControlBytes = 4096, MaxFrameBytes = 262144, MaxTextBytes = 65536, IdleTimeoutMs = 15000, AckTimeoutMs = 3000;
    public const long MaxSequence = 9007199254740991; // exact JavaScript integer
    public static readonly string[] Capabilities = ["field-session", "edit-ack", "heartbeat", "insert-text", "backspace", "line-break"];
    public static readonly string[] RequiredCapabilities = ["field-session", "edit-ack", "heartbeat"];
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static byte[] Encode(SessionMessage message)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, Options);
        if (bytes.Length > MaxFrameBytes) throw new BrowserProtocolException("MessageTooLarge");
        return bytes;
    }

    public static bool IsV1(ReadOnlyMemory<byte> bytes)
    {
        try { using var doc = JsonDocument.Parse(bytes); return doc.RootElement.TryGetProperty("version", out var v) && v.TryGetInt32(out var n) && n == 1; }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return false; }
    }

    public static SessionMessage Parse(ReadOnlyMemory<byte> bytes, bool fromExtension)
    {
        if (bytes.Length > (fromExtension ? MaxControlBytes : MaxFrameBytes)) throw new BrowserProtocolException("MessageTooLarge");
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new BrowserProtocolException("InvalidMessage");
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in root.EnumerateObject())
                if (!names.Add(p.Name)) throw new BrowserProtocolException("InvalidMessage");
            var type = root.GetProperty("type").GetString();
            string[] fields = (fromExtension, type) switch
            {
                (true, "Hello") => ["id", "versions", "capabilities"],
                (true, "Ping" or "OpenSession") => ["id"],
                (true, "CloseSession" or "Heartbeat") => ["id", "sessionId"],
                (true, "EditAck") => ["sessionId", "sequence", "success", "code"],
                (false, "HelloResult") => ["id", "success", "code", "selectedVersion", "capabilities"],
                (false, "Pong") => ["id"],
                (false, "SessionResult") => ["id", "success", "code"],
                (false, "SessionClosed" or "HeartbeatResult") => ["id", "sessionId", "success", "code"],
                (false, "SessionEnded") => ["sessionId", "code"],
                (false, "Edit") => ["sessionId", "sequence", "operation"],
                (false, "Error") => ["code"],
                _ => throw new BrowserProtocolException("UnknownMessage")
            };
            var expected = new HashSet<string>(fields, StringComparer.Ordinal) { "version", "type" };
            if (!fromExtension && type == "SessionResult" && root.GetProperty("success").GetBoolean()) expected.Add("sessionId");
            if (!fromExtension && type == "Error" && names.Contains("id")) expected.Add("id");
            if (!fromExtension && type == "Edit" && root.GetProperty("operation").GetString() == "InsertText") expected.Add("text");
            if (!names.SetEquals(expected)) throw new BrowserProtocolException("InvalidMessage");
            if (root.GetProperty("version").GetInt32() != 2) throw new BrowserProtocolException("UnsupportedVersion");
            foreach (var name in new[] { "id", "sessionId" })
                if (names.Contains(name) && (root.GetProperty(name).ValueKind != JsonValueKind.String ||
                    !Guid.TryParseExact(root.GetProperty(name).GetString(), "D", out _))) throw new BrowserProtocolException("InvalidMessage");
            if (names.Contains("sequence") && (!root.GetProperty("sequence").TryGetInt64(out var sequence) || sequence < 1 || sequence > MaxSequence))
                throw new BrowserProtocolException("InvalidSequence");
            if (names.Contains("success") && root.GetProperty("success").ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new BrowserProtocolException("InvalidMessage");
            if (names.Contains("code") && !Codes.Contains(root.GetProperty("code").GetString(), StringComparer.Ordinal))
                throw new BrowserProtocolException("InvalidMessage");
            if (type == "EditAck")
            {
                var code = root.GetProperty("code").GetString();
                if (code is not ("Applied" or "Rejected" or "FieldInvalid" or "UnsupportedOperation") ||
                    root.GetProperty("success").GetBoolean() != (code == "Applied")) throw new BrowserProtocolException("InvalidMessage");
            }
            if (type == "Hello")
            {
                var versions = root.GetProperty("versions").EnumerateArray().Select(v => v.GetInt32()).ToArray();
                if (versions.Length is 0 or > 4 || versions.Any(v => v < 1 || v > 100) || versions.Distinct().Count() != versions.Length)
                    throw new BrowserProtocolException("InvalidMessage");
            }
            if (names.Contains("capabilities"))
            {
                var caps = root.GetProperty("capabilities").EnumerateArray().Select(c => c.GetString()).ToArray();
                if (caps.Length > 16 || caps.Any(c => string.IsNullOrEmpty(c) || c.Length > 64 || c.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch != '-')) ||
                    caps.Distinct(StringComparer.Ordinal).Count() != caps.Length) throw new BrowserProtocolException("InvalidMessage");
                if (!fromExtension && caps.Any(c => !Capabilities.Contains(c!))) throw new BrowserProtocolException("InvalidMessage");
            }
            if (type == "HelloResult" && (root.GetProperty("selectedVersion").GetInt32() != (root.GetProperty("success").GetBoolean() ? 2 : 0)))
                throw new BrowserProtocolException("InvalidMessage");
            if (type == "HelloResult")
            {
                var success = root.GetProperty("success").GetBoolean();
                var code = root.GetProperty("code").GetString();
                var caps = root.GetProperty("capabilities").EnumerateArray().Select(c => c.GetString()).ToArray();
                if (success ? code != "Negotiated" || !RequiredCapabilities.All(caps.Contains) :
                    code is not ("UnsupportedVersion" or "UnsupportedCapabilities") || caps.Length != 0)
                    throw new BrowserProtocolException("InvalidMessage");
            }
            if (type == "SessionResult" && (root.GetProperty("success").GetBoolean()
                ? root.GetProperty("code").GetString() is not ("Opened" or "AlreadyVisible")
                : root.GetProperty("code").GetString() is not ("NoEligibleTarget" or "Busy" or "Disabled")))
                throw new BrowserProtocolException("InvalidMessage");
            if (type is "SessionClosed" or "HeartbeatResult" && (!root.GetProperty("success").GetBoolean() ||
                root.GetProperty("code").GetString() != (type == "SessionClosed" ? "Closed" : "Alive")))
                throw new BrowserProtocolException("InvalidMessage");
            if (type is "Error" or "SessionEnded" && root.GetProperty("code").GetString() is
                "Negotiated" or "Alive" or "Opened" or "AlreadyVisible" or "Applied") throw new BrowserProtocolException("InvalidMessage");
            if (type == "Edit")
            {
                var operation = root.GetProperty("operation").GetString();
                if (operation is not ("InsertText" or "Backspace" or "Enter")) throw new BrowserProtocolException("UnsupportedOperation");
                if (operation == "InsertText") ValidateText(root.GetProperty("text").GetString());
            }
            return JsonSerializer.Deserialize<SessionMessage>(bytes.Span, Options) ?? throw new BrowserProtocolException("InvalidMessage");
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        { throw new BrowserProtocolException("InvalidMessage"); }
    }

    public static void ValidateText(string? text)
    {
        try
        {
            if (string.IsNullOrEmpty(text) || text.Contains('\0') || Utf8.GetByteCount(text) > MaxTextBytes)
                throw new BrowserProtocolException("InvalidText");
        }
        catch (EncoderFallbackException) { throw new BrowserProtocolException("InvalidText"); }
    }

    public static readonly string[] Codes = ["Negotiated", "Alive", "Opened", "AlreadyVisible", "Closed", "Applied", "Rejected",
        "FieldInvalid", "UnsupportedOperation", "InvalidMessage", "MessageTooLarge", "TruncatedMessage", "UnsupportedVersion",
        "UnsupportedCapabilities", "UnknownMessage", "HelloRequired", "AlreadyNegotiated", "Busy", "NoEligibleTarget", "SessionEnded",
        "InvalidSession", "InvalidSequence", "DuplicateSequence", "SequenceExhausted", "AckTimeout", "IdleTimeout", "ConnectionClosed",
        "NativeTargetChanged", "UserSelectedWindows", "Disabled", "Unauthorized", "NotConfigured", "ApplicationUnavailable", "InternalError", "InvalidText"];
}
