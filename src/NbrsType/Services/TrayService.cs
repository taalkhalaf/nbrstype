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
    private Icon? _currentIcon;
    private string? _label;
    public event Action? ToggleRequested, PanelRequested, SettingsRequested, AboutRequested, ExitRequested;
    private readonly Forms.ToolStripMenuItem _keyboardItem;

    public TrayService()
    {
        _menu = new Forms.ContextMenuStrip
        {
            RightToLeft = Forms.RightToLeft.Yes, ShowImageMargin = false,
            BackColor = Color.FromArgb(28, 35, 48), ForeColor = Color.FromArgb(241, 245, 250),
            Font = new Font("Segoe UI", 10), Renderer = new DarkMenuRenderer()
        };
        _keyboardItem = Add("لوحة المفاتيح    Ctrl+Alt+K", () => PanelRequested?.Invoke());
        Add("الإعدادات", () => SettingsRequested?.Invoke());
        Add("حول التطبيق", () => AboutRequested?.Invoke());
        _menu.Items.Add(new Forms.ToolStripSeparator());
        Add("خروج", () => ExitRequested?.Invoke());
        _icon = new Forms.NotifyIcon { ContextMenuStrip = _menu, Text = "nbrstype" };
        SetLanguage("—");
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) ToggleRequested?.Invoke(); };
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
            using var background = new SolidBrush(Color.FromArgb(27, 72, 73));
            graphics.FillEllipse(background, 0, 0, 31, 31);
            using var font = new Font("Segoe UI", label == "ع" ? 24 : 13, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            using var foreground = new SolidBrush(Color.FromArgb(170, 249, 226));
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            graphics.DrawString(label, font, foreground, new RectangleF(0, -1, 32, 32), format);
        }
        var nativeIcon = bitmap.GetHicon();
        Icon replacement;
        try { using var borrowed = Icon.FromHandle(nativeIcon); replacement = (Icon)borrowed.Clone(); }
        finally { NativeMethods.DestroyIcon(nativeIcon); }
        var previous = _currentIcon;
        _currentIcon = replacement; _icon.Icon = replacement; previous?.Dispose();
        _icon.Text = $"nbrstype | {label} | اضغط لتبديل اللغة";
    }

    public void Notify(string message)
    {
        _icon.BalloonTipTitle = "nbrstype"; _icon.BalloonTipText = message;
        _icon.BalloonTipIcon = Forms.ToolTipIcon.Info; _icon.ShowBalloonTip(4500);
    }

    public void Dispose()
    {
        _icon.Visible = false; _icon.Dispose(); _menu.Dispose(); _currentIcon?.Dispose();
    }

    private sealed class DarkMenuRenderer : Forms.ToolStripProfessionalRenderer
    {
        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            using var brush = new SolidBrush(Color.FromArgb(48, 71, 88));
            e.Graphics.FillRectangle(brush, new Rectangle(System.Drawing.Point.Empty, e.Item.Size));
        }
    }
}
