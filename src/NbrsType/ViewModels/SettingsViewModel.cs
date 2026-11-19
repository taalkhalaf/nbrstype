using NbrsType.Core;
using NbrsType.Services;

namespace NbrsType.ViewModels;

internal sealed class SettingsViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly JsonStore _store;
    private readonly StartupService _startup;
    private readonly InputLanguageService _input;
    private string _status = "تُحفظ التغييرات تلقائيًا.";
    public event Action? SettingsChanged;
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string CurrentLanguage => KeyboardLayoutPolicy.Label(_input.CurrentLayout);
    public string HotKeyStatus { get; }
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
        InputLanguageService input, string hotKeyStatus)
    {
        _settings = settings; _store = store; _startup = startup; _input = input;
        HotKeyStatus = hotKeyStatus;
        input.StateChanged += () => Changed(nameof(CurrentLanguage));
    }

    public bool Save()
    {
        try { _store.Save("settings.json", _settings); Status = "حُفظت الإعدادات تلقائيًا."; return true; }
        catch (Exception) { Status = "تعذر حفظ الإعدادات محليًا. أعد المحاولة بعد التحقق من المجلد."; return false; }
    }
}
