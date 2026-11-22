using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using NbrsType.Interop;
using Forms = System.Windows.Forms;

namespace NbrsType.Services;

internal sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.Timer _leftClick = new() { Interval = Forms.SystemInformation.DoubleClickTime };
    private Icon? _currentIcon;
    private string? _label;
    public event Action? ToggleRequested, PanelRequested, HideRequested, SettingsRequested, AboutRequested, ExitRequested;
    private readonly Forms.ToolStripMenuItem _keyboardItem;

    public TrayService()
    {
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
        _leftClick.Tick += (_, _) => { _leftClick.Stop(); ToggleRequested?.Invoke(); };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button != Forms.MouseButtons.Left || e.Clicks != 1) return;
            if (_leftClick.Enabled) ToggleRequested?.Invoke();
            _leftClick.Stop();
            _leftClick.Interval = Forms.SystemInformation.DoubleClickTime;
            _leftClick.Start();
        };
        // NotifyIcon suppresses MouseClick for the second release of a native double click.
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button != Forms.MouseButtons.Left) return;
            _leftClick.Stop();
            PanelRequested?.Invoke();
        };
        _menu.Opening += (_, _) => _leftClick.Stop();
        _icon.Visible = true;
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
            using var background = new SolidBrush(Color.FromArgb(40, 40, 40));
            graphics.FillEllipse(background, 0, 0, 31, 31);
            using var font = new Font("Segoe UI", label == "ع" ? 24 : 13, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            using var foreground = new SolidBrush(Color.FromArgb(238, 238, 238));
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            graphics.DrawString(label, font, foreground, new RectangleF(0, -1, 32, 32), format);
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
        _leftClick.Dispose(); _icon.Visible = false; _icon.Dispose(); _menu.Dispose(); _currentIcon?.Dispose();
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
