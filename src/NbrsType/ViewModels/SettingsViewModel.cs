using NbrsType.Core;
using NbrsType.Services;

namespace NbrsType.ViewModels;

internal sealed class SettingsViewModel : ObservableObject
{
    public bool BrowserIntegrationAvailable => NbrsType.BrowserIntegration.NativeHostRegistration.Discover(AppContext.BaseDirectory).Count > 0;
    public Visibility BrowserIntegrationToggleVisibility => BrowserIntegrationAvailable ? Visibility.Visible : Visibility.Collapsed;
    public string BrowserIntegrationStatus => BrowserIntegrationAvailable
        ? "تسجيل مضيف Windows موجود. اتصال الإضافة غير مؤكد؛ لا يوجد متصفح متصل بمجرد التسجيل."
        : "جانب Windows مُجهّز — يتطلب إضافة متصفح وتسجيل معرفها. التكامل الكامل غير متاح في هذا الإصدار.";
    public bool BrowserIntegrationEnabled
    {
        get => _settings.BrowserIntegrationEnabled;
        set
        {
            if (value == BrowserIntegrationEnabled || (value && !BrowserIntegrationAvailable)) return;
            var previous = _settings.BrowserIntegrationEnabled;
            _settings.BrowserIntegrationEnabled = value;
            if (!Save()) _settings.BrowserIntegrationEnabled = previous;
            Changed(); SettingsChanged?.Invoke();
        }
    }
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
    public event Action? HideRequested;
    public RelayCommand HideCommand => new(() => HideRequested?.Invoke());
    public RelayCommand IndicatorSettingsCommand => new(OpenIndicatorSettings);
    public string IndicatorInstructions => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
        ? "١. افتح إعدادات لوحة المفاتيح المتقدمة من الزر أدناه.\n٢. فعّل «استخدام شريط لغة سطح المكتب عندما يكون متاحًا».\n٣. افتح «خيارات شريط اللغة»، اختر «مخفي» ثم «تطبيق».\nللاستعادة ألغِ «استخدام شريط لغة سطح المكتب». يظهر مؤشر Windows عند توفر أكثر من تخطيط."
        : "١. افتح إعدادات شريط المهام من الزر أدناه.\n٢. ضمن «منطقة الإعلام»، افتح «تشغيل رموز النظام أو إيقاف تشغيلها».\n٣. أوقف «مؤشر الإدخال» للإخفاء أو شغّله للاستعادة.\nإن ظل المؤشر مخفيًا بعد تشغيله، ألغِ «استخدام شريط لغة سطح المكتب» من إعدادات لوحة المفاتيح المتقدمة.";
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
            Status = value ? "فُعّل تشغيل nbrstype مع Windows. اتبع الخطوات لإخفاء مؤشر Windows." :
                "اتبع خطوة الاستعادة لإظهار مؤشر Windows. يمكنك تعديل التشغيل التلقائي من «عام».";
        }
    }

    private void OpenIndicatorSettings()
    {
        var page = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
            ? "ms-settings:keyboard-advanced" : "ms-settings:taskbar";
        Status = WindowsSettings.TryOpen(page)
            ? "فُتحت صفحة Windows. اتبع الخطوات أعلاه لتغيير ظهور المؤشر."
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
    public bool AutoCheckUpdates { get => _settings.AutoCheckUpdates; set { if (value == AutoCheckUpdates) return; _settings.AutoCheckUpdates = value; Save(); Changed(); } }
    private string _updateStatus = $"الإصدار الحالي: {UpdateService.CurrentVersion}";
    public string UpdateStatus { get => _updateStatus; private set => Set(ref _updateStatus, value); }
    public AsyncCommand CheckUpdatesCommand => new(async () =>
    {
        UpdateStatus = "جارٍ التحقق من التحديثات…";
        var result = await UpdateService.CheckForUpdatesAsync();
        UpdateStatus = result.Message;
        if (result.UpdateAvailable)
            WindowsSettings.TryOpen(result.ReleaseUrl);
    }, _ => UpdateStatus = "تعذر التحقق من التحديثات.");
    public double KeyboardScale { get => _settings.KeyboardScale; set { var bounded = Math.Clamp(value, 0.8, 1.4); if (Math.Abs(bounded - KeyboardScale) < 0.001) return; _settings.KeyboardScale = bounded; Save(); Changed(); SettingsChanged?.Invoke(); } }
    public string DataPath => _store.DirectoryPath;
    public bool StartWithWindows
    {
        get => _settings.StartWithWindows;
        set
        {
            if (value == StartWithWindows) return;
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
