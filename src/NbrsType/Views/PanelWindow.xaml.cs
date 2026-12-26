using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using NbrsType.Core;
using NbrsType.Interop;
using NbrsType.Services;
using NbrsType.ViewModels;

namespace NbrsType.Views;

public partial class PanelWindow : Window
{
    internal event Action? SnippetsRequested, SettingsRequested, ClipboardRequested, ExitRequested;
    private readonly AppSettings _settings;
    private readonly SettingsViewModel _settingsVm;
    private readonly PanelViewModel _viewModel;
    private readonly InputLanguageService _input;
    private readonly DispatcherTimer _boundsTimer;
    private readonly DispatcherTimer _repeatTimer;
    private KeyboardKey? _repeatKey;
    private Button? _repeatButton;
    private Button? _suppressedRepeatClick;
    private HwndSource? _source;
    private bool _allowClose, _requestedVisible, _applyingPlacement, _wasFloating, _restoreFloatingBounds = true;
    private double _lastScale;
    private KeyboardBubble? _bubble;
    private bool _minimizedToBubble;

    internal PanelWindow(AppSettings settings, SettingsViewModel settingsVm, PanelViewModel viewModel, InputLanguageService input)
    {
        InitializeComponent(); WindowAppearance.Apply(this);
        _settings = settings; _settingsVm = settingsVm; _viewModel = viewModel; _input = input;
        DataContext = viewModel; settings.Normalize(); _wasFloating = settings.KeyboardFloating; _lastScale = settings.KeyboardScale;
        _boundsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _boundsTimer.Tick += (_, _) => { _boundsTimer.Stop(); SaveFloatingBounds(); };
        _repeatTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
        _repeatTimer.Tick += RepeatTimer_Tick;
        var spaceKey = new KeyboardKey("space", "Space", " ");
        SpaceButton.Tag = spaceKey;
        AttachRepeatHandlers(SpaceButton, spaceKey);
        SourceInitialized += InitializeNativeWindow;
        LocationChanged += QueueBoundsSave; SizeChanged += QueueBoundsSave;
        Closing += OnClosing;
        _viewModel.KeysChanged += RenderKeys;
        _settingsVm.SettingsChanged += SettingsChanged;
        RenderKeys();
    }

    private void InitializeNativeWindow(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        _viewModel.AttachWindow(hwnd);
        NativeMethods.SetWindowLongPtr(hwnd, -20, NativeMethods.GetWindowLongPtr(hwnd, -20) | 0x08000000);
        _source = HwndSource.FromHwnd(hwnd); _source?.AddHook(WndProc);
        ApplyPlacement();
    }

    private nint WndProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0006 && ((long)wParam & 0xffff) != 0 && lParam != 0)
            _input.RememberExternalWindow(lParam);
        if (message is NativeMethods.WmMouseActivate or NativeMethods.WmPointerActivate)
        { handled = true; return 3; } // MA_NOACTIVATE / PA_NOACTIVATE: deliver click without activating.
        if (message is 0x007e or 0x001a or 0x02e0)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ApplyPlacement));
        return 0;
    }

    internal void ShowKeyboard()
        => RevealKeyboard(true);

    internal void ShowKeyboardForBrowser()
        => RevealKeyboard(false);

    private void RevealKeyboard(bool observe)
    {
        _minimizedToBubble = false;
        _bubble?.Hide();
        _requestedVisible = true;
        if (observe) _input.Observe();
        RefreshEnvironment();
    }

    internal void HideKeyboard()
    {
        _requestedVisible = false;
        _minimizedToBubble = false;
        _bubble?.Hide();
        _boundsTimer.Stop();
        if (IsVisible) SaveFloatingBounds();
        Hide();
    }

    internal void MinimizeToBubble()
    {
        _boundsTimer.Stop();
        if (IsVisible) SaveFloatingBounds();
        _requestedVisible = true;
        _minimizedToBubble = true;
        Hide();
        RefreshEnvironment();
    }

    internal bool BubbleVisible => _bubble?.IsVisible == true;
    internal void RefreshEnvironment()
    {
        if (_input.IsFullScreen)
        {
            Topmost = false;
            _bubble?.Hide();
            if (IsVisible) { SaveFloatingBounds(); Hide(); }
            return;
        }
        if (_requestedVisible && _minimizedToBubble)
        {
            _bubble ??= new KeyboardBubble(
                _settings,
                () => _settingsVm.Save(),
                ShowKeyboard,
                () => SettingsRequested?.Invoke(),
                HideKeyboard,
                () => ExitRequested?.Invoke());
            _bubble.Reveal(_input.LastTarget?.Window ?? 0);
            return;
        }
        Topmost = _settings.KeepKeyboardVisible;
        if (_requestedVisible && !IsVisible) { ApplyPlacement(); Show(); ApplyPlacement(); }
        if (_requestedVisible && !_settings.KeyboardFloating) ApplyPlacement();
    }

    private void SettingsChanged()
    {
        if (_wasFloating && !_settings.KeyboardFloating) SaveFloatingBounds(true);
        if (!_wasFloating && _settings.KeyboardFloating) _restoreFloatingBounds = true;
        if (_settings.KeyboardFloating && IsVisible && Math.Abs(_lastScale - _settings.KeyboardScale) > 0.001)
        {
            var ratio = _settings.KeyboardScale / _lastScale;
            Width = Math.Max(MinWidth, ActualWidth * ratio); Height = Math.Max(MinHeight, ActualHeight * ratio);
        }
        _lastScale = _settings.KeyboardScale;
        _wasFloating = _settings.KeyboardFloating;
        ApplyPlacement(); RenderKeys(); RefreshEnvironment();
    }

    private void ApplyPlacement()
    {
        if (_applyingPlacement) return;
        _applyingPlacement = true;
        try
        {
            ResizeMode = _settings.KeyboardFloating ? ResizeMode.CanResizeWithGrip : ResizeMode.NoResize;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (_settings.KeyboardFloating)
            {
                if (!IsVisible || _restoreFloatingBounds)
                {
                    Width = Math.Max(MinWidth, _settings.PanelWidth);
                    Height = Math.Max(MinHeight, _settings.PanelHeight);
                    Left = _settings.PanelLeft; Top = _settings.PanelTop;
                    var work = SystemParameters.WorkArea;
                    if (!System.Windows.Forms.Screen.AllScreens.Any(s =>
                        s.WorkingArea.Contains((int)Left, (int)Top))) { Left = work.Left + 40; Top = work.Top + 40; }
                    _restoreFloatingBounds = false;
                }
                return;
            }
            if (hwnd == 0) return;
            var monitor = NativeMethods.MonitorFromWindow(_input.LastTarget?.Window ?? hwnd, 2);
            var info = new NativeMethods.MonitorInfo { Size = Marshal.SizeOf<NativeMethods.MonitorInfo>() };
            if (!NativeMethods.GetMonitorInfo(monitor, ref info)) return;
            var scale = Math.Max(96u, NativeMethods.GetDpiForWindow(hwnd)) / 96d;
            var area = info.Work;
            var width = (int)Math.Min(area.Right - area.Left, Math.Min((area.Right - area.Left) * 0.96, 1200 * scale));
            var height = (int)Math.Min(area.Bottom - area.Top, Math.Max(MinHeight * scale,
                Math.Min((area.Bottom - area.Top) * 0.48, 370 * _settings.KeyboardScale * scale)));
            var x = area.Left + ((area.Right - area.Left) - width) / 2;
            var y = area.Bottom - height;
            if (!NativeMethods.GetWindowRect(hwnd, out var current) || current.Left != x || current.Top != y ||
                current.Right - current.Left != width || current.Bottom - current.Top != height)
                NativeMethods.SetWindowPos(hwnd, 0, x, y, width, height, 0x0010 | 0x0004);
        }
        finally { _applyingPlacement = false; }
    }

    private void RenderKeys()
    {
        RenderRow(NumbersHost, KeyboardLayout.Numbers);
        NumbersHost.Visibility = _settings.ShowNumberRow ? Visibility.Visible : Visibility.Collapsed;
        NumbersHeight.Height = _settings.ShowNumberRow ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        RowsHost.Children.Clear(); RowsHost.RowDefinitions.Clear();
        var rows = _viewModel.Rows;
        var hasIsoEnter = rows.Count == 3 &&
            rows[1].Keys.Any(k => k.Id == "enter") &&
            rows[2].Keys.Any(k => k.Id == "spacer-enter");
        if (hasIsoEnter)
        {
            for (var r = 0; r < 3; r++) RowsHost.RowDefinitions.Add(new RowDefinition());
            var row0 = new Grid();
            Grid.SetRow(row0, 0);
            RenderRow(row0, rows[0].Keys);
            RowsHost.Children.Add(row0);
            RenderControlNavRows(rows[1].Keys, rows[2].Keys);
            return;
        }
        foreach (var row in rows)
        {
            var grid = new Grid(); Grid.SetRow(grid, RowsHost.RowDefinitions.Count);
            RowsHost.RowDefinitions.Add(new RowDefinition()); RenderRow(grid, row.Keys); RowsHost.Children.Add(grid);
        }
    }

    private void RenderControlNavRows(IReadOnlyList<KeyboardKey> row1, IReadOnlyList<KeyboardKey> row2)
    {
        var navGrid = new Grid();
        Grid.SetRow(navGrid, 1);
        Grid.SetRowSpan(navGrid, 2);
        navGrid.RowDefinitions.Add(new RowDefinition());
        navGrid.RowDefinitions.Add(new RowDefinition());
        for (var c = 0; c < 8; c++)
            navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });

        KeyboardKey? enterKey = null;
        var col = 0;
        foreach (var key in row1)
        {
            if (key.Id == "enter") { enterKey = key; break; }
            var btn = CreateKeyButton(key);
            Grid.SetRow(btn, 0);
            Grid.SetColumn(btn, col++);
            navGrid.Children.Add(btn);
        }

        col = 0;
        foreach (var key in row2)
        {
            if (key.Id == "spacer-enter") { col++; continue; }
            var btn = CreateKeyButton(key);
            Grid.SetRow(btn, 1);
            Grid.SetColumn(btn, col++);
            navGrid.Children.Add(btn);
        }

        if (enterKey is not null)
        {
            var enterBtn = new Button { Content = enterKey.Label, Tag = enterKey, Style = (Style)FindResource("IsoEnterKey") };
            AutomationProperties.SetName(enterBtn, enterKey.Action.ToString());
            AutomationProperties.SetAutomationId(enterBtn, enterKey.Id);
            enterBtn.Click += Key_Click;
            Grid.SetRow(enterBtn, 0);
            Grid.SetRowSpan(enterBtn, 2);
            Grid.SetColumn(enterBtn, 6);
            Grid.SetColumnSpan(enterBtn, 2);
            navGrid.Children.Add(enterBtn);
        }

        RowsHost.Children.Add(navGrid);
    }

    private Button CreateKeyButton(KeyboardKey key)
    {
        var styleName = key.IsActive ? "ActiveKey" : "Key";
        var button = new Button { Content = key.Label, Tag = key, Style = (Style)FindResource(styleName) };
        if (key.Action != KeyAction.Text && key.Action is not (
            KeyAction.Backspace or KeyAction.Enter or
            KeyAction.ArrowUp or KeyAction.ArrowDown or KeyAction.ArrowLeft or KeyAction.ArrowRight))
            button.FontSize = 15;
        AutomationProperties.SetName(button, key.Action == KeyAction.Text ? key.Label : key.Action.ToString());
        AutomationProperties.SetAutomationId(button, key.Id);
        button.Click += Key_Click;
        if (IsRepeatable(key)) AttachRepeatHandlers(button, key);
        return button;
    }

    private void RenderRow(Grid grid, IReadOnlyList<KeyboardKey> keys)
    {
        grid.Children.Clear(); grid.ColumnDefinitions.Clear();
        foreach (var key in keys)
        {
            if (key.Id.StartsWith("spacer-", StringComparison.Ordinal))
            {
                var spacer = new Border();
                Grid.SetColumn(spacer, grid.ColumnDefinitions.Count);
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(key.Units, GridUnitType.Star) });
                grid.Children.Add(spacer);
                continue;
            }
            var button = CreateKeyButton(key);
            Grid.SetColumn(button, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(key.Units, GridUnitType.Star) });
            grid.Children.Add(button);
        }
    }

    private static bool IsRepeatable(KeyboardKey key) =>
        key.Id == "space" || key.Action is KeyAction.Backspace or KeyAction.Delete or
            KeyAction.ArrowUp or KeyAction.ArrowDown or KeyAction.ArrowLeft or KeyAction.ArrowRight or
            KeyAction.PageUp or KeyAction.PageDown;

    private void AttachRepeatHandlers(Button button, KeyboardKey key)
    {
        button.PreviewMouseLeftButtonDown += (_, _) => StartRepeat(button, key);
        button.PreviewMouseLeftButtonUp += (_, _) => StopRepeat();
        button.MouseLeave += (_, _) => StopRepeat();
    }

    private void StartRepeat(Button button, KeyboardKey key)
    {
        _repeatTimer.Stop();
        _repeatButton = button;
        _repeatKey = key;
        _suppressedRepeatClick = null;
        _repeatTimer.Interval = TimeSpan.FromMilliseconds(420);
        _repeatTimer.Start();
    }

    private void StopRepeat()
    {
        _repeatTimer.Stop();
        _repeatKey = null;
        _repeatButton = null;
    }

    private async void RepeatTimer_Tick(object? sender, EventArgs e)
    {
        if (_repeatKey is null || _repeatButton is null) { StopRepeat(); return; }
        _suppressedRepeatClick = _repeatButton;
        _repeatTimer.Interval = TimeSpan.FromMilliseconds(75);
        await PressSafelyAsync(_repeatKey);
    }

    private async void Key_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && ReferenceEquals(_suppressedRepeatClick, button))
        { _suppressedRepeatClick = null; return; }
        if (sender is Button { Tag: KeyboardKey key }) await PressSafelyAsync(key);
    }
    private async Task PressSafelyAsync(KeyboardKey key)
    { try { await _viewModel.PressAsync(key); } catch (Exception) { _viewModel.Status = "تعذر إرسال المفتاح؛ أعد تحديد حقل الكتابة."; } }
    private async void Space_Click(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(_suppressedRepeatClick, SpaceButton)) { _suppressedRepeatClick = null; return; }
        await PressSafelyAsync(new("space", "Space", " "));
    }
    private async void InsertSnippet_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Snippet snippet }) return;
        try { await _viewModel.InsertSnippetAsync(snippet); }
        catch (Exception) { _viewModel.Status = "تعذر إدراج العبارة؛ أعد تحديد حقل الكتابة."; }
    }
    private void DragHeader_MouseDown(object sender, MouseButtonEventArgs e)
    { if (_settings.KeyboardFloating && e.LeftButton == MouseButtonState.Pressed) DragMove(); }
    private void Hide_Click(object sender, RoutedEventArgs e) => MinimizeToBubble();
    private void Clipboard_Click(object sender, RoutedEventArgs e) => ClipboardRequested?.Invoke();
    private void Settings_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();
    private void ManageSnippets_Click(object sender, RoutedEventArgs e) => SnippetsRequested?.Invoke();
    private void QueueBoundsSave(object? sender, EventArgs e)
    { if (!IsLoaded || _applyingPlacement || !_settings.KeyboardFloating) return; _boundsTimer.Stop(); _boundsTimer.Start(); }

    private void SaveFloatingBounds(bool force = false)
    {
        if (!IsLoaded || (!_settings.KeyboardFloating && !force) || WindowState != WindowState.Normal) return;
        _settings.PanelLeft = Left; _settings.PanelTop = Top; _settings.PanelWidth = ActualWidth; _settings.PanelHeight = ActualHeight;
        if (!_settingsVm.Save()) _viewModel.Status = "تعذر حفظ موضع اللوحة وحجمها.";
    }
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_allowClose) { e.Cancel = true; HideKeyboard(); return; }
        _boundsTimer.Stop(); _repeatTimer.Stop(); SaveFloatingBounds(); _source?.RemoveHook(WndProc);
        _bubble?.Close();
        _viewModel.KeysChanged -= RenderKeys; _settingsVm.SettingsChanged -= SettingsChanged;
    }
    internal void CloseForExit() { _allowClose = true; Close(); }
}
