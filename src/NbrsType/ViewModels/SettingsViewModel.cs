using NbrsType.Core;
using NbrsType.Services;

namespace NbrsType.ViewModels;

internal sealed class SettingsViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly JsonStore _store;
    private readonly StartupService _startup;
    private readonly InputLanguageService _input;
    private readonly HotKeyService? _hotKey;
    private string _status = "تُحفظ التغييرات تلقائيًا.";
    public event Action? SettingsChanged;
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string CurrentLanguage => KeyboardLayoutPolicy.Label(_input.CurrentLayout);
    public string HotKeyStatus => _hotKey?.Status ?? _initialHotKeyStatus;
    private readonly string _initialHotKeyStatus;
    public IReadOnlyList<string> Shortcuts { get; } = ["Ctrl+Alt+K", "Ctrl+Alt+J", "Ctrl+Alt+Space"];
    public event Action? ManageSnippetsRequested;
    public RelayCommand ManageSnippetsCommand => new(() => ManageSnippetsRequested?.Invoke());
    public event Action? HideRequested, ClipboardRequested;
    public RelayCommand HideCommand => new(() => HideRequested?.Invoke());
    public RelayCommand ClipboardCommand => new(() => ClipboardRequested?.Invoke());
    public RelayCommand IndicatorSettingsCommand => new(OpenIndicatorSettings);
    public string IndicatorInstructions => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
        ? "للإخفاء: في إعدادات لوحة المفاتيح المتقدمة، فعّل «استخدام شريط لغة سطح المكتب عندما يكون متاحًا»، ثم اختر «مخفي» من خيارات شريط اللغة. للاستعادة، ألغِ تفعيل شريط لغة سطح المكتب."
        : "للإخفاء أو الاستعادة: في إعدادات شريط المهام، افتح «تشغيل رموز النظام أو إيقاف تشغيلها» وغيّر «مؤشر الإدخال».";
    public bool ReplaceWindowsIndicator
    {
        get => _settings.ReplaceWindowsIndicator;
        set
        {
            if (value == ReplaceWindowsIndicator) return;
            if (value)
            {
                StartWithWindows = true;
                if (!StartWithWindows) { Changed(); return; }
            }
            _settings.ReplaceWindowsIndicator = value;
            if (!Save())
            {
                _settings.ReplaceWindowsIndicator = !value;
                Changed();
                return;
            }
            Changed();
            OpenIndicatorSettings();
        }
    }

    private void OpenIndicatorSettings()
    {
        var page = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
            ? "ms-settings:keyboard-advanced" : "ms-settings:taskbar";
        Status = WindowsSettings.TryOpen(page)
            ? ReplaceWindowsIndicator ? "التشغيل مع Windows مفعّل. أخفِ مؤشر Windows يدويًا حسب الخطوات." : "يمكنك إعادة مؤشر Windows يدويًا حسب الخطوات."
            : "تعذر فتح الصفحة. اتبع الخطوات يدويًا من إعدادات Windows.";
    }
    public string KeyboardShortcut
    {
        get => _settings.KeyboardShortcut;
        set
        {
            if (value == KeyboardShortcut || !Shortcuts.Contains(value)) return;
            if (_hotKey is not null && !_hotKey.TryChange(value))
            { Status = _hotKey.Status; Changed(nameof(HotKeyStatus)); Changed(); return; }
            _settings.KeyboardShortcut = value; Save(); Changed(); Changed(nameof(HotKeyStatus)); SettingsChanged?.Invoke();
        }
    }
    public bool KeyboardFloating { get => _settings.KeyboardFloating; set { if (value == KeyboardFloating) return; _settings.KeyboardFloating = value; Save(); Changed(); SettingsChanged?.Invoke(); } }
    public bool ShowNumberRow { get => _settings.ShowNumberRow; set { if (value == ShowNumberRow) return; _settings.ShowNumberRow = value; Save(); Changed(); SettingsChanged?.Invoke(); } }
    public bool KeepKeyboardVisible { get => _settings.KeepKeyboardVisible; set { if (value == KeepKeyboardVisible) return; _settings.KeepKeyboardVisible = value; Save(); Changed(); SettingsChanged?.Invoke(); } }
    public double KeyboardScale { get => _settings.KeyboardScale; set { var bounded = Math.Clamp(value, 0.8, 1.4); if (Math.Abs(bounded - KeyboardScale) < 0.001) return; _settings.KeyboardScale = bounded; Save(); Changed(); SettingsChanged?.Invoke(); } }
    public string DataPath => _store.DirectoryPath;
    public bool StartWithWindows
    {
        get => _settings.StartWithWindows;
        set
        {
            if (value == StartWithWindows) return;
            if (!value && ReplaceWindowsIndicator)
            {
                Status = "عطّل خيار استبدال مؤشر Windows أولًا.";
                Changed();
                return;
            }
            var previous = _settings.StartWithWindows;
            try
            {
                _startup.SetEnabled(value);
                _settings.StartWithWindows = value;
                _store.Save("settings.json", _settings);
                Status = "حُفظ إعداد التشغيل مع Windows.";
            }
            catch (Exception)
            {
                _settings.StartWithWindows = previous;
                try { _startup.SetEnabled(previous); } catch (Exception) { /* Report below; no crash. */ }
                Status = "تعذر حفظ إعداد التشغيل مع Windows. تحقق من صلاحيات المستخدم والمجلد.";
            }
            Changed();
        }
    }
    public bool AlwaysOnTop
    {
        get => _settings.AlwaysOnTop;
        set
        {
            if (value == AlwaysOnTop) return;
            _settings.AlwaysOnTop = value;
            Save(); Changed(); SettingsChanged?.Invoke();
        }
    }

    public SettingsViewModel(AppSettings settings, JsonStore store, StartupService startup,
        InputLanguageService input, string hotKeyStatus, HotKeyService? hotKey = null)
    {
        _settings = settings; _store = store; _startup = startup; _input = input;
        _initialHotKeyStatus = hotKeyStatus; _hotKey = hotKey;
        input.StateChanged += () => Changed(nameof(CurrentLanguage));
    }

    public bool Save()
    {
        try { _store.Save("settings.json", _settings); Status = "حُفظت الإعدادات تلقائيًا."; return true; }
        catch (Exception) { Status = "تعذر حفظ الإعدادات محليًا. أعد المحاولة بعد التحقق من المجلد."; return false; }
    }
}
