using System.Windows.Controls;
using NbrsType.Core;
using NbrsType.ViewModels;

namespace NbrsType.Views;

public partial class SnippetsEditor : UserControl
{
    public SnippetsEditor() => InitializeComponent();
    private async void CopyItem_Click(object sender, RoutedEventArgs args)
    {
        if (DataContext is SnippetsViewModel editor && sender is Button { DataContext: Snippet item })
            await editor.CopyItemAsync(item);
    }
}
