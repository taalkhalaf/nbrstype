using System.Windows.Controls;
using Windows.ApplicationModel.DataTransfer;
using NbrsType.Services;
using History = Windows.ApplicationModel.DataTransfer.Clipboard;

namespace NbrsType.Views;

internal sealed class ClipboardHistoryWindow : Window
{
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
    private readonly ListBox _items = new();
    private bool _closed;

    internal ClipboardHistoryWindow(Action openNative)
    {
        Title = "nbrstype — سجل حافظة Windows";
        Width = 500;
        Height = 480;
        MinWidth = 360;
        MinHeight = 290;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Style = (Style)FindResource(typeof(Window));
        WindowAppearance.Apply(this);
        var root = new DockPanel { Margin = new Thickness(20), FlowDirection = FlowDirection.RightToLeft };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var native = new Button { Content = "فتح واجهة Windows الأصلية" };
        var settings = new Button { Content = "إعدادات Windows", Margin = new Thickness(8, 0, 0, 0) };
        native.Click += (_, _) => { Close(); openNative(); };
        settings.Click += (_, _) =>
        {
            if (!WindowsSettings.TryOpen("ms-settings:clipboard"))
                _status.Text = "افتح الإعدادات ← النظام ← الحافظة.";
        };
        footer.Children.Add(native);
        footer.Children.Add(settings);
        DockPanel.SetDock(_status, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(_status);
        root.Children.Add(footer);
        root.Children.Add(_items);
        Content = root;
        _status.Text = "جارٍ قراءة سجل Windows…";
        Closed += (_, _) => { _closed = true; _items.Items.Clear(); };
        ContentRendered += async (_, _) => await ReadHistoryAsync();
    }

    private async Task ReadHistoryAsync()
    {
        try
        {
            if (!History.IsHistoryEnabled())
            {
                _status.Text = "سجل الحافظة معطّل في Windows. يمكنك تفعيله من إعدادات Windows.";
                return;
            }
            var result = await History.GetHistoryItemsAsync();
            if (_closed) return;
            if (result.Status != ClipboardHistoryItemsResultStatus.Success)
            {
                _status.Text = "لم يسمح Windows بقراءة السجل هنا. افتح واجهة Windows الأصلية.";
                return;
            }
            foreach (var item in result.Items)
            {
                var preview = "عنصر غير نصي • افتحه من واجهة Windows الأصلية";
                if (item.Content.Contains(StandardDataFormats.Text))
                {
                    try
                    {
                        var value = await item.Content.GetTextAsync();
                        preview = value.Length <= 160 ? value : value[..160] + "…";
                    }
                    catch (Exception) { preview = "تعذرت معاينة هذا العنصر"; }
                }
                if (_closed) return;
                _items.Items.Add(new TextBlock { Text = preview, TextWrapping = TextWrapping.Wrap, MaxHeight = 70 });
            }
            _status.Text = _items.Items.Count == 0 ? "سجل حافظة Windows فارغ." : "معاينة سجل Windows. استخدم واجهة Windows الأصلية للصق عنصر منه.";
        }
        catch (Exception)
        {
            if (!_closed) _status.Text = "تعذرت قراءة سجل حافظة Windows. جرّب الواجهة الأصلية.";
        }
    }
}
