using System.ComponentModel;
using System.Windows.Threading;
using NbrsType.Core;
using NbrsType.Services;
using NbrsType.ViewModels;

namespace NbrsType.Views;

public partial class PanelWindow : Window
{
    internal event Action? SnippetsRequested, SettingsRequested, AboutRequested;
    private readonly AppSettings _settings;
    private readonly SettingsViewModel _settingsVm;
    private readonly ClipboardService _clipboard;
    private readonly PanelViewModel _viewModel;
    private readonly DispatcherTimer _boundsTimer;
    private bool _allowClose;

    internal PanelWindow(AppSettings settings, SettingsViewModel settingsVm, PanelViewModel viewModel, ClipboardService clipboard)
    {
        InitializeComponent(); WindowAppearance.Apply(this);
        _settings = settings; _settingsVm = settingsVm; _clipboard = clipboard; _viewModel = viewModel;
        DataContext = viewModel;
        settings.Normalize();
        Width = Math.Min(settings.PanelWidth, SystemParameters.VirtualScreenWidth);
        Height = Math.Min(settings.PanelHeight, SystemParameters.VirtualScreenHeight);
        Left = settings.PanelLeft; Top = settings.PanelTop;
        // Keep the title bar reachable after monitor removal or a resolution change.
        var reachable = System.Windows.Forms.Screen.AllScreens.Any(screen =>
        {
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
            var area = screen.WorkingArea;
            return Left >= area.Left / dpi.DpiScaleX && Left + 80 <= area.Right / dpi.DpiScaleX &&
                   Top >= area.Top / dpi.DpiScaleY && Top + 40 <= area.Bottom / dpi.DpiScaleY;
        });
        if (!reachable) { Left = SystemParameters.WorkArea.Left + 40; Top = SystemParameters.WorkArea.Top + 40; }
        _boundsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _boundsTimer.Tick += (_, _) => { _boundsTimer.Stop(); SaveBounds(); };
        LocationChanged += QueueBoundsSave; SizeChanged += QueueBoundsSave;
        Closing += OnClosing;
        IsVisibleChanged += (_, _) => { if (IsVisible) Dispatcher.BeginInvoke(new Action(() => Editor.Focus())); };
    }

    private void QueueBoundsSave(object? sender, EventArgs args)
    {
        if (!IsLoaded || WindowState != WindowState.Normal) return;
        _boundsTimer.Stop(); _boundsTimer.Start();
    }

    private void SaveBounds()
    {
        if (!IsLoaded) return;
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (bounds.IsEmpty) return;
        _settings.PanelLeft = bounds.Left; _settings.PanelTop = bounds.Top;
        _settings.PanelWidth = bounds.Width; _settings.PanelHeight = bounds.Height;
        if (!_settingsVm.Save()) _viewModel.Status = "تعذر حفظ موضع اللوحة وحجمها.";
    }

    private void OnClosing(object? sender, CancelEventArgs args)
    {
        _boundsTimer.Stop(); SaveBounds();
        if (_allowClose) return;
        args.Cancel = true; Hide();
    }

    private async void Paste_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            var text = await _clipboard.ReadAsync();
            Editor.SelectedText = text; Editor.CaretIndex = Editor.SelectionStart + text.Length;
            Editor.Focus(); _viewModel.Status = text.Length == 0 ? "لا يوجد نص في الحافظة." : "لُصق النص في اللوحة.";
        }
        catch (Exception) { _viewModel.Status = "تعذر قراءة الحافظة. أعد المحاولة."; }
    }

    internal void CloseForExit() { _allowClose = true; Close(); }

    private void Menu_Click(object sender, RoutedEventArgs args)
    {
        if (sender is System.Windows.Controls.Button { ContextMenu: { } menu } button)
        { menu.PlacementTarget = button; menu.IsOpen = true; }
    }
    private void Snippets_Click(object sender, RoutedEventArgs args) => SnippetsRequested?.Invoke();
    private void Settings_Click(object sender, RoutedEventArgs args) => SettingsRequested?.Invoke();
    private void About_Click(object sender, RoutedEventArgs args) => AboutRequested?.Invoke();
}
