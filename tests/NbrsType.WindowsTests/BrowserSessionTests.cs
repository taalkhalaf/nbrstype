using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using NbrsType.BrowserIntegration;
using NbrsType.Core;
using NbrsType.Interop;
using NbrsType.Services;
using NbrsType.ViewModels;
using NbrsType.Views;
using Application = System.Windows.Application;

internal static class BrowserSessionTests
{
    private static void Check(bool value, string label) { if (!value) throw new Exception(label); }
    private static void Pass(string label) => Console.WriteLine("PASS " + label);
    private static SessionMessage Control(string type, string? session = null) => new() { Type = type, Id = Guid.NewGuid().ToString(), SessionId = session };
    private static SessionMessage Hello(int[]? versions = null, string[]? capabilities = null) => new()
    { Type = "Hello", Id = Guid.NewGuid().ToString(), Versions = versions ?? [2, 1], Capabilities = capabilities ?? SessionProtocol.Capabilities };
    private static SessionMessage Ack(SessionMessage edit, bool success = true, string? code = null) => new()
    { Type = "EditAck", SessionId = edit.SessionId, Sequence = edit.Sequence, Success = success, Code = code ?? (success ? "Applied" : "FieldInvalid") };

    internal static int Run()
    {
        try { TransportTests().GetAwaiter().GetResult(); WindowTests(); return 0; }
        catch (Exception error) { Console.WriteLine(error); return 1; }
    }
    internal static int RunWindows()
    {
        try { WindowTests(); return 0; } catch (Exception error) { Console.WriteLine(error); return 1; }
    }
    internal static int RelayFixture(string name)
    {
        // Test executable only. Production host has no authentication bypass and no fixture option.
        try
        {
            using var input = Console.OpenStandardInput(); using var output = Console.OpenStandardOutput();
            NativeSessionRelay.RunAsync(input, output, name, _ => true).GetAwaiter().GetResult(); return 0;
        }
        catch { return 1; }
    }
    internal static int RunRelay()
    {
        try { RelayTests().GetAwaiter().GetResult(); return 0; } catch (Exception error) { Console.WriteLine(error); return 1; }
    }

    private sealed class Peer : IAsyncDisposable
    {
        public readonly string Name = "nbrstype.session.qa." + Guid.NewGuid().ToString("N");
        public readonly BrowserSessionHub Hub = new();
        public readonly CancellationTokenSource Stop = new();
        public BrowserTypingSession? Session;
        public bool Valid = true;
        public int Opens;
        public NamedPipeClientStream Client = null!;
        public Task Server = null!;
        public static async Task<Peer> Create(bool permitted = true, bool connect = true)
        {
            var peer = new Peer();
            peer.Server = BrowserPipe.ListenAsync(peer.Name, _ => permitted ? new(Environment.ProcessId, Environment.ProcessId) : null,
                (_, _, _) => throw new Exception("v2 request reached legacy open"), peer.Stop.Token,
                (session, _, _) =>
                {
                    peer.Opens++; peer.Session = session;
                    return Task.FromResult(peer.Hub.TryActivate(session, () => peer.Valid));
                });
            if (connect)
            {
                peer.Client = new(".", peer.Name, PipeDirection.InOut, PipeOptions.Asynchronous);
                await peer.Client.ConnectAsync(2000);
            }
            return peer;
        }
        public Task Send(SessionMessage message) => BrowserProtocol.WriteFrameAsync(Client, SessionProtocol.Encode(message));
        public async Task<SessionMessage> Read()
        {
            using var wait = new CancellationTokenSource(5000);
            var bytes = await BrowserProtocol.ReadFrameAsync(Client, wait.Token, SessionProtocol.MaxFrameBytes);
            Check(bytes is not null, "Unexpected protocol EOF");
            return SessionProtocol.Parse(bytes!, false);
        }
        public async Task<string> Open()
        {
            await Send(Hello());
            Check((await Read()).Type == "HelloResult", "No negotiation response");
            var request = Control("OpenSession"); await Send(request);
            var result = await Read();
            Check(result.Success == true && result.SessionId != request.Id && Guid.TryParse(result.SessionId, out _), "Invalid session identity");
            await Until(() => Session?.Ready == true);
            return result.SessionId!;
        }
        public async ValueTask DisposeAsync()
        {
            Client?.Dispose(); Stop.Cancel(); await Server.WaitAsync(TimeSpan.FromSeconds(3)); Stop.Dispose();
        }
    }
    private static async Task Until(Func<bool> predicate)
    {
        var timer = Stopwatch.StartNew();
        while (!predicate()) { if (timer.Elapsed > TimeSpan.FromSeconds(3)) throw new Exception("Test condition timed out"); await Task.Delay(5); }
    }

    private static async Task TransportTests()
    {
        var workspace = new DirectoryInfo(AppContext.BaseDirectory);
        while (workspace is not null && !File.Exists(Path.Combine(workspace.FullName, "BROWSER_INTEGRATION.md"))) workspace = workspace.Parent;
        Check(workspace is not null, "Protocol contract document missing");
        var examples = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(workspace!.FullName, "BROWSER_INTEGRATION.md")),
            @"~~~json\r?\n(.*?)\r?\n~~~", System.Text.RegularExpressions.RegexOptions.Singleline);
        var types = new HashSet<string>();
        foreach (System.Text.RegularExpressions.Match example in examples)
        {
            var bytes = Encoding.UTF8.GetBytes(example.Groups[1].Value);
            using var json = System.Text.Json.JsonDocument.Parse(bytes);
            var type = json.RootElement.GetProperty("type").GetString()!; types.Add(type);
            SessionProtocol.Parse(bytes, type is "Hello" or "Ping" or "OpenSession" or "CloseSession" or "Heartbeat" or "EditAck");
        }
        Check(types.Count == 14, "Missing JSON example for a v2 message type");
        Pass("all 14 message types in the handoff contract have parser-validated JSON examples");
        foreach (var fromExtension in new[] { true, false })
        {
            var good = SessionProtocol.Encode(fromExtension ? Hello() : new SessionMessage { Type = "Pong", Id = Guid.NewGuid().ToString() });
            SessionProtocol.Parse(good, fromExtension);
            var extra = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(good)[..^1] + ",\"url\":\"private\"}");
            Reject(extra, fromExtension);
            Reject(Encoding.UTF8.GetBytes("{\"version\":2,\"version\":2,\"type\":\"Ping\",\"id\":\"" + Guid.NewGuid() + "\"}"), fromExtension);
            Reject([0xff], fromExtension);
        }
        Reject(new byte[4097], true);
        Reject(new byte[SessionProtocol.MaxFrameBytes + 1], false);
        Reject(SessionProtocol.Encode(new() { Type = "EditAck", SessionId = Guid.NewGuid().ToString(), Sequence = 1, Success = false, Code = "Applied" }), true);
        Reject(SessionProtocol.Encode(new() { Type = "SessionResult", Id = Guid.NewGuid().ToString(), Success = true, Code = "NoEligibleTarget", SessionId = Guid.NewGuid().ToString() }), false);
        Reject(SessionProtocol.Encode(new() { Type = "HelloResult", Id = Guid.NewGuid().ToString(), Success = true, Code = "Negotiated", SelectedVersion = 2, Capabilities = [] }), false);
        var legacy = BrowserProtocol.Encode(BrowserReply.Opened(Guid.NewGuid().ToString(), false));
        Check(BrowserProtocol.ParseReply(legacy).Success, "Valid v1 reply rejected");
        try { BrowserProtocol.ParseReply(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(legacy)[..^1] + ",\"text\":\"forbidden\"}")); throw new Exception("Legacy extra response field accepted"); }
        catch (BrowserProtocolException) { }
        Pass("v2 strict requests AND responses: schema, duplicates, unexpected fields, UTF8, sizes and inconsistent acknowledgments");

        await using (var peer = await Peer.Create())
        {
            await peer.Send(Control("Ping")); Check((await peer.Read()).Type == "Pong" && peer.Opens == 0 && !peer.Hub.BlocksNativeInput, "Ping opened a keyboard");
            await peer.Send(Hello(capabilities: [..SessionProtocol.Capabilities, "future-capability"]));
            var hello = await peer.Read();
            Check(hello.Success == true && hello.SelectedVersion == 2 && hello.Capabilities!.SequenceEqual(SessionProtocol.Capabilities), "Capability intersection failed");
            Check(peer.Opens == 0, "Negotiation opened keyboard");
        }
        foreach (var hello in new[] { Hello([1]), Hello(capabilities: ["insert-text"]) })
        {
            await using var peer = await Peer.Create(); await peer.Send(hello);
            var failure = await peer.Read(); Check(failure.Success == false && peer.Opens == 0, "Unsupported negotiation accepted");
        }
        Pass("independent Ping without open; version/capability negotiation and incompatible peer rejection");
        await using (var peer = await Peer.Create())
        {
            await peer.Send(Control("OpenSession")); Check((await peer.Read()).Code == "HelloRequired" && peer.Opens == 0, "Session opened before Hello");
        }
        await using (var peer = await Peer.Create())
        {
            peer.Valid = false; await peer.Send(Hello()); await peer.Read(); await peer.Send(Control("OpenSession"));
            Check((await peer.Read()).Code == "NoEligibleTarget" && !peer.Hub.BlocksNativeInput, "Invalid field session activated");
        }
        await using (var peer = await Peer.Create(permitted: false))
        {
            var bytes = await BrowserProtocol.ReadFrameAsync(peer.Client);
            Check(Encoding.UTF8.GetString(bytes!).Contains("Unauthorized", StringComparison.Ordinal) && peer.Opens == 0, "Unauthorized peer opened session");
        }
        Pass("unnegotiated / invalid-target / unauthorized sessions rejected; authentication fixture uses isolated pipes");

        await using (var peer = await Peer.Create())
        {
            var id = await peer.Open();
            var operationList = new[] { new BrowserEdit("InsertText", "اA123?!😀"), new("Backspace"), new("Enter"), new("InsertText", " "),
                new("InsertText", string.Concat(Enumerable.Repeat("first\nثان 😀 ", 1000))) };
            var sequence = 0;
            SessionMessage? previous = null;
            foreach (var operation in operationList)
            {
                var result = peer.Hub.CaptureRoute().SendAsync(operation);
                var message = await peer.Read();
                Check(message.Type == "Edit" && message.SessionId == id && message.Sequence == ++sequence && message.Operation == operation.Operation && message.Text == operation.Text,
                    "Edit changed selection operation / payload / sequence");
                await peer.Send(Ack(message)); Check((await result).Success, "Edit not acknowledged"); previous = message;
            }
            await peer.Send(Ack(previous!)); Check((await peer.Read()).Code == "DuplicateSequence", "Duplicate acknowledgment accepted as a new edit");
            var next = peer.Hub.CaptureRoute().SendAsync(new("InsertText", "next")); var nextEdit = await peer.Read();
            Check(nextEdit.Sequence == 6, "Duplicate caused repeat/gap"); await peer.Send(Ack(nextEdit)); Check((await next).Success, "Next edit failed");
            await peer.Send(Control("Heartbeat", id)); Check((await peer.Read()).Code == "Alive", "Valid heartbeat failed");
            await peer.Send(Control("OpenSession")); Check((await peer.Read()).Code == "Busy", "Second insertion destination accepted");
            await peer.Send(Control("CloseSession", id)); Check((await peer.Read()).Type == "SessionClosed", "Close failed");
            Check(!(await peer.Hub.CaptureRoute().SendAsync(new("InsertText", "blocked"))).Success && peer.Hub.BlocksNativeInput, "Closed session fell back");
            await peer.Send(Control("OpenSession")); var reopened = await peer.Read();
            Check(reopened.Success == true && reopened.SessionId != id, "Session ID reused");
        }
        Pass("real persistent IPC: text/Backspace/Enter/space/one multiline snippet, acks, duplicate sequence, heartbeat, one destination and explicit reopen");

        await using (var peer = await Peer.Create())
        {
            await peer.Open(); var captured = peer.Hub.CaptureRoute();
            var pending = captured.SendAsync(new("InsertText", "unknown")); await peer.Read();
            peer.Client.Dispose();
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(3));
            Check(!result.Success && !result.OutcomeKnown && peer.Hub.BlocksNativeInput, "Disconnect lost uncertainty guard");
            peer.Hub.UseWindowsExplicitly();
            Check(!peer.Hub.CaptureRoute().BrowserOwned && !(await captured.SendAsync(new("InsertText", "old route"))).Success, "Pending route retargeted Windows");
        }
        Pass("EOF ends session; pending outcome unknown, no automatic retry, and captured route cannot change to Windows");
        await using (var peer = await Peer.Create())
        {
            await peer.Open(); var pending = peer.Hub.CaptureRoute().SendAsync(new("InsertText", "reject")); var edit = await peer.Read();
            await peer.Send(Ack(edit, false)); var result = await pending;
            Check(!result.Success && result.OutcomeKnown, "Negative ack became unknown/success");
            await Until(() => !peer.Session!.Active);
            Check(peer.Hub.BlocksNativeInput, "Negative ack enabled native fallback");
        }
        Pass("negative field-validity acknowledgment revokes the session, never falls back");
        await using (var peer = await Peer.Create())
        {
            await peer.Open(); var pending = peer.Hub.CaptureRoute().SendAsync(new("InsertText", "one")); var edit = await peer.Read();
            await peer.Send(Ack(edit) with { Sequence = 2 }); Check((await peer.Read()).Code == "InvalidSequence", "Out-of-order ack accepted");
            Check(!(await pending).Success, "Invalid ack completed insertion");
        }
        Pass("wrong sequence / in-flight failure revokes without replay");
        await using (var peer = await Peer.Create())
        {
            await peer.Open(); peer.Valid = false;
            var result = await peer.Hub.CaptureRoute().SendAsync(new("InsertText", "never"));
            Check(!result.Success && !peer.Session!.Active && peer.Hub.BlocksNativeInput, "Changed native target retained session");
            Check((await peer.Read()).Type == "SessionEnded", "Missing native target invalidation event");
        }
        await using (var peer = await Peer.Create())
        {
            await peer.Open(); var pending = peer.Session!.SendAsync(new("InsertText", "unknown")); var edit = await peer.Read();
            var malformed = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(SessionProtocol.Encode(Ack(edit)))[..^1] + ",\"text\":\"must not be accepted\"}");
            await BrowserProtocol.WriteFrameAsync(peer.Client, malformed);
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(3));
            Check(!result.Success && !result.OutcomeKnown && !peer.Session.Active && peer.Hub.BlocksNativeInput, "Malformed in-session reply did not revoke ownership");
        }
        Pass("native target change and malformed in-session acknowledgment terminate safely without edit/fallback");
        var hub = new BrowserSessionHub();
        var count = 0;
        var timed = new BrowserTypingSession(SessionProtocol.Capabilities, (_, _) => { count++; return Task.CompletedTask; }, TimeSpan.FromMilliseconds(80));
        Check(hub.TryActivate(timed, () => true), "Session activation failed"); timed.MarkReady();
        var timedResult = await timed.SendAsync(new("InsertText", "timeout"));
        Check(timedResult.Code == "AckTimeout" && !timedResult.OutcomeKnown && count == 1 && hub.BlocksNativeInput, "Timeout retried or fell back");
        Check(!(await timed.SendAsync(new("Backspace"))).Success && count == 1, "Expired session wrote again");
        var idle = new BrowserTypingSession(SessionProtocol.Capabilities, (_, _) => Task.CompletedTask, idleTimeout: TimeSpan.FromMilliseconds(120)); idle.MarkReady();
        await Task.Delay(70); Check(idle.Heartbeat(), "Heartbeat did not renew valid lease"); await Task.Delay(70); Check(idle.Active && idle.CheckValidity(), "Lease not renewed");
        await Task.Delay(140); Check(!idle.CheckValidity(), "Stale field lease survived");
        Pass("bounded ack timeout and field heartbeat lease; no post-expiry operations");
        var writeCount = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelledWrite = new BrowserTypingSession(SessionProtocol.Capabilities, async (_, token) =>
        { started.SetResult(); await Task.Delay(Timeout.Infinite, token); Interlocked.Increment(ref writeCount); });
        cancelledWrite.MarkReady(); var queued = cancelledWrite.SendAsync(new("InsertText", "queued"));
        await started.Task; cancelledWrite.End("ConnectionClosed", false);
        Check(!(await queued).Success && writeCount == 0, "Ended session wrote a queued operation");
        Pass("ending a session cancels a queued outbound write before delivery");
        await RelayTests();
    }

    private static void Reject(byte[] bytes, bool fromExtension)
    {
        try { SessionProtocol.Parse(bytes, fromExtension); throw new Exception("Invalid message accepted"); }
        catch (BrowserProtocolException) { }
    }

    private static async Task RelayTests()
    {
        var legacyName = "nbrstype.session.legacy.qa." + Guid.NewGuid().ToString("N");
        using var legacyStop = new CancellationTokenSource();
        var legacyCalls = 0;
        var legacyServer = BrowserPipe.ListenAsync(legacyName, _ => new(Environment.ProcessId, Environment.ProcessId),
            (request, _, _) => { legacyCalls++; return Task.FromResult(BrowserReply.Opened(request.Id, false)); }, legacyStop.Token);
        using (var legacyProcess = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--relay-fixture " + legacyName)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!)
        {
            var request = new BrowserRequest(1, Guid.NewGuid().ToString(), BrowserProtocol.OpenCommand);
            await BrowserProtocol.WriteFrameAsync(legacyProcess.StandardInput.BaseStream, BrowserProtocol.Encode(request));
            var bytes = await BrowserProtocol.ReadFrameAsync(legacyProcess.StandardOutput.BaseStream);
            var reply = BrowserProtocol.ParseReply(bytes!);
            await legacyProcess.WaitForExitAsync(new CancellationTokenSource(5000).Token);
            Check(reply.Success && reply.Id == request.Id && legacyProcess.ExitCode == 0 && legacyCalls == 1, "Legacy stdio compatibility failed");
        }
        legacyStop.Cancel(); await legacyServer;
        Pass("real legacy v1 stdio stays one-shot with strict response validation");
        await using var peer = await Peer.Create(connect: false);
        using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--relay-fixture " + peer.Name)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var input = process.StandardInput.BaseStream; var output = process.StandardOutput.BaseStream;
        async Task<SessionMessage> Read()
        {
            using var wait = new CancellationTokenSource(5000);
            var bytes = await BrowserProtocol.ReadFrameAsync(output, wait.Token, SessionProtocol.MaxFrameBytes);
            return SessionProtocol.Parse(bytes!, false);
        }
        await BrowserProtocol.WriteFrameAsync(input, SessionProtocol.Encode(Hello())); Check((await Read()).Type == "HelloResult", "Relay negotiation failed");
        await BrowserProtocol.WriteFrameAsync(input, SessionProtocol.Encode(Control("Ping"))); Check((await Read()).Type == "Pong", "Relay not persistent");
        await BrowserProtocol.WriteFrameAsync(input, SessionProtocol.Encode(Control("OpenSession"))); Check((await Read()).Success == true, "Relay session failed");
        await Until(() => peer.Session?.Ready == true);
        for (var i = 0; i < 2; i++)
        {
            var result = peer.Session!.SendAsync(new("InsertText", "ا😀\nQA")); var edit = await Read();
            Check(edit.Type == "Edit" && edit.Sequence == i + 1, "Relay corrupted operation");
            await BrowserProtocol.WriteFrameAsync(input, SessionProtocol.Encode(Ack(edit))); Check((await result).Success, "Relay ack failed");
        }
        peer.Stop.Cancel(); // app disconnect while stdin is still open: native-host fixture must exit promptly
        await process.WaitForExitAsync(new CancellationTokenSource(5000).Token);
        Check(process.ExitCode == 0 && string.IsNullOrEmpty(await process.StandardError.ReadToEndAsync()), "Relay failed to exit on app EOF");
        Check(!peer.Session!.Active && peer.Hub.BlocksNativeInput, "Relay retained an active field");
        Pass("real process stdin/stdout bridge: multiple duplex frames and prompt app-disconnect exit; no browser/registered identity claimed");
        using var idle = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--relay-fixture nbrstype.qa.unused." + Guid.NewGuid().ToString("N"))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        try
        {
            await idle.WaitForExitAsync(new CancellationTokenSource(7000).Token);
            Check(idle.ExitCode == 1, "Initial stdio timeout did not fail closed");
        }
        finally { if (!idle.HasExited) { idle.Kill(); await idle.WaitForExitAsync(); } } // only this isolated test process
        Pass("real stdio initial-frame timeout exits while parent stdin remains open");
        await using var blockedPeer = await Peer.Create(connect: false);
        using var blocked = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--relay-fixture " + blockedPeer.Name)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        try
        {
            await BrowserProtocol.WriteFrameAsync(blocked.StandardInput.BaseStream, SessionProtocol.Encode(Hello()));
            await BrowserProtocol.ReadFrameAsync(blocked.StandardOutput.BaseStream);
            await BrowserProtocol.WriteFrameAsync(blocked.StandardInput.BaseStream, SessionProtocol.Encode(Control("OpenSession")));
            await BrowserProtocol.ReadFrameAsync(blocked.StandardOutput.BaseStream);
            await Until(() => blockedPeer.Session?.Ready == true);
            // Fill stdout without reading it. This is test data, never logged or sent to a browser.
            var pending = blockedPeer.Session!.SendAsync(new("InsertText", new string((char)1, 40000)));
            await blocked.WaitForExitAsync(new CancellationTokenSource(7000).Token);
            Check(blocked.ExitCode == 1 && !(await pending).Success && blockedPeer.Hub.BlocksNativeInput, "Blocked stdout outlived its deadline/session");
        }
        finally { if (!blocked.HasExited) { blocked.Kill(); await blocked.WaitForExitAsync(); } }
        Pass("real blocked stdout exits within write deadline; unacknowledged operation is never retried");
    }

    private static void WindowTests()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/nbrs.Type;component/Views/Theme.xaml") });
        var input = new InputLanguageService();
        var hub = new BrowserSessionHub();
        var keys = new TextInputService(input) { NativeInputBlocked = () => hub.BlocksNativeInput };
        var settings = new AppSettings();
        var store = new JsonStore(Path.Combine(Path.GetTempPath(), "nbrstype-v051-" + Guid.NewGuid().ToString("N")));
        var vm = new SettingsViewModel(settings, store, new StartupService(), input, "QA");
        var panelVm = new PanelViewModel(input, keys, vm, [], hub);
        var own = new Window { Width = 300, Height = 200, ShowActivated = false }; own.Show();
        var handle = new WindowInteropHelper(own).Handle;
        var thread = NativeMethods.GetWindowThreadProcessId(handle, out var pid);
        InputTarget? target = new(handle, thread, pid, handle, thread);
        keys.BindBrowserTarget(target); // even a regression in routing must never type into a user's foreground field
        PanelWindow? panel = null; var created = 0;
        var service = new BrowserKeyboardService(input, keys, () => panel ??= Create(), () => target, hub);
        PanelWindow Create() { created++; return new(settings, vm, panelVm, input); }
        var outgoing = Channel.CreateUnbounded<SessionMessage>();
        var session = new BrowserTypingSession(SessionProtocol.Capabilities, (message, _) => { outgoing.Writer.TryWrite(message); return Task.CompletedTask; });
        var foreground = NativeMethods.GetForegroundWindow(); var layout = input.CurrentLayout;
        Check(service.OpenSession(session, new(Environment.ProcessId, Environment.ProcessId)), "WPF session rejected simulated target"); session.MarkReady();
        Check(panel!.IsVisible && created == 1 && input.CurrentLayout == layout && NativeMethods.GetForegroundWindow() == foreground, "Session opened/activated another keyboard or changed language");
        Check(!service.OpenSession(new(SessionProtocol.Capabilities, (_, _) => Task.CompletedTask), new(Environment.ProcessId, Environment.ProcessId)), "Second active WPF destination");
        Check(service.Open(new(1, Guid.NewGuid().ToString(), BrowserProtocol.OpenCommand), new(Environment.ProcessId, Environment.ProcessId)).Code == "Busy",
            "Legacy open bypassed browser ownership");
        Pass("WPF: one existing panel, no automatic activation/language; native field identity is explicitly SIMULATED");
        var foregroundAfterOpen = NativeMethods.GetForegroundWindow(); // no clipboard contents read in these tests
        var sequence = 0;
        void Complete(Task task, string operation, string? text = null)
        {
            var edit = outgoing.Reader.ReadAsync().AsTask().GetAwaiter().GetResult();
            Check(edit.Sequence == ++sequence && edit.Operation == operation && edit.Text == text, "Panel changed edit operation");
            Check(session.Acknowledge(SessionProtocol.Parse(SessionProtocol.Encode(Ack(edit)), true)) == "Applied", "Ack rejected");
            Pump(task);
        }
        Complete(panelVm.PressAsync(new("qa", "QA", "اA123?!😀")), "InsertText", "اA123?!😀");
        Complete(panelVm.PressAsync(new("delete", "Delete", "", KeyAction.Backspace)), "Backspace");
        Complete(panelVm.PressAsync(new("enter", "Enter", "", KeyAction.Enter)), "Enter");
        Complete(panelVm.PressAsync(new("space", "Space", " ")), "InsertText", " ");
        Complete(panelVm.InsertSnippetAsync(new(Guid.NewGuid(), "QA", "first\nثان 😀", DateTimeOffset.UtcNow)), "InsertText", "first\nثان 😀");
        Check(!keys.SendTextAsync("blocked").GetAwaiter().GetResult().Success && !panelVm.Paste.PasteAsync("blocked\nQA").GetAwaiter().GetResult().Success,
            "Low-level native character/paste guard bypassed");
        Pass("WPF keys and saved multiline snippet route only to extension edits; native SendInput/paste entry points reject browser ownership");
        var pending = panelVm.PressAsync(new("late", "Late", "pending"));
        var last = outgoing.Reader.ReadAsync().AsTask().GetAwaiter().GetResult();
        session.End("ConnectionClosed", false); hub.UseWindowsExplicitly();
        Pump(pending);
        Check(panelVm.Status.Contains("غير معروفة", StringComparison.Ordinal) && !outgoing.Reader.TryRead(out _) && !hub.BlocksNativeInput,
            "Pending browser operation re-routed after explicit Windows open");
        var stale = session.SendAsync(new("InsertText", "old")); Check(!stale.GetAwaiter().GetResult().Success, "Stale session wrote");
        // Normal route remains available; pin to our own rejected test HWND to avoid any user input.
        keys.BindBrowserTarget(target!);
        Pump(panelVm.PressAsync(new("normal", "Normal", "q")));
        Check(!panelVm.Status.Contains("جلسة", StringComparison.Ordinal) && !hub.CaptureRoute().BrowserOwned, "Normal route did not resume");
        Check(Encoding.Unicode.GetString(SnippetPasteService.Encode("a\nب😀")) == "a\r\nب😀\0", "Normal saved-text transport changed");
        Check(NativeMethods.GetForegroundWindow() == foregroundAfterOpen, "Guard test changed foreground");
        Pass("pending failure never falls back even after explicit Windows reset; normal routing and multiline encoding remain available (no external typing)");
        panel.CloseForExit(); panelVm.Paste.Dispose(); own.Close(); app.Shutdown();
    }
    private static void Pump(Task task)
    {
        if (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            task.GetAwaiter().OnCompleted(() => frame.Continue = false);
            Dispatcher.PushFrame(frame);
        }
        task.GetAwaiter().GetResult();
    }
}
