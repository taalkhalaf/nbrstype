using System.Windows.Controls;
using Windows.ApplicationModel.DataTransfer;
using NbrsType.Services;
using History = Windows.ApplicationModel.DataTransfer.Clipboard;

namespace NbrsType.Views;

internal sealed class ClipboardHistoryView : UserControl
{
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
    private readonly ListBox _items = new();
    private int _readVersion;

    internal ClipboardHistoryView(Action openNative)
    {
        var root = new DockPanel { Margin = new Thickness(22) };
        var heading = new StackPanel();
        heading.Children.Add(new TextBlock { Text = "سجل حافظة Windows", FontSize = 23,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        var instructions = new TextBlock { Text = "يعرض هذا القسم معاينة من سجل Windows. لاختيار عنصر ولصقه في حقل الكتابة استخدم الواجهة الأصلية. إعدادات Windows تتحكم في تفعيل السجل.", Margin = new Thickness(0, 0, 0, 12) };
        instructions.SetResourceReference(StyleProperty, "MutedText");
        heading.Children.Add(instructions);
        var footer = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        var preview = new Button { Content = "معاينة السجل" };
        var native = new Button { Content = "فتح واجهة Windows الأصلية" };
        var settings = new Button { Content = "إعدادات Windows", Margin = new Thickness(8, 0, 0, 0) };
        preview.Click += async (_, _) => await ReadHistoryAsync();
        native.Click += (_, _) => openNative();
        settings.Click += (_, _) =>
        {
            if (!WindowsSettings.TryOpen("ms-settings:clipboard"))
                _status.Text = "افتح الإعدادات ← النظام ← الحافظة.";
        };
        footer.Children.Add(preview);
        footer.Children.Add(native);
        footer.Children.Add(settings);
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(_status, Dock.Top);
        DockPanel.SetDock(footer, Dock.Top);
        root.Children.Add(heading);
        root.Children.Add(footer);
        root.Children.Add(_status);
        root.Children.Add(_items);
        Content = root;
        Unloaded += (_, _) =>
        {
            _readVersion++; _items.Items.Clear(); _status.Text = "";
        };
    }

    internal async Task ReadHistoryAsync()
    {
        var version = ++_readVersion;
        _items.Items.Clear();
        _status.Text = "جارٍ قراءة سجل Windows…";
        try
        {
            if (!History.IsHistoryEnabled())
            {
                _status.Text = "سجل الحافظة معطّل في Windows. يمكنك تفعيله من إعدادات Windows.";
                return;
            }
            var result = await History.GetHistoryItemsAsync();
            if (version != _readVersion) return;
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
                if (version != _readVersion) return;
                _items.Items.Add(new TextBlock { Text = preview, TextWrapping = TextWrapping.Wrap, MaxHeight = 70 });
            }
            _status.Text = _items.Items.Count == 0 ? "سجل حافظة Windows فارغ." : "معاينة سجل Windows. استخدم واجهة Windows الأصلية للصق عنصر منه.";
        }
        catch (Exception)
        {
            if (version == _readVersion) _status.Text = "تعذرت قراءة سجل حافظة Windows. جرّب الواجهة الأصلية.";
        }
    }
}
