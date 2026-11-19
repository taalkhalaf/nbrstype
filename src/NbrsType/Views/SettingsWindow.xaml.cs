namespace NbrsType.Views;

public partial class SettingsWindow : Window
{
    internal SettingsWindow(object viewModel)
    { InitializeComponent(); DataContext = viewModel; WindowAppearance.Apply(this); }
}
