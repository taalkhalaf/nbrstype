using System.IO;
using NbrsType.Core;
using NbrsType.Services;
using NbrsType.ViewModels;
using NbrsType.Views;
using NbrsType.Interop;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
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
            { Source = new Uri("pack://application:,,,/nbrstype;component/Views/Theme.xaml") });
            var store = new JsonStore(root);
            var input = new InputLanguageService(); input.Observe();
            var clipboard = new ClipboardService();
            var settings = new AppSettings();
            var vm = new SettingsViewModel(settings, store, new StartupService(), input, "Test");
            var panelVm = new PanelViewModel(input, clipboard);
            var panel = new PanelWindow(settings, vm, panelVm, clipboard);
            if (panel.FlowDirection != System.Windows.FlowDirection.RightToLeft ||
                panel.Background is not System.Windows.Media.SolidColorBrush { Color: var color } || color.R != 0x11)
                throw new Exception("Window theme / RTL was not applied");
            panel.Show();
            panel.Left = 250; panel.Top = 200; panel.Width = 720; panel.Height = 500;
            panel.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => { }));
            var expected = new System.Windows.Rect(panel.Left, panel.Top, panel.ActualWidth, panel.ActualHeight);
            panel.Close();
            if (panel.IsVisible) throw new Exception("Close must hide the panel");
            panel.CloseForExit();
            Console.WriteLine("PASS panel XAML creation / show / hide / close");
            var restored = store.Load("settings.json", () => new AppSettings());
            if (restored.PanelLeft != expected.Left || restored.PanelTop != expected.Top ||
                restored.PanelWidth != expected.Width || restored.PanelHeight != expected.Height)
                throw new Exception("Panel bounds not saved: " + System.Text.Json.JsonSerializer.Serialize(restored));
            Console.WriteLine("PASS resized / moved panel bounds persisted");
            var windows = new System.Windows.Window[]
            {
                new SettingsWindow(vm), new SnippetsWindow(new(store, [], clipboard), clipboard), new AboutWindow()
            };
            foreach (var window in windows)
            {
                window.Show(); window.Close(); Console.WriteLine("PASS " + window.GetType().Name);
            }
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
            using (var first = new HotKeyService())
            {
                if (!first.Registered) throw new Exception("Ctrl+Alt+K is already in use; close nbrstype before this test");
                using var duplicate = new HotKeyService();
                if (duplicate.Registered) throw new Exception("Expected hotkey conflict");
                Console.WriteLine("PASS hotkey registration / conflict reporting");
            }
            using (var released = new HotKeyService())
            {
                if (!released.Registered) throw new Exception("Hotkey was not released");
                Console.WriteLine("PASS hotkey released on dispose");
            }
            panelVm.Text = "123 مرحبًا";
            if (panelVm.TextDirection != System.Windows.FlowDirection.RightToLeft) throw new Exception("RTL detection");
            panelVm.Text = "123 Hello مرحبا";
            if (panelVm.TextDirection != System.Windows.FlowDirection.LeftToRight) throw new Exception("LTR detection");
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
}
