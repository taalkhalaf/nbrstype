using NbrsType.BrowserIntegration;
using System.Threading;

namespace NbrsType.Services;

internal sealed class BrowserConnectionService(string directory,
    Func<BrowserRequest, BrowserPeer, CancellationToken, Task<BrowserReply>> open,
    Func<BrowserTypingSession, BrowserPeer, CancellationToken, Task<bool>>? openSession = null) : IDisposable
{
    private readonly System.Threading.SemaphoreSlim _configuration = new(1, 1);
    private System.Threading.CancellationTokenSource? _cancellation;
    private Task? _listener;
    private bool _disposed;
    internal bool Listening => _listener is { IsCompleted: false };

    internal async Task ConfigureAsync(bool enabled)
    {
        await _configuration.WaitAsync();
        try
        {
            if (!_disposed && enabled && Listening && NativeHostRegistration.Discover(directory).Count > 0) return;
            _cancellation?.Cancel();
            if (_listener is not null)
                try { await _listener; } catch (OperationCanceledException) { }
            _cancellation?.Dispose(); _cancellation = null; _listener = null;
            if (_disposed || !enabled || NativeHostRegistration.Discover(directory).Count == 0) return;
            _cancellation = new();
            _listener = BrowserPipe.ListenAsync(BrowserPeerIdentity.PipeName(directory),
                pipe => NativeHostRegistration.Discover(directory).Count == 0 ? null : BrowserPeerIdentity.AuthenticateClient(pipe, directory),
                open, _cancellation.Token, openSession);
        }
        finally { _configuration.Release(); }
    }

    public void Dispose()
    {
        _disposed = true;
        _cancellation?.Cancel();
        // Never block the WPF dispatcher while a cancelled request is leaving it.
    }
}
