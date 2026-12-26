using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NbrsType.Core;
using NbrsType.Interop;

namespace NbrsType.Views;

internal sealed class KeyboardBubble : Window
{
    private readonly AppSettings _settings;
    private readonly Action _save;
    private readonly Action _restore;
    private readonly Action? _openSettings;
    private readonly Action? _hideOnly;
    private readonly Action? _exitApp;
    private nint _handle;
    private Point _press;
    private int _left, _top;
    private bool _dragging;

    internal KeyboardBubble(AppSettings settings, Action save, Action restore,
        Action? openSettings = null, Action? hideOnly = null, Action? exitApp = null)
    {
        _settings = settings;
        _save = save;
        _restore = restore;
        _openSettings = openSettings;
        _hideOnly = hideOnly;
        _exitApp = exitApp;
        Width = Height = 64;
        ShowActivated = ShowInTaskbar = Focusable = false;
        Topmost = true;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var image = new BitmapImage(new Uri("pack://application:,,,/nbrs.Type;component/Assets/brand-64.png"));
        var menu = new ContextMenu { FlowDirection = FlowDirection.RightToLeft };
        var showItem = new MenuItem { Header = "إظهار لوحة المفاتيح" };
        showItem.Click += (_, _) => _restore();
        menu.Items.Add(showItem);
        if (_openSettings is not null)
        {
            var settingsItem = new MenuItem { Header = "الإعدادات" };
            settingsItem.Click += (_, _) => _openSettings();
            menu.Items.Add(settingsItem);
        }
        if (_hideOnly is not null)
        {
            var hideItem = new MenuItem { Header = "إخفاء الأيقونة فقط" };
            hideItem.Click += (_, _) => _hideOnly();
            menu.Items.Add(hideItem);
        }
        if (_exitApp is not null)
        {
            var exitItem = new MenuItem { Header = "خروج" };
            exitItem.Click += (_, _) => _exitApp();
            menu.Items.Add(exitItem);
        }
        Content = new System.Windows.Shapes.Ellipse
        {
            Fill = new ImageBrush(image) { Stretch = Stretch.Uniform },
            Stroke = new SolidColorBrush(Color.FromRgb(153, 153, 153)),
            StrokeThickness = 1,
            Cursor = Cursors.Hand,
            ToolTip = "فتح لوحة المفاتيح • اسحب لتغيير الموضع • زر أيمن للخيارات",
            ContextMenu = menu
        };
        System.Windows.Automation.AutomationProperties.SetName(this, "استعادة لوحة المفاتيح");
        Title = "nbrstype — استعادة لوحة المفاتيح";
        SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(this).Handle;
            NativeMethods.SetWindowLongPtr(_handle, -20, NativeMethods.GetWindowLongPtr(_handle, -20) | 0x08000080);
            HwndSource.FromHwnd(_handle)?.AddHook(WindowMessage);
        };
        MouseLeftButtonDown += BeginMove;
        MouseMove += MoveBubble;
        MouseLeftButtonUp += FinishMove;
    }

    internal void Reveal(nint target)
    {
        if (IsVisible) return;
        new WindowInteropHelper(this).EnsureHandle();
        var fallback = System.Windows.Forms.Screen.FromHandle(target).WorkingArea;
        MoveTo(_settings.BubbleX ?? (fallback.Right - 86), _settings.BubbleY ?? (fallback.Bottom - 86));
        Show();
    }

    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message is NativeMethods.WmMouseActivate or NativeMethods.WmPointerActivate)
        { handled = true; return 3; }
        if (message is 0x007e or 0x001a or 0x02e0)
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsVisible && NativeMethods.GetWindowRect(_handle, out var rect)) MoveTo(rect.Left, rect.Top);
            }));
        return 0;
    }

    private void BeginMove(object sender, MouseButtonEventArgs e)
    {
        if (!NativeMethods.GetWindowRect(_handle, out var bounds)) return;
        _press = PointToScreen(e.GetPosition(this));
        _left = bounds.Left;
        _top = bounds.Top;
        _dragging = false;
        CaptureMouse();
    }

    private void MoveBubble(object sender, MouseEventArgs e)
    {
        if (!IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = PointToScreen(e.GetPosition(this)) - _press;
        if (!_dragging && Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5) return;
        _dragging = true;
        MoveTo(_left + (int)delta.X, _top + (int)delta.Y);
    }

    private void FinishMove(object sender, MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        if (!_dragging) { _restore(); return; }
        if (!NativeMethods.GetWindowRect(_handle, out var bounds)) return;
        _settings.BubbleX = bounds.Left;
        _settings.BubbleY = bounds.Top;
        _save();
    }

    internal static System.Drawing.Point Clamp(System.Drawing.Rectangle area, int x, int y, int width, int height) =>
        new(Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width)),
            Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height)));

    private void MoveTo(int x, int y)
    {
        if (!NativeMethods.GetWindowRect(_handle, out var bounds)) return;
        var width = Math.Max(1, bounds.Right - bounds.Left);
        var height = Math.Max(1, bounds.Bottom - bounds.Top);
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(x + width / 2, y + height / 2)).Bounds;
        var position = Clamp(area, x, y, width, height);
        NativeMethods.SetWindowPos(_handle, -1, position.X, position.Y, 0, 0, 0x0011);
    }
}
