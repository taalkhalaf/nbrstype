namespace NbrsType.BrowserIntegration;

/// <summary>Multi-message v2 endpoint. Only the authenticated pipe server instantiates it in production.</summary>
public sealed class BrowserSessionConnection
{
    private readonly Stream _input, _output;
    private readonly Func<BrowserTypingSession, CancellationToken, Task<bool>> _open;
    private readonly SemaphoreSlim _writer = new(1, 1);
    private readonly TimeSpan _idleTimeout, _ackTimeout;
    private BrowserTypingSession? _session;
    private long _lastMessage = Environment.TickCount64;
    private string[]? _capabilities;
    private CancellationToken _lifetime;
    private CancellationTokenSource? _connectionLifetime;

    public BrowserSessionConnection(Stream input, Stream output, Func<BrowserTypingSession, CancellationToken, Task<bool>> open,
        TimeSpan? idleTimeout = null, TimeSpan? ackTimeout = null)
    {
        _input = input; _output = output; _open = open;
        _idleTimeout = idleTimeout ?? TimeSpan.FromMilliseconds(SessionProtocol.IdleTimeoutMs);
        _ackTimeout = ackTimeout ?? TimeSpan.FromMilliseconds(SessionProtocol.AckTimeoutMs);
    }

    public async Task RunAsync(CancellationToken cancellation, byte[]? firstFrame = null)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        _connectionLifetime = lifetime;
        _lifetime = lifetime.Token;
        var watchdog = WatchAsync(lifetime);
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                var bytes = firstFrame ?? await BrowserProtocol.ReadFrameAsync(_input, lifetime.Token, SessionProtocol.MaxControlBytes);
                firstFrame = null;
                if (bytes is null) break;
                var message = SessionProtocol.Parse(bytes, true);
                Interlocked.Exchange(ref _lastMessage, Environment.TickCount64);
                if (!await HandleAsync(message, lifetime.Token)) break;
            }
        }
        catch (BrowserProtocolException error)
        {
            _session?.End(error.Code, false);
            try { await WriteAsync(new() { Type = "Error", Code = error.Code }, lifetime.Token); } catch (Exception e) when (e is IOException or OperationCanceledException) { }
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException) { }
        finally
        {
            _session?.End("ConnectionClosed", false);
            lifetime.Cancel();
            await watchdog;
        }
    }

    private async Task<bool> HandleAsync(SessionMessage message, CancellationToken token)
    {
        if (message.Type == "Ping") { await WriteAsync(new() { Type = "Pong", Id = message.Id }, token); return true; }
        if (message.Type == "Hello")
        {
            if (_capabilities is not null) { await ErrorAsync("AlreadyNegotiated", message.Id, token); return false; }
            var capabilities = SessionProtocol.Capabilities.Intersect(message.Capabilities!, StringComparer.Ordinal).ToArray();
            var code = !message.Versions!.Contains(2) ? "UnsupportedVersion" :
                !SessionProtocol.RequiredCapabilities.All(capabilities.Contains) ? "UnsupportedCapabilities" : "Negotiated";
            await WriteAsync(new() { Type = "HelloResult", Id = message.Id, Success = code == "Negotiated", Code = code,
                SelectedVersion = code == "Negotiated" ? 2 : 0, Capabilities = code == "Negotiated" ? capabilities : [] }, token);
            if (code != "Negotiated") return false;
            _capabilities = capabilities; return true;
        }
        if (_capabilities is null) { await ErrorAsync("HelloRequired", message.Id, token); return false; }
        if (message.Type == "OpenSession")
        {
            if (_session?.CheckValidity() == true)
            { await WriteAsync(new() { Type = "SessionResult", Id = message.Id, Success = false, Code = "Busy" }, token); return true; }
            var session = new BrowserTypingSession(_capabilities, WriteAsync, _ackTimeout, _idleTimeout);
            session.Ended += (ended, code, notify) =>
            {
                if (notify) _ = NotifyEndAsync(ended, code);
                else if (session.Ready && code is not ("Closed" or "NoEligibleTarget")) CancelConnection();
            };
            bool opened;
            try { opened = await _open(session, token); }
            catch (OperationCanceledException) { session.End("ConnectionClosed", false); throw; }
            catch { session.End("InternalError", false); throw new BrowserProtocolException("InternalError"); }
            if (opened && session.Active) _session = session;
            else session.End("NoEligibleTarget", false);
            await WriteAsync(new() { Type = "SessionResult", Id = message.Id, Success = opened && session.Active,
                Code = opened && session.Active ? "Opened" : "NoEligibleTarget", SessionId = opened && session.Active ? session.Id : null }, token);
            if (opened && session.Active) session.MarkReady();
            return true;
        }
        if (_session is null || message.SessionId != _session.Id || !_session.CheckValidity())
        { await ErrorAsync("InvalidSession", message.Id, token); return false; }
        switch (message.Type)
        {
            case "Heartbeat":
                if (!_session.Heartbeat()) { await ErrorAsync("InvalidSession", message.Id, token); return false; }
                await WriteAsync(new() { Type = "HeartbeatResult", Id = message.Id, SessionId = _session.Id, Success = true, Code = "Alive" }, token);
                return true;
            case "CloseSession":
                _session.End("Closed", false);
                await WriteAsync(new() { Type = "SessionClosed", Id = message.Id, SessionId = _session.Id, Success = true, Code = "Closed" }, token);
                return true;
            case "EditAck":
                var result = _session.Acknowledge(message);
                if (result != "Applied") await ErrorAsync(result, null, token);
                return result is "Applied" or "DuplicateSequence";
            default: throw new BrowserProtocolException("UnknownMessage");
        }
    }

    private Task ErrorAsync(string code, string? id, CancellationToken token) => WriteAsync(new() { Type = "Error", Id = id, Code = code }, token);
    private async Task NotifyEndAsync(BrowserTypingSession session, string code)
    {
        try { await WriteAsync(new() { Type = "SessionEnded", SessionId = session.Id, Code = code }, _lifetime); }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException) { }
        finally { CancelConnection(); }
    }
    private async Task WriteAsync(SessionMessage message, CancellationToken cancellation)
    {
        using var combined = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _lifetime);
        await _writer.WaitAsync(combined.Token);
        try
        {
            combined.Token.ThrowIfCancellationRequested();
            await BrowserProtocol.WriteFrameAsync(_output, SessionProtocol.Encode(message), combined.Token, SessionProtocol.MaxFrameBytes);
        }
        finally { _writer.Release(); }
    }
    private async Task WatchAsync(CancellationTokenSource lifetime)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            while (await timer.WaitForNextTickAsync(lifetime.Token))
            {
                if (_session is { Active: true } session && !session.CheckValidity()) { lifetime.Cancel(); return; }
                if (Environment.TickCount64 - Interlocked.Read(ref _lastMessage) >= _idleTimeout.TotalMilliseconds)
                { _session?.End("IdleTimeout"); lifetime.Cancel(); return; }
            }
        }
        catch (OperationCanceledException) { }
    }
    private void CancelConnection()
    {
        try { _connectionLifetime?.Cancel(); } catch (ObjectDisposedException) { }
    }
}
