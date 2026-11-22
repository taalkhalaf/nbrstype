using NbrsType.BrowserIntegration;

// Binary frames only. A connectNative port carries a validated, full-duplex v2 conversation.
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
    await NativeSessionRelay.RunAsync(input, output, BrowserPeerIdentity.PipeName(directory),
        pipe => BrowserPeerIdentity.AuthenticateServer(pipe, directory));
    return 0;
}
catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException or ObjectDisposedException or System.Security.SecurityException)
{ return 1; } // Browser disconnected: no UI, replay or user-data logging.
