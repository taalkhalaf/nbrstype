using NbrsType.BrowserIntegration;

// Binary streams only: stdout contains exactly one native-messaging frame, never console logs.
try
{
    var directory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
    var grants = NativeHostRegistration.Discover(directory);
    var failure = grants.Count == 0 ? "NotConfigured" :
        !NativeHostRegistration.AuthorizeLaunch(grants, args) || BrowserPeerIdentity.FindBrowserAncestor(Environment.ProcessId) is null
            ? "Unauthorized" : null;
    using var input = Console.OpenStandardInput();
    using var output = Console.OpenStandardOutput();
    if (failure is not null)
    {
        await BrowserProtocol.WriteFrameAsync(output, BrowserProtocol.Encode(BrowserReply.Fail(failure)));
        return 2;
    }
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    await BrowserProtocol.ServeOnceAsync(input, output, (request, token) =>
        BrowserPipe.SendAsync(BrowserPeerIdentity.PipeName(directory), request,
            pipe => BrowserPeerIdentity.AuthenticateServer(pipe, directory), token), deadline.Token);
    return 0;
}
catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException or System.Security.SecurityException)
{ return 1; } // Browser disconnected: no UI, replay or user-data logging.
