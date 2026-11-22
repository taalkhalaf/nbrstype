using System.IO.Pipes;
using System.Security.Principal;

namespace NbrsType.BrowserIntegration;

public static class BrowserPipe
{
    public static async Task ListenAsync(string name, Func<NamedPipeServerStream, BrowserPeer?> authenticate,
        Func<BrowserRequest, BrowserPeer, CancellationToken, Task<BrowserReply>> open, CancellationToken cancellation)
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
                    await BrowserProtocol.ServeOnceAsync(pipe, pipe, (request, token) => open(request, peer, token), deadline.Token);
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
            var reply = System.Text.Json.JsonSerializer.Deserialize<BrowserReply>(response,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (reply is null || reply.Version != 1 || (reply.Id != request.Id && reply.Code != "Unauthorized"))
                return BrowserReply.Fail("InvalidResponse", request.Id);
            return reply;
        }
        catch (OperationCanceledException) { return BrowserReply.Fail("ApplicationUnavailable", request.Id); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { return BrowserReply.Fail("ConnectionClosed", request.Id); }
    }
}
