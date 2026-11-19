using System.Windows.Controls;
using NbrsType.Core;
using NbrsType.Services;
using NbrsType.ViewModels;

namespace NbrsType.Views;

public partial class SnippetsWindow : Window
{
    private readonly SnippetsViewModel _viewModel;
    private readonly ClipboardService _clipboard;
    internal SnippetsWindow(SnippetsViewModel viewModel, ClipboardService clipboard)
    {
        InitializeComponent(); _viewModel = viewModel; _clipboard = clipboard;
        DataContext = viewModel; WindowAppearance.Apply(this);
    }
    private async void CopyItem_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: Snippet item })
            await _viewModel.CopyItemAsync(item, _clipboard);
    }
}
