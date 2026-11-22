namespace NbrsType.BrowserIntegration;

public sealed record BrowserEditResult(bool Success, string Code, bool OutcomeKnown);
public sealed record BrowserEdit(string Operation, string? Text = null)
{
    public override string ToString() => Operation; // no user text in diagnostics
}

public sealed class BrowserTypingSession
{
    private readonly object _gate = new();
    private readonly Func<SessionMessage, CancellationToken, Task> _send;
    private readonly HashSet<string> _capabilities;
    private readonly TimeSpan _ackTimeout, _idleTimeout;
    private readonly CancellationTokenSource _ended = new();
    private TaskCompletionSource<BrowserEditResult>? _pending;
    private long _issued, _acknowledged, _heartbeat = Environment.TickCount64;
    private bool _active = true, _ready;
    internal Func<bool> NativeTargetValid { get; set; } = () => true;
    public event Action<BrowserTypingSession, string, bool>? Ended;
    public string Id { get; } = Guid.NewGuid().ToString("D");
    public bool Active { get { lock (_gate) return _active; } }
    public bool Ready { get { lock (_gate) return _ready; } }
    public void MarkReady() { lock (_gate) if (_active) _ready = true; }

    public BrowserTypingSession(IEnumerable<string> capabilities, Func<SessionMessage, CancellationToken, Task> send,
        TimeSpan? ackTimeout = null, TimeSpan? idleTimeout = null)
    {
        _capabilities = new(capabilities, StringComparer.Ordinal); _send = send;
        _ackTimeout = ackTimeout ?? TimeSpan.FromMilliseconds(SessionProtocol.AckTimeoutMs);
        _idleTimeout = idleTimeout ?? TimeSpan.FromMilliseconds(SessionProtocol.IdleTimeoutMs);
    }

    public bool CheckValidity()
    {
        if (!Active) return false;
        bool native;
        try { native = NativeTargetValid(); } catch { native = false; }
        if (!native) End("NativeTargetChanged");
        else if (Environment.TickCount64 - Interlocked.Read(ref _heartbeat) >= _idleTimeout.TotalMilliseconds) End("IdleTimeout");
        return Active;
    }

    public bool Heartbeat()
    {
        if (!CheckValidity()) return false;
        Interlocked.Exchange(ref _heartbeat, Environment.TickCount64);
        return true;
    }

    public async Task<BrowserEditResult> SendAsync(BrowserEdit edit)
    {
        if (!CheckValidity()) return new(false, "SessionEnded", true);
        var capability = edit.Operation switch { "InsertText" => "insert-text", "Backspace" => "backspace", "Enter" => "line-break", _ => "" };
        if (!_capabilities.Contains(capability) || (edit.Operation != "InsertText" && edit.Text is not null))
            return new(false, "UnsupportedOperation", true);
        if (edit.Operation == "InsertText")
            try { SessionProtocol.ValidateText(edit.Text); } catch (BrowserProtocolException error) { return new(false, error.Code, true); }
        TaskCompletionSource<BrowserEditResult> pending;
        SessionMessage message;
        lock (_gate)
        {
            if (!_active) return new(false, "SessionEnded", true);
            if (!_ready) return new(false, "Busy", true);
            if (_pending is not null) return new(false, "Busy", true);
            if (_issued == SessionProtocol.MaxSequence) return new(false, "SequenceExhausted", true);
            message = new() { Type = "Edit", SessionId = Id, Sequence = _issued + 1, Operation = edit.Operation, Text = edit.Text };
            // Verify the serialized size before any byte is sent. Never split/retry a snippet.
            try { SessionProtocol.Encode(message); }
            catch (BrowserProtocolException error) { return new(false, error.Code, true); }
            _issued++;
            pending = _pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_ended.Token);
            timeout.CancelAfter(_ackTimeout);
            if (!CheckValidity()) return await pending.Task;
            await _send(message, timeout.Token);
            return await pending.Task.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (_ended.IsCancellationRequested) return await pending.Task;
            End("AckTimeout"); return new(false, "AckTimeout", false);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        { End("ConnectionClosed", false); return new(false, "ConnectionClosed", false); }
    }

    public string Acknowledge(SessionMessage message)
    {
        if (message.SessionId != Id || !CheckValidity()) return "InvalidSession";
        TaskCompletionSource<BrowserEditResult>? pending;
        lock (_gate)
        {
            if (message.Sequence <= _acknowledged) return "DuplicateSequence";
            if (_pending is null || message.Sequence != _issued) return "InvalidSequence";
            pending = _pending; _pending = null; _acknowledged = _issued;
        }
        if (!CheckValidity()) pending.TrySetResult(new(false, "SessionEnded", false));
        else if (message.Success == true) pending.TrySetResult(new(true, "Applied", true));
        else
        {
            pending.TrySetResult(new(false, message.Code!, true));
            End(message.Code!);
        }
        return "Applied";
    }

    public void End(string code, bool notify = true)
    {
        TaskCompletionSource<BrowserEditResult>? pending;
        lock (_gate)
        {
            if (!_active) return;
            _active = false; pending = _pending; _pending = null; notify &= _ready && pending is null;
        }
        pending?.TrySetResult(new(false, code, false)); // unknown result is never retried or sent to Windows
        _ended.Cancel();
        Ended?.Invoke(this, code, notify);
    }
}

public readonly record struct BrowserInputRoute(bool BrowserOwned, BrowserTypingSession? Session)
{
    public Task<BrowserEditResult> SendAsync(BrowserEdit edit) => Session is null
        ? Task.FromResult(new BrowserEditResult(false, "SessionEnded", true)) : Session.SendAsync(edit);
}

/// <summary>One destination per panel. Ending a browser session keeps a safety latch until an explicit normal open.</summary>
public sealed class BrowserSessionHub
{
    private readonly object _gate = new();
    private BrowserTypingSession? _session;
    private bool _browserOwned;
    public bool BlocksNativeInput { get { lock (_gate) return _browserOwned; } }
    public bool TryActivate(BrowserTypingSession session, Func<bool> nativeTargetValid)
    {
        lock (_gate)
        {
            if (_session is { Active: true }) return false;
            session.NativeTargetValid = nativeTargetValid;
            if (!session.CheckValidity()) return false;
            _browserOwned = true; _session = session;
            session.Ended += (ended, _, _) => { lock (_gate) if (ReferenceEquals(_session, ended)) _session = null; };
            return true;
        }
    }
    public BrowserInputRoute CaptureRoute()
    {
        BrowserTypingSession? session;
        bool owned;
        lock (_gate) { session = _session; owned = _browserOwned; }
        return new(owned, session?.CheckValidity() == true ? session : null);
    }
    public void UseWindowsExplicitly()
    {
        BrowserTypingSession? previous;
        lock (_gate) { previous = _session; _session = null; _browserOwned = false; }
        previous?.End("UserSelectedWindows");
    }
    public void ValidateTarget() => CaptureRoute();
}
