using NbrsType.ViewModels;

namespace NbrsType.Views;

internal enum SettingsSection { General, Language, Keyboard, Snippets, Clipboard, BrowserIntegration, About }

public partial class SettingsWindow : Window
{
    private readonly ClipboardHistoryView _clipboard;

    internal SettingsWindow(SettingsViewModel viewModel, SnippetsViewModel snippets, Action openNativeHistory)
    {
        InitializeComponent();
        DataContext = viewModel;
        PhraseEditor.DataContext = snippets;
        _clipboard = new ClipboardHistoryView(openNativeHistory);
        ClipboardTab.Content = _clipboard;
        PhraseEditor.Unloaded += (_, _) => snippets.CommitPendingEdit();
        Closing += (_, _) => snippets.CommitPendingEdit();
        WindowAppearance.Apply(this);
    }

    internal SettingsSection CurrentSection => (SettingsSection)Sections.SelectedIndex;
    internal void Navigate(SettingsSection section) => Sections.SelectedIndex = (int)section;
    internal Task PreviewHistoryAsync() => _clipboard.ReadHistoryAsync();
}
