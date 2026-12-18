using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using NbrsType.Core;
using NbrsType.Services;
using NbrsType.ViewModels;
using NbrsType.Views;
using NbrsType.Interop;
using System.Windows.Threading;
using MouseButtons = System.Windows.Forms.MouseButtons;
using InputLanguage = NbrsType.Core.InputLanguage;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--session-tests"]) return BrowserSessionTests.Run();
        if (args is ["--session-window-tests"]) return BrowserSessionTests.RunWindows();
        if (args is ["--relay-tests"]) return BrowserSessionTests.RunRelay();
        if (args is ["--relay-fixture", var pipeName]) return BrowserSessionTests.RelayFixture(pipeName);
        if (args is ["--browser-tests"]) return BrowserIntegrationTests.Run();
        if (args is ["--browser-window-tests"]) return BrowserIntegrationTests.RunWindows();
        if (args is ["--explorer-qa", "q" or "ا"]) return TypeIntoExplorerFixture(args[1]);

        if (args is ["--type-qa-foreground"])
        {
            var foreground = NativeMethods.GetForegroundWindow();
            NativeMethods.GetWindowThreadProcessId(foreground, out var processId);
            var processName = System.Diagnostics.Process.GetProcessById((int)processId).ProcessName;
            if (processName is not ("Notepad" or "brave" or "msedge"))
            { Console.WriteLine("Refused: activate the known QA Notepad/browser field first."); return 1; }
            Console.WriteLine("QA destination: " + processName);
            var language = new InputLanguageService(); language.Observe();
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(dispatcher));
            using var paste = new SnippetPasteService(language, new TextInputService(language));
            var task = paste.PasteAsync("مرحبًا من nbrstype\nQA");
            var frame = new System.Windows.Threading.DispatcherFrame();
            task.GetAwaiter().OnCompleted(() => frame.Continue = false);
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            var result = task.GetAwaiter().GetResult();
            Console.WriteLine(result.Message);
            return result.Success ? 0 : 1;
        }
        if (args is ["--keyboard-probe"])
        {
            try
            {
                var application = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                application.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                { Source = new Uri("pack://application:,,,/nbrs.Type;component/Views/Theme.xaml") });
                var service = new InputLanguageService(); service.Observe();
                var foreground = NativeMethods.GetForegroundWindow();
                NativeMethods.GetWindowThreadProcessId(foreground, out var process);
                Console.WriteLine($"Foreground process: {process}; full screen: {service.IsFullScreen}");
                var probeSettings = new AppSettings();
                var probeStore = new JsonStore(Path.Combine(Path.GetTempPath(), "nbrstype-probe-" + Guid.NewGuid().ToString("N")));
                var settingsModel = new SettingsViewModel(probeSettings, probeStore, new StartupService(), service, "probe");
                var model = new PanelViewModel(service, new TextInputService(service), settingsModel, new());
                var keyboard = new PanelWindow(probeSettings, settingsModel, model, service);
                keyboard.ShowKeyboard();
                Console.WriteLine($"Keyboard visible: {keyboard.IsVisible}; foreground preserved: {foreground == NativeMethods.GetForegroundWindow()}");
                keyboard.CloseForExit(); application.Shutdown(); return 0;
            }
            catch (Exception error) { Console.WriteLine(error); return 1; }
        }
        if (args is ["--toggle-foreground"])
        {
            var service = new InputLanguageService(); service.Observe();
            Console.WriteLine("Before: " + KeyboardLayoutPolicy.Label(service.CurrentLayout));
            var result = service.ToggleAsync().GetAwaiter().GetResult();
            service.Observe();
            Console.WriteLine("After: " + KeyboardLayoutPolicy.Label(service.CurrentLayout));
            Console.WriteLine(result.Message);
            return result.Success ? 0 : 1;
        }
        var root = Path.Combine(Path.GetTempPath(), "nbrstype-wpf-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
            { Source = new Uri("pack://application:,,,/nbrs.Type;component/Views/Theme.xaml") });
            var store = new JsonStore(root);
            var input = new InputLanguageService(); // geometry tests use their own windows, not the user's fullscreen state
            var clipboard = new ClipboardService();
            var settings = new AppSettings { KeyboardFloating = true };
            var vm = new SettingsViewModel(settings, store, new StartupService(), input, "Test");
            var panelVm = new PanelViewModel(input, new TextInputService(input), vm, new());
            var panel = new PanelWindow(settings, vm, panelVm, input);
            if (panel.FlowDirection != System.Windows.FlowDirection.LeftToRight ||
                panel.Background is not System.Windows.Media.SolidColorBrush { Color: var color } || color.R != 0x17)
                throw new Exception("Window theme / RTL was not applied");
            panel.Show();
            var panelHandle = new System.Windows.Interop.WindowInteropHelper(panel).Handle;
            if (((long)NativeMethods.GetWindowLongPtr(panelHandle, -20) & 0x08000000) == 0 || panel.ShowActivated)
                throw new Exception("Keyboard must use WS_EX_NOACTIVATE / ShowActivated=false");
            Console.WriteLine("PASS native non-activating keyboard style");
            panel.Left = 250; panel.Top = 200; panel.Width = 720; panel.Height = 500;
            panel.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => { }));
            var floatingBefore = new System.Windows.Rect(panel.Left, panel.Top, panel.ActualWidth, panel.ActualHeight);
            panelVm.FloatingCommand.Execute(null);
            panel.UpdateLayout();
            var monitorInfo = new NativeMethods.MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MonitorInfo>() };
            if (!NativeMethods.GetWindowRect(panelHandle, out var docked) ||
                !NativeMethods.GetMonitorInfo(NativeMethods.MonitorFromWindow(panelHandle, 2), ref monitorInfo) ||
                docked.Bottom > monitorInfo.Work.Bottom || docked.Left < monitorInfo.Work.Left || docked.Right > monitorInfo.Work.Right)
                throw new Exception("Docked keyboard must remain inside the monitor work area above the taskbar");
            panelVm.FloatingCommand.Execute(null);
            panel.UpdateLayout();
            if (Math.Abs(panel.Left - floatingBefore.Left) > 1 || Math.Abs(panel.Top - floatingBefore.Top) > 1 ||
                Math.Abs(panel.ActualWidth - floatingBefore.Width) > 1 || Math.Abs(panel.ActualHeight - floatingBefore.Height) > 1)
                throw new Exception("Dock/float round trip lost floating bounds");
            Console.WriteLine("PASS dock above taskbar / floating round trip");
            var expected = new System.Windows.Rect(panel.Left, panel.Top, panel.ActualWidth, panel.ActualHeight);
            panel.MinimizeToBubble();
            panel.MinimizeToBubble();
            if (panel.IsVisible || !panel.BubbleVisible || app.Windows.OfType<KeyboardBubble>().Count() != 1)
                throw new Exception("Expected exactly one visible bubble");
            panel.ShowKeyboardForBrowser(); // same reveal/bubble restore path, without observing the unrelated foreground app
            if (!panel.IsVisible || panel.BubbleVisible || !settings.KeyboardFloating)
                throw new Exception("Bubble restore must reopen the previous mode");
            var clamp = KeyboardBubble.Clamp(new System.Drawing.Rectangle(-1000, 0, 1000, 750), -1500, 799, 64, 64);
            if (clamp.X != -1000 || clamp.Y != 686) throw new Exception("Off-screen bubble not constrained");
            Console.WriteLine("PASS one bubble, show-only restore and monitor geometry");
            panel.Close();
            if (panel.IsVisible) throw new Exception("Close must hide the panel");
            panel.CloseForExit();
            Console.WriteLine("PASS panel XAML creation / show / hide / close");
            var restored = store.Load("settings.json", () => new AppSettings());
            if (restored.PanelLeft != expected.Left || restored.PanelTop != expected.Top ||
                restored.PanelWidth != expected.Width || restored.PanelHeight != expected.Height)
                throw new Exception("Panel bounds not saved: " + System.Text.Json.JsonSerializer.Serialize(restored));
            Console.WriteLine("PASS resized / moved panel bounds persisted");
            var packets = TextInputService.BuildText("Aع😀\r\n\t");
            if (System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.NativeInput>() != 40 || packets.Length != 8 ||
                packets[0].Scan != 'A' || packets[2].Scan != 'ع' ||
                packets[0].Flags != 4 || packets[1].Flags != 6 || packets.Any(p => p.Type != 1 || p.VirtualKey != 0))
                throw new Exception("Unicode / newline / tab INPUT packets are invalid");
            Console.WriteLine("PASS Unicode key path excludes control characters");
            var chunk = string.Concat(Enumerable.Repeat("العربية English 😀 ", 1000));
            var saved = chunk + "\nSecond line\t" + chunk;
            if (System.Text.Encoding.Unicode.GetString(SnippetPasteService.Encode(saved)) != chunk + "\r\nSecond line\t" + chunk + "\0")
                throw new Exception("Clipboard transport changed the text payload");
            Console.WriteLine("PASS long Arabic, English, emoji and multiline clipboard payload");
            var sleepingBrowser = new InputTarget(101, 1, 9, 0, 1);
            var restoredBrowser = sleepingBrowser with { Focus = 55 };
            if (!TextInputService.SameDestination(sleepingBrowser, restoredBrowser, false) ||
                TextInputService.SameDestination(sleepingBrowser, restoredBrowser, true) ||
                TextInputService.SameDestination(sleepingBrowser, restoredBrowser with { Process = 10 }, false) ||
                TextInputService.SameDestination(sleepingBrowser, restoredBrowser with { Window = 102 }, false))
                throw new Exception("Chromium focus restoration must preserve process/window and then pin focus");
            Console.WriteLine("PASS restored browser focus identity and cross-window refusal");
            var snippetsEditor = new SnippetsViewModel(store, [], clipboard);
            var settingsWindow = new SettingsWindow(vm, snippetsEditor, () => {});
            settingsWindow.Show();
            foreach (var section in Enum.GetValues<SettingsSection>())
            {
                settingsWindow.Navigate(section);
                if (!settingsWindow.IsVisible || settingsWindow.CurrentSection != section)
                    throw new Exception("Settings must reuse the current window for " + section);
            }
            settingsWindow.Navigate(SettingsSection.Snippets);
            snippetsEditor.Title = "QA test";
            snippetsEditor.Content = "before";
            snippetsEditor.AddCommand.Execute(null);
            snippetsEditor.Content = "after\nبعد";
            settingsWindow.Close();
            var persistedSnippets = store.Load("snippets.json", () => new List<Snippet>());
            if (persistedSnippets.Single().Content != "after\nبعد")
                throw new Exception("Closing Settings must commit a pending snippet edit");
            Console.WriteLine("PASS single settings window / seven sections / snippet edit autosave");
            TestTrayClicks();
            var ownWindow = new System.Windows.Window { Width = 300, Height = 200 };
            ownWindow.Show();
            ownWindow.Activate();
            var ownHandle = new System.Windows.Interop.WindowInteropHelper(ownWindow).Handle;
            if (NativeMethods.GetForegroundWindow() == ownHandle)
            {
                var withoutTarget = new InputLanguageService();
                withoutTarget.Observe();
                withoutTarget.ToggleAsync().GetAwaiter().GetResult();
                var selected = KeyboardLayoutPolicy.LanguageOf(withoutTarget.CurrentLayout);
                withoutTarget.Observe();
                if (selected == InputLanguage.Other || KeyboardLayoutPolicy.LanguageOf(withoutTarget.CurrentLayout) != selected)
                    throw new Exception("The selected keyboard layout must survive observation without a foreign field");
                withoutTarget.ToggleAsync().GetAwaiter().GetResult();
                if (KeyboardLayoutPolicy.LanguageOf(withoutTarget.CurrentLayout) == selected)
                    throw new Exception("The globe must toggle without a foreign field");
                Console.WriteLine("PASS keyboard language selection without an external field");
            }
            else Console.WriteLine("SKIP keyboard language selection: Windows denied test window activation");
            ownWindow.Close();
            var testKey = @"Software\nbrstype-tests\" + Guid.NewGuid().ToString("N");
            try
            {
                var startup = new StartupService(testKey);
                if (startup.IsEnabled()) throw new Exception("Startup must default off");
                startup.SetEnabled(true);
                if (!startup.IsEnabled()) throw new Exception("Startup registration not persisted");
                startup.SetEnabled(false);
                if (startup.IsEnabled()) throw new Exception("Startup registration not removed");
                Console.WriteLine("PASS startup registry service in isolated HKCU test key");
            }
            finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(testKey, false); }
            if (args is not ["--skip-hotkey"])
            {
            using (var first = new HotKeyService())
            {
                if (!first.Registered) throw new Exception("Ctrl+Alt+K is already in use; close nbrstype before this test");
                using var duplicate = new HotKeyService();
                if (duplicate.Registered) throw new Exception("Expected hotkey conflict");
                Console.WriteLine("PASS hotkey registration / conflict reporting");
                using (var blocker = new HotKeyService("Ctrl+Alt+J"))
                {
                    if (!blocker.Registered || first.TryChange("Ctrl+Alt+J") || first.Shortcut != "Ctrl+Alt+K" || !first.Registered)
                        throw new Exception("Changing to an occupied shortcut must preserve the original");
                }
                if (!first.TryChange("Ctrl+Alt+J") || first.Shortcut != "Ctrl+Alt+J") throw new Exception("Shortcut change failed");
                Console.WriteLine("PASS shortcut change and rollback on conflict");
            }
            using (var released = new HotKeyService())
            {
                if (!released.Registered) throw new Exception("Hotkey was not released");
                Console.WriteLine("PASS hotkey released on dispose");
            }
            }
            else Console.WriteLine("SKIP existing global hotkey tests: preserve the running user's instance");
            if (TextDirectionHelper.For("123 مرحبًا", InputLanguage.English) != System.Windows.FlowDirection.RightToLeft) throw new Exception("RTL detection");
            if (TextDirectionHelper.For("123 Hello مرحبا", InputLanguage.Arabic) != System.Windows.FlowDirection.LeftToRight) throw new Exception("LTR detection");
            Console.WriteLine("PASS first strong character direction");
            var fullscreen = new System.Windows.Window
            {
                WindowStyle = System.Windows.WindowStyle.None, ResizeMode = System.Windows.ResizeMode.NoResize,
                Left = 0, Top = 0, Width = System.Windows.SystemParameters.PrimaryScreenWidth,
                Height = System.Windows.SystemParameters.PrimaryScreenHeight, ShowInTaskbar = false
            };
            fullscreen.Show();
            if (!InputLanguageService.IsFullScreenWindow(new System.Windows.Interop.WindowInteropHelper(fullscreen).Handle))
                throw new Exception("Borderless fullscreen detection failed");
            fullscreen.Close();
            if (InputLanguageService.IsFullScreenWindow(0)) throw new Exception("Null window is not fullscreen");
            Console.WriteLine("PASS borderless fullscreen detection (synthetic window)");
            app.Shutdown();
            return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static void TestTrayClicks()
    {
        var toggles = 0;
        var opens = 0;
        using (var tray = new TrayService())
        {
            tray.ToggleRequested += () => toggles++;
            tray.PanelRequested += () => opens++;
            tray.MouseDown(MouseButtons.Left, 1);
            tray.MouseUp(MouseButtons.Left);
            tray.MouseDown(MouseButtons.Left, 2);
            tray.MouseUp(MouseButtons.Left);
            WaitForTrayClick();
            if (toggles != 0 || opens != 1) throw new Exception("Double click must cancel the pending language toggle");
            tray.MouseDown(MouseButtons.Left, 1);
            tray.MouseUp(MouseButtons.Left);
            tray.MouseDown(MouseButtons.Right, 1);
            tray.MouseUp(MouseButtons.Right);
            WaitForTrayClick();
            if (toggles != 1 || opens != 1) throw new Exception("Single click after double click must toggle exactly once");
        }
        using (var restarted = new TrayService())
        {
            restarted.ToggleRequested += () => toggles++;
            restarted.MouseDown(MouseButtons.Left, 1);
            restarted.MouseUp(MouseButtons.Left);
            WaitForTrayClick();
            if (toggles != 2) throw new Exception("Single click must work on a new tray instance");
        }
        Console.WriteLine("PASS tray single / native double / intervening right / new instance");
    }

    private static int TypeIntoExplorerFixture(string character)
    {
        var service = new InputLanguageService();
        if (service.ActiveExternalTarget() is not { RequiresOriginalFocus: true, Focus: not 0 } target)
        { Console.WriteLine("Refused: focus a text field in the Explorer QA window first."); return 1; }
        var caption = new StringBuilder(150);
        GetWindowText(target.Window, caption, caption.Capacity);
        if (!caption.ToString().StartsWith("nbrstype-v040-qa - ", StringComparison.Ordinal))
        { Console.WriteLine("Refused: open the nbrstype-v040-qa folder before typing."); return 1; }
        var focusClass = new StringBuilder(100);
        NativeMethods.GetClassName(target.Focus, focusClass, focusClass.Capacity);
        var result = new TextInputService(service).SendTextAsync(character).GetAwaiter().GetResult();
        Console.WriteLine($"Explorer QA focus class: {focusClass}; {result.Message}");
        return result.Success ? 0 : 1;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, StringBuilder caption, int capacity);

    private static void WaitForTrayClick()
    {
        var frame = new DispatcherFrame();
        var timeout = System.Windows.Forms.SystemInformation.DoubleClickTime + 100;
        var end = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(timeout) };
        end.Tick += (_, _) => { end.Stop(); frame.Continue = false; };
        end.Start();
        Dispatcher.PushFrame(frame);
    }
}
