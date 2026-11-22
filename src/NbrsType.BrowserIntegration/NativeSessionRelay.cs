using System.IO.Pipes;
using System.Security.Principal;

namespace NbrsType.BrowserIntegration;

/// <summary>Validated full-duplex stdio bridge. Authentication remains mandatory in the production entry point.</summary>
public static class NativeSessionRelay
{
    public static async Task RunAsync(Stream input, Stream output, string pipeName,
        Func<NamedPipeClientStream, bool> authenticate, CancellationToken cancellation = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        lifetime.CancelAfter(TimeSpan.FromSeconds(5));
        var first = await ReadAsync(input, lifetime.Token, SessionProtocol.MaxControlBytes);
        if (first is null) return;
        if (SessionProtocol.IsV1(first))
        {
            var parsed = BrowserProtocol.Parse(first);
            var reply = parsed.Error ?? await BrowserPipe.SendAsync(pipeName, parsed.Request!, authenticate, lifetime.Token);
            await WriteAsync(output, BrowserProtocol.Encode(reply), lifetime.Token, SessionProtocol.MaxControlBytes);
            return;
        }
        SessionProtocol.Parse(first, true);
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        try
        {
            using var connect = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            connect.CancelAfter(TimeSpan.FromSeconds(3));
            await pipe.ConnectAsync(connect.Token);
        }
        catch (OperationCanceledException)
        {
            await WriteAsync(output, SessionProtocol.Encode(new() { Type = "Error", Code = "ApplicationUnavailable" }), cancellation, SessionProtocol.MaxFrameBytes);
            return;
        }
        if (!authenticate(pipe))
        {
            await WriteAsync(output, SessionProtocol.Encode(new() { Type = "Error", Code = "Unauthorized" }), cancellation, SessionProtocol.MaxFrameBytes);
            return;
        }
        lifetime.CancelAfter(SessionProtocol.IdleTimeoutMs);
        await WriteAsync(pipe, first, lifetime.Token, SessionProtocol.MaxControlBytes);
        async Task PumpAsync(Stream source, Stream destination, bool fromExtension)
        {
            while (!lifetime.IsCancellationRequested)
            {
                var bytes = await ReadAsync(source, lifetime.Token,
                    fromExtension ? SessionProtocol.MaxControlBytes : SessionProtocol.MaxFrameBytes);
                if (bytes is null) return;
                SessionProtocol.Parse(bytes, fromExtension);
                lifetime.CancelAfter(SessionProtocol.IdleTimeoutMs);
                await WriteAsync(destination, bytes, lifetime.Token, fromExtension ? SessionProtocol.MaxControlBytes : SessionProtocol.MaxFrameBytes);
            }
        }
        var upstream = PumpAsync(input, pipe, true);
        var downstream = PumpAsync(pipe, output, false);
        try { await await Task.WhenAny(upstream, downstream); }
        finally
        {
            lifetime.Cancel();
            pipe.Dispose(); // EOF immediately revokes the application's session
            // Console stdin cancellation may be OS-dependent. Do not await its blocked read after peer EOF;
            // the short-lived native-host process now exits and Windows closes its inherited handles.
            _ = Task.WhenAll(upstream, downstream).ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
    }

    private static async Task<byte[]?> ReadAsync(Stream input, CancellationToken token, int limit)
    {
        var read = BrowserProtocol.ReadFrameAsync(input, token, limit);
        try { return await read.WaitAsync(token); }
        finally { Observe(read); }
    }
    private static async Task WriteAsync(Stream output, byte[] bytes, CancellationToken token, int limit)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(SessionProtocol.AckTimeoutMs);
        var write = BrowserProtocol.WriteFrameAsync(output, bytes, deadline.Token, limit);
        try { await write.WaitAsync(deadline.Token); }
        finally { Observe(write); }
    }
    private static void Observe(Task io) => _ = io.ContinueWith(t => _ = t.Exception,
        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
}
