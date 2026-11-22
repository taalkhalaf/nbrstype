using System.Buffers.Binary;
using System.Text.Json;

namespace NbrsType.BrowserIntegration;

public sealed record BrowserRequest(int Version, string Id, string Command);
public sealed record BrowserReply(int Version, string? Id, bool Success, string Code)
{
    public static BrowserReply Fail(string code, string? id = null) => new(1, id, false, code);
    public static BrowserReply Opened(string id, bool alreadyVisible) => new(1, id, true, alreadyVisible ? "AlreadyVisible" : "Opened");
}

public sealed class BrowserProtocolException(string code) : IOException(code)
{
    public string Code { get; } = code;
}

/// <summary>Only a bounded open request. No field text, URLs, paths, keys or shell commands.</summary>
public static class BrowserProtocol
{
    public const int MaxMessageBytes = 4096;
    public const string OpenCommand = "OpenKeyboardForBrowserField";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static byte[] Encode<T>(T message) => JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);

    public static BrowserReply ParseReply(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length > MaxMessageBytes) throw new BrowserProtocolException("MessageTooLarge");
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
            var root = doc.RootElement;
            var fields = new HashSet<string>(StringComparer.Ordinal);
            if (root.ValueKind != JsonValueKind.Object) throw new BrowserProtocolException("InvalidResponse");
            foreach (var p in root.EnumerateObject()) if (!fields.Add(p.Name)) throw new BrowserProtocolException("InvalidResponse");
            if (!fields.SetEquals(["version", "id", "success", "code"]) || root.GetProperty("version").GetInt32() != 1 ||
                root.GetProperty("success").ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new BrowserProtocolException("InvalidResponse");
            var id = root.GetProperty("id");
            if (id.ValueKind != JsonValueKind.Null && (id.ValueKind != JsonValueKind.String || !Guid.TryParseExact(id.GetString(), "D", out _)))
                throw new BrowserProtocolException("InvalidResponse");
            var code = root.GetProperty("code").GetString();
            string[] known = ["Opened", "AlreadyVisible", "InvalidMessage", "UnsupportedVersion", "UnknownCommand", "MessageTooLarge",
                "TruncatedMessage", "NotConfigured", "Unauthorized", "ApplicationUnavailable", "NoEligibleTarget", "Busy", "InternalError", "ConnectionClosed", "Disabled", "InvalidResponse"];
            if (!known.Contains(code) || root.GetProperty("success").GetBoolean() != (code is "Opened" or "AlreadyVisible"))
                throw new BrowserProtocolException("InvalidResponse");
            return JsonSerializer.Deserialize<BrowserReply>(bytes.Span, JsonOptions)!;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        { throw new BrowserProtocolException("InvalidResponse"); }
    }

    public static (BrowserRequest? Request, BrowserReply? Error) Parse(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length > MaxMessageBytes) return (null, BrowserReply.Fail("MessageTooLarge"));
        string? id = null;
        try
        {
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return (null, BrowserReply.Fail("InvalidMessage"));
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
                if (!names.Add(property.Name) || property.Name is not ("version" or "id" or "command"))
                    return (null, BrowserReply.Fail("InvalidMessage"));
            if (names.Count != 3 || !root.TryGetProperty("id", out var identity) || identity.ValueKind != JsonValueKind.String ||
                !Guid.TryParseExact(identity.GetString(), "D", out _))
                return (null, BrowserReply.Fail("InvalidMessage"));
            id = identity.GetString();
            var version = root.GetProperty("version");
            if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number))
                return (null, BrowserReply.Fail("InvalidMessage", id));
            if (number != 1) return (null, BrowserReply.Fail("UnsupportedVersion", id));
            var command = root.GetProperty("command");
            if (command.ValueKind != JsonValueKind.String) return (null, BrowserReply.Fail("InvalidMessage", id));
            if (command.GetString() != OpenCommand) return (null, BrowserReply.Fail("UnknownCommand", id));
            return (new(1, id!, OpenCommand), null);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        { return (null, BrowserReply.Fail("InvalidMessage", id)); }
    }

    public static async Task<byte[]?> ReadFrameAsync(Stream input, CancellationToken cancellation = default, int maxBytes = MaxMessageBytes)
    {
        var header = new byte[4];
        if (await input.ReadAsync(header.AsMemory(0, 1), cancellation) == 0) return null;
        try { await input.ReadExactlyAsync(header.AsMemory(1), cancellation); }
        catch (EndOfStreamException) { throw new BrowserProtocolException("TruncatedMessage"); }
        var length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (length == 0) throw new BrowserProtocolException("InvalidMessage");
        if (length > maxBytes) throw new BrowserProtocolException("MessageTooLarge");
        var bytes = new byte[(int)length];
        try { await input.ReadExactlyAsync(bytes, cancellation); }
        catch (EndOfStreamException) { throw new BrowserProtocolException("TruncatedMessage"); }
        return bytes;
    }

    public static async Task WriteFrameAsync(Stream output, ReadOnlyMemory<byte> bytes, CancellationToken cancellation = default, int maxBytes = MaxMessageBytes)
    {
        if (bytes.Length == 0 || bytes.Length > maxBytes) throw new BrowserProtocolException("MessageTooLarge");
        var header = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)bytes.Length);
        await output.WriteAsync(header, cancellation);
        await output.WriteAsync(bytes, cancellation);
        await output.FlushAsync(cancellation);
    }

    // One request per browser-launched process. EOF never opens the keyboard; no automatic replay.
    public static async Task ServeOnceAsync(Stream input, Stream output,
        Func<BrowserRequest, CancellationToken, Task<BrowserReply>> handle, CancellationToken cancellation = default)
    {
        BrowserReply reply;
        string? requestId = null;
        try
        {
            var bytes = await ReadFrameAsync(input, cancellation);
            if (bytes is null) return;
            var parsed = Parse(bytes);
            requestId = parsed.Request?.Id;
            reply = parsed.Error ?? await handle(parsed.Request!, cancellation);
        }
        catch (BrowserProtocolException error) { reply = BrowserReply.Fail(error.Code); }
        catch (Exception error) when (error is not (IOException or OperationCanceledException))
        { reply = BrowserReply.Fail("InternalError", requestId); }
        await WriteFrameAsync(output, Encode(reply), cancellation);
    }
}
