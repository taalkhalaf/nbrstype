using System.Collections.ObjectModel;
using NbrsType.Core;
using NbrsType.Services;

namespace NbrsType.ViewModels;

internal sealed class PanelViewModel : ObservableObject
{
    private readonly InputLanguageService _input;
    private readonly TextInputService _textInput;
    private readonly SettingsViewModel _settings;
    private bool _shift, _symbols, _showSnippets;
    private string _status = "انقر حقل الكتابة في تطبيقك، ثم اضغط مفاتيح اللوحة.";
    public event Action? KeysChanged;
    public string Status { get => _status; set => Set(ref _status, value); }
    public string LanguageLabel => KeyboardLayoutPolicy.Label(_input.CurrentLayout);
    public string ModeLabel => _settings.KeyboardFloating ? "تثبيت أسفل الشاشة" : "وضع عائم";
    public string SymbolsLabel => _symbols ? "ABC / أبج" : "?123";
    public bool ShowSnippets { get => _showSnippets; private set => Set(ref _showSnippets, value); }
    public ObservableCollection<Snippet> Snippets { get; }
    public IReadOnlyList<KeyboardRow> Rows => KeyboardLayout.Create(KeyboardLayoutPolicy.LanguageOf(_input.CurrentLayout), _shift, _symbols);
    public RelayCommand SymbolsCommand { get; }
    public RelayCommand SnippetsCommand { get; }
    public RelayCommand FloatingCommand { get; }
    public AsyncCommand ToggleCommand { get; }
    internal SnippetPasteService Paste { get; }
    public bool ClipboardRestoreAvailable => Paste.HasLease;
    public RelayCommand RestoreClipboardCommand { get; }
    internal void AttachWindow(nint window) => _textInput.KeyboardWindow = window;

    public PanelViewModel(InputLanguageService input, TextInputService textInput, SettingsViewModel settings,
        ObservableCollection<Snippet> snippets)
    {
        _input = input; _textInput = textInput; _settings = settings; Snippets = snippets;
        Paste = new(input, textInput);
        Paste.LeaseChanged += () => Changed(nameof(ClipboardRestoreAvailable));
        RestoreClipboardCommand = new(() =>
        {
            Status = Paste.RestorePrevious() ? "انتهت عملية استعادة الحافظة." : "تعذرت استعادة كل تنسيقات الحافظة.";
        });
        SymbolsCommand = new(() => { _symbols = !_symbols; _shift = false; RefreshKeys(); });
        SnippetsCommand = new(() => ShowSnippets = !ShowSnippets);
        FloatingCommand = new(() => settings.KeyboardFloating = !settings.KeyboardFloating);
        ToggleCommand = new(async () =>
        {
            var result = await input.ToggleAsync(); Status = result.Message;
            if (result.Success) { _symbols = false; _shift = false; RefreshKeys(); }
        }, _ => Status = "تعذر تبديل اللغة.");
        input.StateChanged += () => { Changed(nameof(LanguageLabel)); RefreshKeys(); };
        settings.SettingsChanged += () => { Changed(nameof(ModeLabel)); KeysChanged?.Invoke(); };
    }

    public async Task PressAsync(KeyboardKey key)
    {
        if (key.Action == KeyAction.Shift) { _shift = !_shift; RefreshKeys(); return; }
        var result = key.Action switch
        {
            KeyAction.Backspace => await _textInput.SendKeyAsync(8),
            KeyAction.Enter => await _textInput.SendKeyAsync(13),
            _ => await _textInput.SendTextAsync(key.Text)
        };
        Status = result.Message;
        if (result.Success && _shift && key.Action == KeyAction.Text) { _shift = false; RefreshKeys(); }
    }

    public async Task InsertSnippetAsync(Snippet snippet)
    {
        Status = "جارٍ إدراج العبارة في الحقل المحدد…";
        var result = await Paste.PasteAsync(snippet.Content);
        Status = result.Message;
        if (result.Success) ShowSnippets = false;
    }

    private void RefreshKeys() { Changed(nameof(Rows)); Changed(nameof(SymbolsLabel)); KeysChanged?.Invoke(); }
}
