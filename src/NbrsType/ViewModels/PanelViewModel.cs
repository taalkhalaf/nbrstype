using NbrsType.Core;
using NbrsType.Services;

namespace NbrsType.ViewModels;

internal sealed class PanelViewModel : ObservableObject
{
    private string _text = "";
    private string _status = "النص في هذه اللوحة مؤقت؛ لا يُحفظ عند إنهاء التطبيق.";
    private readonly InputLanguageService _input;
    public string Text
    {
        get => _text;
        set { if (Set(ref _text, value)) { Changed(nameof(TextDirection)); Changed(nameof(CharacterCount)); } }
    }
    public string Status { get => _status; set => Set(ref _status, value); }
    public string LanguageLabel => KeyboardLayoutPolicy.Label(_input.CurrentLayout);
    public string CharacterCount => $"{Text.Length:N0} حرف";
    public FlowDirection TextDirection => TextDirectionHelper.For(Text, KeyboardLayoutPolicy.LanguageOf(_input.CurrentLayout));

    public AsyncCommand CopyCommand { get; }
    public RelayCommand ClearCommand { get; }
    public AsyncCommand ToggleCommand { get; }

    public PanelViewModel(InputLanguageService input, ClipboardService clipboard)
    {
        _input = input;
        CopyCommand = new(async () =>
        {
            if (Text.Length == 0) { Status = "اللوحة فارغة."; return; }
            await clipboard.CopyAsync(Text); Status = "نُسخ نص اللوحة إلى الحافظة.";
        }, _ => Status = "الحافظة مشغولة. أعد المحاولة.");
        ClearCommand = new(() => { Text = ""; Status = "مُسح نص اللوحة."; });
        ToggleCommand = new(async () => { var result = await input.ToggleAsync(); Status = result.Message; },
            _ => Status = "تعذر إكمال طلب تبديل اللغة.");
        input.StateChanged += () => { Changed(nameof(LanguageLabel)); Changed(nameof(TextDirection)); };
    }
}
