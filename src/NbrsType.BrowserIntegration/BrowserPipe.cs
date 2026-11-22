using System.IO.Pipes;
using System.Security.Principal;

namespace NbrsType.BrowserIntegration;

public static class BrowserPipe
{
    public static async Task ListenAsync(string name, Func<NamedPipeServerStream, BrowserPeer?> authenticate,
        Func<BrowserRequest, BrowserPeer, CancellationToken, Task<BrowserReply>> open, CancellationToken cancellation,
        Func<BrowserTypingSession, BrowserPeer, CancellationToken, Task<bool>>? openSession = null)
    {
        while (!cancellation.IsCancellationRequested)
        {
            using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 4096, 4096);
            try
            {
                await pipe.WaitForConnectionAsync(cancellation);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                deadline.CancelAfter(TimeSpan.FromSeconds(3));
                var peer = authenticate(pipe);
                if (peer is null)
                    await BrowserProtocol.WriteFrameAsync(pipe, BrowserProtocol.Encode(BrowserReply.Fail("Unauthorized")), deadline.Token);
                else
                {
                    var first = await BrowserProtocol.ReadFrameAsync(pipe, deadline.Token);
                    if (first is null) continue;
                    if (SessionProtocol.IsV1(first))
                    {
                        var parsed = BrowserProtocol.Parse(first);
                        var reply = parsed.Error ?? await open(parsed.Request!, peer, deadline.Token);
                        await BrowserProtocol.WriteFrameAsync(pipe, BrowserProtocol.Encode(reply), deadline.Token);
                    }
                    else if (openSession is null)
                        await BrowserProtocol.WriteFrameAsync(pipe, SessionProtocol.Encode(new() { Type = "Error", Code = "UnsupportedVersion" }), deadline.Token);
                    else
                    {
                        deadline.CancelAfter(Timeout.InfiniteTimeSpan);
                        await new BrowserSessionConnection(pipe, pipe, (session, token) => openSession(session, peer, token)).RunAsync(cancellation, first);
                    }
                }
            }
            catch (BrowserProtocolException error)
            {
                try { await BrowserProtocol.WriteFrameAsync(pipe, BrowserProtocol.Encode(BrowserReply.Fail(error.Code)), cancellation); }
                catch (Exception e) when (e is IOException or OperationCanceledException) { }
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            { /* A broken/idle client never terminates the app or replays a request. */ }
        }
    }

    public static async Task<BrowserReply> SendAsync(string name, BrowserRequest request,
        Func<NamedPipeClientStream, bool> authenticate, CancellationToken cancellation)
    {
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(deadline.Token);
            if (!authenticate(pipe)) return BrowserReply.Fail("Unauthorized", request.Id);
            await BrowserProtocol.WriteFrameAsync(pipe, BrowserProtocol.Encode(request), deadline.Token);
            var response = await BrowserProtocol.ReadFrameAsync(pipe, deadline.Token);
            if (response is null) return BrowserReply.Fail("ConnectionClosed", request.Id);
            BrowserReply reply;
            try { reply = BrowserProtocol.ParseReply(response); }
            catch (BrowserProtocolException) { return BrowserReply.Fail("InvalidResponse", request.Id); }
            if (reply.Id != request.Id && reply.Code != "Unauthorized")
                return BrowserReply.Fail("InvalidResponse", request.Id);
            return reply;
        }
        catch (OperationCanceledException) { return BrowserReply.Fail("ApplicationUnavailable", request.Id); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { return BrowserReply.Fail("ConnectionClosed", request.Id); }
    }
}
