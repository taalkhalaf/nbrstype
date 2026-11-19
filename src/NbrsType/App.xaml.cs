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
            _hotKey = new HotKeyService();
            _settingsVm = new(_settings, store, startup, _input, _hotKey.Status);
            _panelVm = new(_input, _clipboard);
            _snippetsVm = new(store, snippets, _clipboard);
            _settingsVm.SettingsChanged += UpdateTopmost;
            _tray = new TrayService();
            _tray.ToggleRequested += () => RunSafely(ToggleAsync);
            _tray.PanelRequested += () => RunSafely(ShowPanel);
            _tray.SnippetsRequested += () => RunSafely(() => ShowAuxiliary(() => new SnippetsWindow(_snippetsVm, _clipboard)));
            _tray.SettingsRequested += () => RunSafely(() => ShowAuxiliary(() => new SettingsWindow(_settingsVm)));
            _tray.AboutRequested += () => RunSafely(() => ShowAuxiliary(() => new AboutWindow()));
            _tray.ExitRequested += () => Shutdown();
            _hotKey.Pressed += () => RunSafely(ShowPanel);
            _input.StateChanged += () =>
            {
                _tray.SetLanguage(KeyboardLayoutPolicy.Label(_input.CurrentLayout)); UpdateTopmost();
            };
            _input.Observe();
            _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
            _poll.Tick += (_, _) => _input.Observe(); _poll.Start();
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
            _panel = new PanelWindow(_settings, _settingsVm, _panelVm, _clipboard);
            _panel.SnippetsRequested += () => RunSafely(() => ShowAuxiliary(() => new SnippetsWindow(_snippetsVm, _clipboard)));
            _panel.SettingsRequested += () => RunSafely(() => ShowAuxiliary(() => new SettingsWindow(_settingsVm)));
            _panel.AboutRequested += () => RunSafely(() => ShowAuxiliary(() => new AboutWindow()));
        }
        UpdateTopmost(); _panel.Show();
        if (_panel.WindowState == WindowState.Minimized) _panel.WindowState = WindowState.Normal;
        _panel.Activate();
    }

    private void ShowAuxiliary<T>(Func<T> create) where T : Window
    {
        if (!_windows.TryGetValue(typeof(T), out var window))
        {
            window = create(); _windows[typeof(T)] = window;
            if (_panel is { IsVisible: true }) window.Owner = _panel;
            window.Closed += (_, _) => _windows.Remove(typeof(T));
        }
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private void UpdateTopmost()
    {
        if (_panel is not null) _panel.Topmost = _settings.AlwaysOnTop && !_input.IsFullScreen;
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
        _panel?.CloseForExit();
        foreach (var window in _windows.Values.ToArray()) window.Close();
        _tray?.Dispose();
        if (_ownsMutex) _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
