using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Threading;
using NbrsType.Interop;
using Forms = System.Windows.Forms;

namespace NbrsType.Services;

internal sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly DispatcherTimer _leftClick = new(DispatcherPriority.Background);
    private readonly Bitmap _brand;
    private Icon? _currentIcon;
    private string? _label;
    private bool _leftDown;
    public event Action? ToggleRequested, PanelRequested, HideRequested, SettingsRequested, AboutRequested, ExitRequested;
    private readonly Forms.ToolStripMenuItem _keyboardItem;

    public TrayService()
    {
        using (var resource = Application.GetResourceStream(new Uri("/nbrs.Type;component/Assets/brand-32.png", UriKind.Relative)).Stream)
        using (var source = new Bitmap(resource))
            _brand = new Bitmap(source);
        _menu = new Forms.ContextMenuStrip
        {
            RightToLeft = Forms.RightToLeft.Yes, ShowImageMargin = false,
            BackColor = Color.FromArgb(30, 30, 30), ForeColor = Color.FromArgb(244, 244, 244),
            Font = new Font("Segoe UI", 10), Renderer = new DarkMenuRenderer()
        };
        _keyboardItem = Add("لوحة المفاتيح    Ctrl+Alt+K", () => PanelRequested?.Invoke());
        Add("إخفاء اللوحة بالكامل", () => HideRequested?.Invoke());
        Add("الإعدادات", () => SettingsRequested?.Invoke());
        Add("حول التطبيق", () => AboutRequested?.Invoke());
        _menu.Items.Add(new Forms.ToolStripSeparator());
        Add("خروج", () => ExitRequested?.Invoke());
        _icon = new Forms.NotifyIcon { ContextMenuStrip = _menu, Text = "nbrstype" };
        SetLanguage("—");
        _leftClick.Tick += (_, _) => CommitSingleClick();
        // NotifyIcon reports zero clicks on MouseClick/MouseUp in some .NET versions.
        // The button-down event carries the native single/double distinction.
        _icon.MouseDown += (_, e) => MouseDown(e.Button, e.Clicks);
        _icon.MouseUp += (_, e) => MouseUp(e.Button);
        _icon.Visible = true;
    }

    internal void MouseDown(Forms.MouseButtons button, int clicks)
    {
        if (button != Forms.MouseButtons.Left) return;
        _leftDown = clicks == 1;
        if (clicks != 2) return;
        _leftClick.Stop();
        PanelRequested?.Invoke();
    }

    internal void MouseUp(Forms.MouseButtons button)
    {
        if (button != Forms.MouseButtons.Left || !_leftDown) return;
        _leftDown = false;
        CommitSingleClick();
        _leftClick.Interval = TimeSpan.FromMilliseconds(Forms.SystemInformation.DoubleClickTime);
        _leftClick.Start();
    }

    private void CommitSingleClick()
    {
        if (!_leftClick.IsEnabled) return;
        _leftClick.Stop();
        ToggleRequested?.Invoke();
    }

    public void SetShortcut(string shortcut) => _keyboardItem.Text = "لوحة المفاتيح    " + shortcut;

    private Forms.ToolStripMenuItem Add(string text, Action action)
    {
        var item = new Forms.ToolStripMenuItem(text) { Padding = new Forms.Padding(12, 7, 12, 7) };
        item.Click += (_, _) => action(); _menu.Items.Add(item);
        return item;
    }

    public void SetLanguage(string label)
    {
        if (_label == label) return;
        _label = label;
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.Clear(Color.Transparent);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(_brand, new Rectangle(0, 0, 26, 26));
            graphics.FillRectangle(Brushes.Black, 10, 16, 22, 16);
            graphics.FillRectangle(Brushes.White, 11, 17, 20, 14);
            using var font = new Font("Segoe UI", label == "ع" ? 15 : 12, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            graphics.DrawString(label, font, Brushes.Black, new RectangleF(11, 15, 20, 17), format);
        }
        var nativeIcon = bitmap.GetHicon();
        Icon replacement;
        try { using var borrowed = Icon.FromHandle(nativeIcon); replacement = (Icon)borrowed.Clone(); }
        finally { NativeMethods.DestroyIcon(nativeIcon); }
        var previous = _currentIcon;
        _currentIcon = replacement; _icon.Icon = replacement; previous?.Dispose();
        _icon.Text = $"nbrstype | {label} | نقرة للغة، نقرتان للوحة";
    }

    public void Notify(string message)
    {
        _icon.BalloonTipTitle = "nbrstype"; _icon.BalloonTipText = message;
        _icon.BalloonTipIcon = Forms.ToolTipIcon.Info; _icon.ShowBalloonTip(4500);
    }

    public void Dispose()
    {
        _leftClick.Stop(); _icon.Visible = false; _icon.Dispose(); _menu.Dispose(); _currentIcon?.Dispose(); _brand.Dispose();
    }

    private sealed class DarkMenuRenderer : Forms.ToolStripProfessionalRenderer
    {
        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            using var brush = new SolidBrush(Color.FromArgb(65, 65, 65));
            e.Graphics.FillRectangle(brush, new Rectangle(System.Drawing.Point.Empty, e.Item.Size));
        }
    }
}
