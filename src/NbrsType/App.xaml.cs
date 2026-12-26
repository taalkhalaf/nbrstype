using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows.Threading;
using NbrsType.Core;
using NbrsType.BrowserIntegration;
using NbrsType.Services;
using NbrsType.ViewModels;
using NbrsType.Views;

namespace NbrsType;

public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private TrayService? _tray;
    private HotKeyService? _hotKey;
    private DispatcherTimer? _poll;
    private InputLanguageService _input = null!;
    private AppSettings _settings = null!;
    private SettingsViewModel _settingsVm = null!;
    private PanelViewModel _panelVm = null!;
    private SnippetsViewModel _snippetsVm = null!;
    private PanelWindow? _panel;
    private SettingsWindow? _settingsWindow;
    private InputTarget? _settingsTarget;
    private TextInputService _keys = null!;
    private BrowserConnectionService? _browserConnection;
    private readonly BrowserSessionHub _browserSessions = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppLogger.Initialize(AppContext.BaseDirectory);
        AppLogger.Info("Startup");
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            AppLogger.Error("DispatcherUnhandledException", args.Exception);
            Report("تعذر إكمال العملية. أعد المحاولة؛ إن استمرت المشكلة فأعد تشغيل nbrstype.");
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            args.SetObserved();
            AppLogger.Error("UnobservedTaskException", args.Exception);
        };
        try
        {
            var user = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
            _mutex = new Mutex(true, @"Local\nbrstype." + user, out _ownsMutex);
            if (!_ownsMutex) { Shutdown(); return; }

            var dataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "nbrstype");
            // Isolated QA data without changing the normal user's saved snippets/settings.
            if (e.Args.Length == 2 && e.Args[0] == "--data-dir") dataPath = Path.GetFullPath(e.Args[1]);
            var store = new JsonStore(dataPath);
            var warnings = new List<string>();
            store.Warning += message => warnings.Add(message);
            _settings = store.Load("settings.json", () => new AppSettings());
            _settings.Normalize();
            var snippets = store.Load("snippets.json", () => new List<Snippet>(), items =>
                items.All(item => item is not null && item.Id != Guid.Empty && !string.IsNullOrWhiteSpace(item.Title) &&
                    !string.IsNullOrWhiteSpace(item.Content)) && items.Select(s => s.Id).Distinct().Count() == items.Count);

            _input = new InputLanguageService();
            var startup = new StartupService();
            try { _settings.StartWithWindows = startup.IsEnabled(); }
            catch (Exception) { warnings.Add("تعذر قراءة حالة التشغيل مع Windows."); }
            _hotKey = new HotKeyService(_settings.KeyboardShortcut);
            if (_settings.AutoCheckUpdates)
            {
                RunSafely(async () =>
                {
                    var update = await UpdateService.CheckForUpdatesAsync();
                    if (update.UpdateAvailable)
                        Report($"يتوفر إصدار جديد ({update.LatestVersion}). افتح الإعدادات ← حول التطبيق للتحديث.");
                });
            }
            _settingsVm = new(_settings, store, startup, _input, _hotKey.Status, _hotKey);
            _snippetsVm = new(store, snippets, new ClipboardService());
            _keys = new TextInputService(_input);
            _keys.NativeInputBlocked = () => _browserSessions.BlocksNativeInput;
            _panelVm = new(_input, _keys, _settingsVm, _snippetsVm.Items, _browserSessions);
            var browserKeyboard = new BrowserKeyboardService(_input, _keys, GetPanel, sessions: _browserSessions);
            _browserConnection = new BrowserConnectionService(AppContext.BaseDirectory, (request, peer, token) =>
                Dispatcher.InvokeAsync(() => !_settings.BrowserIntegrationEnabled
                    ? BrowserReply.Fail("Disabled", request.Id) : browserKeyboard.Open(request, peer),
                    DispatcherPriority.Normal, token).Task,
                (session, peer, token) => Dispatcher.InvokeAsync(() => _settings.BrowserIntegrationEnabled && browserKeyboard.OpenSession(session, peer),
                    DispatcherPriority.Normal, token).Task);
            _settingsVm.SettingsChanged += () => RunSafely(() => _browserConnection.ConfigureAsync(_settings.BrowserIntegrationEnabled));
            RunSafely(() => _browserConnection.ConfigureAsync(_settings.BrowserIntegrationEnabled));
            _settingsVm.HideRequested += () => _panel?.HideKeyboard();
            _settingsVm.SettingsChanged += () => _tray?.SetShortcut(_settings.KeyboardShortcut);
            _tray = new TrayService(); _tray.SetShortcut(_settings.KeyboardShortcut);
            _tray.ToggleRequested += () => RunSafely(ToggleAsync);
            _tray.PanelRequested += () => RunSafely(ShowPanel);
            _tray.HideRequested += () => _panel?.HideKeyboard();
            _tray.SettingsRequested += () => RunSafely(() => ShowSettings(SettingsSection.General));
            _tray.AboutRequested += () => RunSafely(() => ShowSettings(SettingsSection.About));
            _tray.ExitRequested += () => Shutdown();
            _hotKey.Pressed += () => RunSafely(ShowPanel);
            _input.StateChanged += () =>
            {
                _tray.SetLanguage(KeyboardLayoutPolicy.Label(_input.CurrentLayout)); _panel?.RefreshEnvironment();
            };
            _input.Observe();
            _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
            _poll.Tick += (_, _) => { _browserSessions.ValidateTarget(); _input.Observe(); _panel?.RefreshEnvironment(); _panelVm.Paste.RetryRestore(); }; _poll.Start();
            if (!_hotKey.Registered) warnings.Add(_hotKey.Status);
            if (warnings.Count > 0) Report(string.Join(Environment.NewLine, warnings));
        }
        catch (Exception)
        {
            MessageBox.Show("تعذر بدء nbrstype. تحقق من إمكانية الوصول إلى الملفات ثم أعد المحاولة.", "nbrstype",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private async Task ToggleAsync()
    {
        var result = await _input.ToggleAsync();
        _panelVm.Status = result.Message;
        if (!result.Success) Report(result.Message);
    }

    private void ShowPanel()
    {
        _input.Observe();
        if (_input.IsFullScreen) return;
        _browserSessions.UseWindowsExplicitly();
        _keys.ClearBrowserTarget();
        GetPanel().ShowKeyboard();
    }

    private PanelWindow GetPanel()
    {
        if (_panel is null)
        {
            _panel = new PanelWindow(_settings, _settingsVm, _panelVm, _input);
            _panel.SnippetsRequested += () => RunSafely(() => ShowSettings(SettingsSection.Snippets));
            _panel.SettingsRequested += () => RunSafely(() => ShowSettings(SettingsSection.General));
            _panel.ClipboardRequested += () => RunSafely(async () =>
                await ShowSettings(SettingsSection.Clipboard).PreviewHistoryAsync());
            _panel.ExitRequested += () => Shutdown();
        }
        return _panel;
    }

    private SettingsWindow ShowSettings(SettingsSection section)
    {
        _settingsTarget = _input.ActiveExternalTarget() ?? _input.LastTarget;
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_settingsVm, _snippetsVm, OpenNativeHistory);
            _settingsWindow.Closed += (_, _) => { _settingsWindow = null; _settingsTarget = null; };
        }
        var window = _settingsWindow;
        window.Navigate(section);
        window.Show();
        window.Topmost = _panel is { IsVisible: true, Topmost: true };
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        return window;
    }

    private void OpenNativeHistory()
    {
        if (_browserSessions.BlocksNativeInput) { _panelVm.Status = "أنهِ مسار المتصفح وافتح اللوحة صراحةً لحقل Windows قبل استخدام سجل النظام."; return; }
        var target = _settingsTarget;
        _settingsWindow?.Hide();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (target is not null)
            {
                if (Interop.NativeMethods.GetWindowThreadProcessId(target.Window, out var process) != target.WindowThread ||
                    process != target.Process || InputLanguageService.IsFullScreenWindow(target.Window) ||
                    (!TextInputService.SameDestination(target, _input.ActiveExternalTarget(), false) &&
                     !Interop.NativeMethods.SetForegroundWindow(target.Window)))
                { Report("حدد حقل الكتابة أولًا، ثم افتح سجل Windows."); return; }
            }
            if (TextInputService.ModifiersPressed() || !TextInputService.SendChord(0x5b, 0x56))
                Report("تعذر فتح سجل Windows. استخدم Win + V، أو الإعدادات ← النظام ← الحافظة.");
        }));
    }

    private void Report(string message)
    {
        // Avoid notification overlays while a full-screen app is foreground.
        if (_input is not null && !_input.IsFullScreen) _tray?.Notify(message);
    }

    private void RunSafely(Action action)
    {
        try { action(); } catch (Exception ex) { AppLogger.Error("RunSafely", ex); Report("تعذر فتح النافذة. أعد المحاولة."); }
    }
    private async void RunSafely(Func<Task> action)
    {
        try { await action(); } catch (Exception ex) { AppLogger.Error("RunSafelyAsync", ex); Report("تعذر تنفيذ العملية. أعد المحاولة."); }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _browserSessions.UseWindowsExplicitly();
        _browserConnection?.Dispose();
        _poll?.Stop(); _hotKey?.Dispose();
        _panelVm?.Paste.Dispose();
        _panel?.CloseForExit();
        _settingsWindow?.Close();
        _tray?.Dispose();
        if (_ownsMutex) _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
