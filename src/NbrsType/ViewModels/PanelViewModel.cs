using System.Collections.ObjectModel;
using NbrsType.Core;
using NbrsType.BrowserIntegration;
using NbrsType.Services;

namespace NbrsType.ViewModels;

internal sealed class PanelViewModel : ObservableObject
{
    private readonly InputLanguageService _input;
    private readonly TextInputService _textInput;
    private readonly SettingsViewModel _settings;
    private readonly BrowserSessionHub _browser;
    private KeyboardMode _mode = KeyboardMode.Letters;
    private bool _shift, _ctrl, _alt, _win, _showSnippets;
    private string _status = "انقر حقل الكتابة في تطبيقك، ثم اضغط مفاتيح اللوحة.";
    public event Action? KeysChanged;
    public string Status { get => _status; set => Set(ref _status, value); }
    public string LanguageLabel => KeyboardLayoutPolicy.Label(_input.CurrentLayout);
    public string ModeLabel => _settings.KeyboardFloating ? "تثبيت أسفل الشاشة" : "وضع عائم";
    public string SymbolsLabel => _mode == KeyboardMode.Symbols ? "ABC / أبج" : "?123";
    public string ControlLabel => _mode == KeyboardMode.Control ? "ABC / أبج" : "أسهم · تحكم";
    public bool ShowSnippets { get => _showSnippets; private set => Set(ref _showSnippets, value); }
    public ObservableCollection<Snippet> Snippets { get; }
    public IReadOnlyList<KeyboardRow> Rows =>
        KeyboardLayout.Create(KeyboardLayoutPolicy.LanguageOf(_input.CurrentLayout), _shift, _mode, _ctrl, _alt, _win);
    public RelayCommand SymbolsCommand { get; }
    public RelayCommand ControlCommand { get; }
    public RelayCommand SnippetsCommand { get; }
    public RelayCommand FloatingCommand { get; }
    public AsyncCommand ToggleCommand { get; }
    internal SnippetPasteService Paste { get; }
    public bool ClipboardRestoreAvailable => Paste.HasLease;
    public RelayCommand RestoreClipboardCommand { get; }
    internal void AttachWindow(nint window) => _textInput.KeyboardWindow = window;

    public PanelViewModel(InputLanguageService input, TextInputService textInput, SettingsViewModel settings,
        ObservableCollection<Snippet> snippets, BrowserSessionHub? browser = null)
    {
        _input = input; _textInput = textInput; _settings = settings; Snippets = snippets;
        _browser = browser ?? new BrowserSessionHub();
        Paste = new(input, textInput);
        Paste.LeaseChanged += () => Changed(nameof(ClipboardRestoreAvailable));
        RestoreClipboardCommand = new(() =>
        {
            Status = Paste.RestorePrevious() ? "انتهت عملية استعادة الحافظة." : "تعذرت استعادة كل تنسيقات الحافظة.";
        });
        SymbolsCommand = new(() =>
        {
            _mode = _mode == KeyboardMode.Symbols ? KeyboardMode.Letters : KeyboardMode.Symbols;
            _shift = false;
            RefreshKeys();
        });
        ControlCommand = new(() =>
        {
            _mode = _mode == KeyboardMode.Control ? KeyboardMode.Letters : KeyboardMode.Control;
            RefreshKeys();
        });
        SnippetsCommand = new(() => ShowSnippets = !ShowSnippets);
        FloatingCommand = new(() => settings.KeyboardFloating = !settings.KeyboardFloating);
        ToggleCommand = new(async () =>
        {
            var result = await input.ToggleAsync(); Status = result.Message;
            if (result.Success) { _mode = KeyboardMode.Letters; ClearModifiers(); RefreshKeys(); }
        }, _ => Status = "تعذر تبديل اللغة.");
        input.StateChanged += () => { Changed(nameof(LanguageLabel)); RefreshKeys(); };
        settings.SettingsChanged += () => { Changed(nameof(ModeLabel)); KeysChanged?.Invoke(); };
    }

    public async Task PressAsync(KeyboardKey key)
    {
        switch (key.Action)
        {
            case KeyAction.Shift: _shift = !_shift; RefreshKeys(); return;
            case KeyAction.Ctrl: _ctrl = !_ctrl; RefreshKeys(); return;
            case KeyAction.Alt: _alt = !_alt; RefreshKeys(); return;
            case KeyAction.Win: _win = !_win; RefreshKeys(); return;
        }

        // Capture exactly one route before awaiting. A failed browser operation never falls through.
        var route = _browser.CaptureRoute();
        var hasCommandModifiers = _ctrl || _alt || _win;
        if (route.BrowserOwned)
        {
            if (hasCommandModifiers || key.Action is not (KeyAction.Text or KeyAction.Backspace or KeyAction.Enter))
            {
                Status = "مفاتيح الأسهم والتحكم تعمل في تطبيقات Windows فقط؛ هذه الجلسة محجوزة للمتصفح.";
                return;
            }
            var browserResult = BrowserResult(await route.SendAsync(key.Action switch
            {
                KeyAction.Backspace => new("Backspace"),
                KeyAction.Enter => new("Enter"),
                _ => new("InsertText", key.Text)
            }));
            Status = browserResult.Message;
            if (browserResult.Success && _shift && key.Action == KeyAction.Text) { _shift = false; RefreshKeys(); }
            return;
        }

        var modifiers = ActiveModifiers();
        InputResult result;
        if (TryGetQuickChord(key.Action, out var chordVk))
        {
            result = await _textInput.SendChordAsync([0x11], chordVk);
        }
        else if (TryGetVirtualKey(key.Action, out var actionVk))
        {
            result = await _textInput.SendChordAsync(modifiers, actionVk);
        }
        else if (hasCommandModifiers)
        {
            result = TextInputService.TryMapTextToVirtualKey(key.Text, out var textVk)
                ? await _textInput.SendChordAsync(modifiers, textVk)
                : new(false, "لا يمكن إرسال هذا الرمز مع Ctrl أو Alt أو Win.");
        }
        else
        {
            result = await _textInput.SendTextAsync(key.Text);
        }

        Status = result.Message;
        if (result.Success && (_shift || _ctrl || _alt || _win))
        {
            ClearModifiers();
            RefreshKeys();
        }
    }

    private List<ushort> ActiveModifiers()
    {
        var list = new List<ushort>(4);
        if (_ctrl) list.Add(0x11);
        if (_shift) list.Add(0x10);
        if (_alt) list.Add(0x12);
        if (_win) list.Add(0x5B);
        return list;
    }

    private void ClearModifiers() => _shift = _ctrl = _alt = _win = false;

    private static bool TryGetQuickChord(KeyAction action, out ushort virtualKey)
    {
        virtualKey = action switch
        {
            KeyAction.SelectAll => (ushort)'A',
            KeyAction.Copy => (ushort)'C',
            KeyAction.Cut => (ushort)'X',
            KeyAction.Paste => (ushort)'V',
            KeyAction.Undo => (ushort)'Z',
            _ => 0
        };
        return virtualKey != 0;
    }

    private static bool TryGetVirtualKey(KeyAction action, out ushort virtualKey)
    {
        virtualKey = action switch
        {
            KeyAction.Backspace => 0x08,
            KeyAction.Tab => 0x09,
            KeyAction.Enter => 0x0D,
            KeyAction.Escape => 0x1B,
            KeyAction.PageUp => 0x21,
            KeyAction.PageDown => 0x22,
            KeyAction.End => 0x23,
            KeyAction.Home => 0x24,
            KeyAction.ArrowLeft => 0x25,
            KeyAction.ArrowUp => 0x26,
            KeyAction.ArrowRight => 0x27,
            KeyAction.ArrowDown => 0x28,
            KeyAction.Delete => 0x2E,
            _ => 0
        };
        return virtualKey != 0;
    }

    public async Task InsertSnippetAsync(Snippet snippet)
    {
        var route = _browser.CaptureRoute();
        Status = "جارٍ إدراج العبارة في الحقل المحدد…";
        var result = route.BrowserOwned ? BrowserResult(await route.SendAsync(new("InsertText", snippet.Content)))
            : await Paste.PasteAsync(snippet.Content);
        Status = result.Message;
        if (result.Success) ShowSnippets = false;
    }

    private static InputResult BrowserResult(BrowserEditResult result) => new(result.Success,
        result.Success ? "أكدت الإضافة إدراج العملية في حقل الجلسة." :
        !result.OutcomeKnown ? "نتيجة الإدراج غير معروفة؛ انتهت الجلسة دون إعادة أو تحويل إلى Windows." :
        result.Code == "Busy" ? "انتظر إقرار عملية المتصفح السابقة." :
        "لم تُدرج العملية. لكتابة Windows حدد حقلًا وافتح اللوحة صراحةً بالاختصار أو أيقونة الساعة.");

    private void RefreshKeys()
    {
        Changed(nameof(Rows));
        Changed(nameof(SymbolsLabel));
        Changed(nameof(ControlLabel));
        KeysChanged?.Invoke();
    }
}
