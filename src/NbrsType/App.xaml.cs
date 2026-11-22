using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows.Threading;
using NbrsType.Core;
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
    private ClipboardService _clipboard = null!;
    private AppSettings _settings = null!;
    private SettingsViewModel _settingsVm = null!;
    private PanelViewModel _panelVm = null!;
    private SnippetsViewModel _snippetsVm = null!;
    private PanelWindow? _panel;
    private readonly Dictionary<Type, Window> _windows = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            Report("تعذر إكمال العملية. أعد المحاولة؛ إن استمرت المشكلة فأعد تشغيل nbrstype.");
        };
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();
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

            _input = new InputLanguageService(); _clipboard = new ClipboardService();
            var startup = new StartupService();
            try { _settings.StartWithWindows = startup.IsEnabled(); }
            catch (Exception) { warnings.Add("تعذر قراءة حالة التشغيل مع Windows."); }
            _hotKey = new HotKeyService(_settings.KeyboardShortcut);
            _settingsVm = new(_settings, store, startup, _input, _hotKey.Status, _hotKey);
            _snippetsVm = new(store, snippets, _clipboard);
            _panelVm = new(_input, new TextInputService(_input), _settingsVm, _snippetsVm.Items);
            _settingsVm.ManageSnippetsRequested += () => RunSafely(() => ShowAuxiliary(() => new SnippetsWindow(_snippetsVm, _clipboard)));
            _settingsVm.HideRequested += () => _panel?.HideKeyboard();
            _settingsVm.ClipboardRequested += () => RunSafely(ShowClipboardHistory);
            _settingsVm.SettingsChanged += () => _tray?.SetShortcut(_settings.KeyboardShortcut);
            _tray = new TrayService(); _tray.SetShortcut(_settings.KeyboardShortcut);
            _tray.ToggleRequested += () => RunSafely(ToggleAsync);
            _tray.PanelRequested += () => RunSafely(ShowPanel);
            _tray.HideRequested += () => _panel?.HideKeyboard();
            _tray.SettingsRequested += () => RunSafely(() => ShowAuxiliary(() => new SettingsWindow(_settingsVm)));
            _tray.AboutRequested += () => RunSafely(() => ShowAuxiliary(() => new AboutWindow()));
            _tray.ExitRequested += () => Shutdown();
            _hotKey.Pressed += () => RunSafely(ShowPanel);
            _input.StateChanged += () =>
            {
                _tray.SetLanguage(KeyboardLayoutPolicy.Label(_input.CurrentLayout)); _panel?.RefreshEnvironment();
            };
            _input.Observe();
            _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
            _poll.Tick += (_, _) => { _input.Observe(); _panel?.RefreshEnvironment(); _panelVm.Paste.RetryRestore(); }; _poll.Start();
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
        if (_panel is null)
        {
            _panel = new PanelWindow(_settings, _settingsVm, _panelVm, _input);
            _panel.SnippetsRequested += () => RunSafely(() => ShowAuxiliary(() => new SnippetsWindow(_snippetsVm, _clipboard)));
            _panel.SettingsRequested += () => RunSafely(() => ShowAuxiliary(() => new SettingsWindow(_settingsVm)));
            _panel.ClipboardRequested += () => RunSafely(ShowClipboardHistory);
        }
        _panel.ShowKeyboard();
    }

    private void ShowClipboardHistory()
    {
        var target = _input.ActiveExternalTarget() ?? _input.LastTarget;
        ShowAuxiliary(() => new ClipboardHistoryWindow(() =>
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (target is not null && !InputLanguageService.IsFullScreenWindow(target.Window) &&
                    (!TextInputService.SameDestination(target, _input.ActiveExternalTarget(), false) &&
                     !Interop.NativeMethods.SetForegroundWindow(target.Window)))
                { Report("حدد حقل الكتابة أولًا، ثم افتح سجل Windows."); return; }
                if (TextInputService.ModifiersPressed() || !TextInputService.SendChord(0x5b, 0x56))
                    Report("تعذر فتح سجل Windows. استخدم Win + V، أو الإعدادات ← النظام ← الحافظة.");
            }))));
    }

    private void ShowAuxiliary<T>(Func<T> create) where T : Window
    {
        if (!_windows.TryGetValue(typeof(T), out var window))
        {
            window = create(); _windows[typeof(T)] = window;
            window.Closed += (_, _) => _windows.Remove(typeof(T));
        }
        window.Show();
        window.Topmost = _panel is { IsVisible: true, Topmost: true };
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private void Report(string message)
    {
        // Avoid notification overlays while a full-screen app is foreground.
        if (_input is not null && !_input.IsFullScreen) _tray?.Notify(message);
    }

    private void RunSafely(Action action)
    {
        try { action(); } catch (Exception) { Report("تعذر فتح النافذة. أعد المحاولة."); }
    }
    private async void RunSafely(Func<Task> action)
    {
        try { await action(); } catch (Exception) { Report("تعذر تنفيذ العملية. أعد المحاولة."); }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _poll?.Stop(); _hotKey?.Dispose();
        _panelVm?.Paste.Dispose();
        _panel?.CloseForExit();
        foreach (var window in _windows.Values.ToArray()) window.Close();
        _tray?.Dispose();
        if (_ownsMutex) _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
