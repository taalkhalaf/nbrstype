using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using NbrsType.BrowserIntegration;
using NbrsType.Core;
using NbrsType.Interop;
using NbrsType.Services;
using NbrsType.ViewModels;
using NbrsType.Views;
using Application = System.Windows.Application;
using TextBox = System.Windows.Controls.TextBox;

internal static class BrowserIntegrationTests
{
    private static readonly BrowserRequest Request = new(1, "2f06cb8b-41c4-47a2-a6b3-f9f489763b90", BrowserProtocol.OpenCommand);
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Pass(string message) => Console.WriteLine("PASS " + message);

    internal static int Run()
    {
        try { TransportTests().GetAwaiter().GetResult(); WindowTests(); return 0; }
        catch (Exception error) { Console.WriteLine(error); return 1; }
    }

    internal static int RunWindows()
    {
        try { WindowTests(); return 0; }
        catch (Exception error) { Console.WriteLine(error); return 1; }
    }

    private static async Task TransportTests()
    {
        var parsed = BrowserProtocol.Parse(BrowserProtocol.Encode(Request));
        Check(parsed.Request == Request && parsed.Error is null, "Valid request rejected");
        Pass("valid open request / correlation ID");
        var id = Request.Id;
        foreach (var json in new[] { "[]", "{", "null", "{}", $"{{\"version\":1,\"id\":\"{id}\",\"command\":3}}",
            $"{{\"version\":1,\"id\":\"{id}\",\"command\":\"{BrowserProtocol.OpenCommand}\",\"text\":\"private\"}}",
            $"{{\"version\":1,\"version\":1,\"id\":\"{id}\",\"command\":\"{BrowserProtocol.OpenCommand}\"}}" })
            Check(BrowserProtocol.Parse(Encoding.UTF8.GetBytes(json)).Error?.Code == "InvalidMessage", "Malformed request accepted");
        Check(BrowserProtocol.Parse(new byte[] { 0xff }).Error?.Code == "InvalidMessage", "Invalid UTF8 accepted");
        Pass("malformed JSON / UTF8 / duplicate and extra fields rejected without reading field data");
        Check(BrowserProtocol.Parse(BrowserProtocol.Encode(Request with { Command = "Execute" })).Error?.Code == "UnknownCommand", "Unknown command accepted");
        Check(BrowserProtocol.Parse(BrowserProtocol.Encode(Request with { Version = 2 })).Error?.Code == "UnsupportedVersion", "Unknown version accepted");
        Pass("unknown command and unsupported protocol version rejected");
        Check(BrowserProtocol.Parse(new byte[4097]).Error?.Code == "MessageTooLarge", "Oversize JSON accepted");
        foreach (var length in new[] { 4097u, uint.MaxValue })
        {
            var header = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(header, length);
            try { await BrowserProtocol.ReadFrameAsync(new MemoryStream(header)); throw new Exception("Oversize frame accepted"); }
            catch (BrowserProtocolException error) { Check(error.Code == "MessageTooLarge", "Wrong size error"); }
        }
        Pass("oversize and uint32-max frames rejected before payload allocation");
        foreach (var truncated in new byte[][] { [1], [1, 0, 0, 0], [20, 0, 0, 0, 123] })
        {
            try { await BrowserProtocol.ReadFrameAsync(new MemoryStream(truncated)); throw new Exception("Truncated frame accepted"); }
            catch (BrowserProtocolException error) { Check(error.Code == "TruncatedMessage", "Wrong truncation error"); }
        }
        using var emptyOutput = new MemoryStream();
        var dispatches = 0;
        await BrowserProtocol.ServeOnceAsync(new MemoryStream(), emptyOutput,
            (request, _) => { dispatches++; return Task.FromResult(BrowserReply.Opened(request.Id, false)); });
        Check(dispatches == 0 && emptyOutput.Length == 0, "EOF dispatched a command");
        using var framed = new MemoryStream();
        await BrowserProtocol.WriteFrameAsync(framed, BrowserProtocol.Encode(Request)); framed.Position = 0;
        using var response = new MemoryStream();
        await BrowserProtocol.ServeOnceAsync(framed, response, (request, _) =>
        { dispatches++; return Task.FromResult(BrowserReply.Opened(request.Id, false)); });
        response.Position = 0;
        Check(dispatches == 1 && ReadReply(await BrowserProtocol.ReadFrameAsync(response)) is { Success: true, Id: var replyId } && replyId == Request.Id,
            "Framed endpoint response failed");
        Pass("binary framing / truncation / EOF without dispatch / exactly one dispatch");

        var directory = Path.GetFullPath(AppContext.BaseDirectory);
        var withoutSeparator = Path.TrimEndingDirectorySeparator(directory);
        Check(BrowserPeerIdentity.PipeName(directory) == BrowserPeerIdentity.PipeName(withoutSeparator) &&
            BrowserPeerIdentity.PipeName(withoutSeparator) == BrowserPeerIdentity.PipeName(withoutSeparator + Path.DirectorySeparatorChar) &&
            BrowserPeerIdentity.PipeName(withoutSeparator) != BrowserPeerIdentity.PipeName(Path.Combine(directory, "different-install")),
            "AppContext.BaseDirectory and trimmed host directory must use the same pipe, while installations remain isolated");
        Pass("pipe identity normalizes application/host trailing separator and isolates another installation");
        var hostPath = Path.GetFullPath(Path.Combine(directory, NativeHostRegistration.HostExecutable));
        var origin = "chrome-extension://" + new string('a', 32) + "/";
        var manifestPath = Path.Combine(directory, "test-in-memory-only.json");
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new { name = NativeHostRegistration.HostName, type = "stdio", path = hostPath, allowed_origins = new[] { origin } });
        var grant = NativeHostRegistration.ParseManifest(manifest, manifestPath, directory, false);
        Check(grant is not null && NativeHostRegistration.AuthorizeLaunch([grant], [origin, "--parent-window=0"]), "Allowlist parser failed");
        Check(!NativeHostRegistration.AuthorizeLaunch([grant!], ["https://example.com/"]) &&
            !NativeHostRegistration.AuthorizeLaunch([grant!], [origin + "bad"]) &&
            !NativeHostRegistration.AuthorizeLaunch([grant!], [origin, "--execute=bad"]), "Launch allowlist bypass");
        var firefoxId = "qa@nbrstype.invalid";
        var firefox = NativeHostRegistration.ParseManifest(JsonSerializer.SerializeToUtf8Bytes(new {
            name = NativeHostRegistration.HostName, type = "stdio", path = hostPath, allowed_extensions = new[] { firefoxId } }), manifestPath, directory, true);
        Check(firefox is not null && NativeHostRegistration.AuthorizeLaunch([firefox], [manifestPath, firefoxId]) &&
            !NativeHostRegistration.AuthorizeLaunch([firefox], [manifestPath + "bad", firefoxId]), "Firefox launch validation failed");
        var wildcard = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(manifest).Replace(new string('a', 32), "*"));
        Check(NativeHostRegistration.ParseManifest(wildcard, manifestPath, directory, false) is null, "Wildcard caller accepted");
        Pass("Chromium and Firefox launch allowlists; URLs, wildcard and extra launch commands rejected (in-memory fixtures, no registration)");

        var pipeName = "nbrstype.qa." + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource();
        var calls = 0;
        var server = BrowserPipe.ListenAsync(pipeName, _ => new(Environment.ProcessId, Environment.ProcessId), (request, _, _) =>
        { Interlocked.Increment(ref calls); return Task.FromResult(BrowserReply.Opened(request.Id, calls > 1)); }, stop.Token);
        // Disconnect before a request. The same server must still accept the next client.
        using (var disconnected = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
            await disconnected.ConnectAsync(1000);
        var actual = await BrowserPipe.SendAsync(pipeName, Request, _ => true, CancellationToken.None);
        Check(actual.Success && actual.Id == Request.Id && calls == 1, "Real named-pipe roundtrip failed");
        var again = await BrowserPipe.SendAsync(pipeName, Request with { Id = Guid.NewGuid().ToString() }, _ => true, CancellationToken.None);
        Check(again.Code == "AlreadyVisible" && calls == 2, "Second request failed");
        var unknown = await BrowserPipe.SendAsync(pipeName, Request with { Command = "Execute" }, _ => true, CancellationToken.None);
        Check(unknown.Code == "UnknownCommand" && calls == 2, "Unknown IPC command dispatched");
        using (var oversize = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await oversize.ConnectAsync(1000);
            var header = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(header, 4097);
            await oversize.WriteAsync(header); await oversize.FlushAsync();
            Check(ReadReply(await BrowserProtocol.ReadFrameAsync(oversize)).Code == "MessageTooLarge" && calls == 2, "Oversize IPC accepted");
        }
        var spoofedServer = await BrowserPipe.SendAsync(pipeName, Request,
            pipe => BrowserPeerIdentity.AuthenticateServer(pipe, directory), CancellationToken.None);
        Check(spoofedServer.Code == "Unauthorized" && calls == 2, "Different server executable trusted");
        stop.Cancel(); await server;
        Pass("real OS pipe: roundtrip, disconnect, unknown/oversize rejection, server image check and cancellation (test UI handler)");

        using var deniedStop = new CancellationTokenSource();
        var deniedName = pipeName + ".denied";
        var deniedServer = BrowserPipe.ListenAsync(deniedName, p => BrowserPeerIdentity.AuthenticateClient(p, directory),
            (_, _, _) => throw new Exception("Unauthenticated client dispatched"), deniedStop.Token);
        var denied = await BrowserPipe.SendAsync(deniedName, Request, _ => true, CancellationToken.None);
        Check(!denied.Success && denied.Code == "Unauthorized", "Non-host process authorized");
        deniedStop.Cancel(); await deniedServer;
        Check(!BrowserPeerIdentity.MatchesProcess(Environment.ProcessId, Path.Combine(directory, "nbrs.Type.exe")), "Different image accepted");
        Pass("production peer check rejects test executable; full image path and OS peer PID enforced");
        using var unavailable = new CancellationTokenSource(150);
        Check(!(await BrowserPipe.SendAsync(pipeName + ".absent", Request, _ => true, unavailable.Token)).Success, "Missing app accepted");
        Pass("unavailable application returns failure without launch or replay");

        var root = FindRoot();
        var host = Path.Combine(root, "src/NbrsType.BrowserHost/bin/Release/net10.0-windows/win-x64/nbrstype-browser-host.exe");
        using var process = Process.Start(new ProcessStartInfo(host) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var hostReply = ReadReply(await BrowserProtocol.ReadFrameAsync(process.StandardOutput.BaseStream));
        await process.WaitForExitAsync(new CancellationTokenSource(5000).Token);
        Check(hostReply.Code == "NotConfigured" && process.ExitCode == 2 && await process.StandardOutput.BaseStream.ReadAsync(new byte[1]) == 0,
            "Unregistered production host did not fail closed");
        Pass("real native-host process emits one NotConfigured frame without registration, UI or listener");
    }

    private static BrowserReply ReadReply(byte[]? bytes) => JsonSerializer.Deserialize<BrowserReply>(bytes!, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    private static string FindRoot()
    {
        var path = new DirectoryInfo(AppContext.BaseDirectory);
        while (path is not null && !File.Exists(Path.Combine(path.FullName, "nbrstype.sln"))) path = path.Parent;
        return path?.FullName ?? throw new Exception("Missing test workspace");
    }

    private static void WindowTests()
    {
        var root = Path.Combine(FindRoot(), ".test-data/v050-browser-" + Guid.NewGuid().ToString("N"));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/nbrs.Type;component/Views/Theme.xaml") });
        var input = new InputLanguageService(); // isolated simulated environment; do not inherit another app's fullscreen state
        var keys = new TextInputService(input);
        var settings = new AppSettings();
        var store = new JsonStore(root);
        var vm = new SettingsViewModel(settings, store, new StartupService(), input, "QA");
        var snippets = new SnippetsViewModel(store, [], new ClipboardService());
        using var connection = new BrowserConnectionService(AppContext.BaseDirectory, (_, _, _) => throw new Exception("No extension must dispatch nothing"));
        connection.ConfigureAsync(true).GetAwaiter().GetResult();
        Check(!connection.Listening && !vm.BrowserIntegrationAvailable && vm.BrowserIntegrationToggleVisibility == Visibility.Collapsed, "Listener/toggle active without registration");
        vm.BrowserIntegrationEnabled = true;
        Check(!settings.BrowserIntegrationEnabled, "Unconfigured integration enabled");
        var settingsWindow = new SettingsWindow(vm, snippets, () => { });
        settingsWindow.Navigate(SettingsSection.BrowserIntegration);
        Check(settingsWindow.CurrentSection == SettingsSection.BrowserIntegration, "Missing unified browser section");
        settingsWindow.Close();
        Pass("normal component without extension: no listener or ineffective toggle; unified settings section");

        // Explicit native-target simulation: the environment denied external foreground activation.
        // This tests WPF show behavior and routing policy, NOT a browser field or DOM identity.
        var text = new TextBox { Text = "QA sentinel\nسطر", AcceptsReturn = true };
        var own = new Window { Width = 420, Height = 220, Content = text, ShowActivated = false };
        own.Show(); Pump();
        var handle = new WindowInteropHelper(own).Handle;
        var thread = NativeMethods.GetWindowThreadProcessId(handle, out var pid);
        InputTarget? simulated = new(handle, thread, pid, handle, thread);
        var foreground = NativeMethods.GetForegroundWindow();
        var layout = NativeMethods.GetKeyboardLayout(thread);
        var selected = input.CurrentLayout;
        PanelWindow? panel = null;
        var created = 0;
        var panelVm = new PanelViewModel(input, keys, vm, []);
        var handler = new BrowserKeyboardService(input, keys, () => panel ??= CreatePanel(), () => simulated);
        PanelWindow CreatePanel() { created++; return new PanelWindow(settings, vm, panelVm, input); }
        var peer = new BrowserPeer(Environment.ProcessId, Environment.ProcessId);
        Check(handler.Open(Request, peer).Code == "Opened", "Open request failed");
        Pump();
        Check(panel!.IsVisible && NativeMethods.GetForegroundWindow() == foreground, "Show activated keyboard");
        Check(handler.Open(Request, peer).Code == "AlreadyVisible" && created == 1 && app.Windows.OfType<PanelWindow>().Count() == 1, "Duplicate keyboard");
        Check(NativeMethods.GetKeyboardLayout(thread) == layout && input.CurrentLayout == selected, "Request changed language");
        Check(text.Text == "QA sentinel\nسطر", "Request inserted text or Enter");
        Pass("real WPF keyboard opens/reuses without activation, language change or text; native target is SIMULATED");
        simulated = null;
        Check(handler.Open(Request, peer).Code == "NoEligibleTarget", "Removed target accepted");
        simulated = new(handle, thread, (uint)(Environment.ProcessId + 1), handle, thread);
        Check(handler.Open(Request, peer).Code == "NoEligibleTarget", "Wrong foreground process accepted");
        // The bound target is our own test process, so production Capture must reject it and never send keys.
        Check(!keys.SendTextAsync("must not appear").GetAwaiter().GetResult().Success, "Bound input escaped");
        using var paste = new SnippetPasteService(input, keys);
        Check(!paste.PasteAsync("first\nثان").GetAwaiter().GetResult().Success, "Bound paste escaped");
        Pass("missing/wrong simulated target refused; real input and multiline paste cannot leave the bound target");
        panel.CloseForExit(); panelVm.Paste.Dispose(); own.Close(); app.Shutdown();
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
}
