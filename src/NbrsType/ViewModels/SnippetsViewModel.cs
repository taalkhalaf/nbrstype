using System.Collections.ObjectModel;
using NbrsType.Core;
using NbrsType.Services;

namespace NbrsType.ViewModels;

internal sealed class SnippetsViewModel : ObservableObject
{
    private readonly JsonStore _store;
    private Snippet? _selected;
    private string _title = "", _content = "", _status = "اختر نصًا ثم اضغط نسخ، أو أضف نصًا جديدًا.";
    public ObservableCollection<Snippet> Items { get; }
    public Snippet? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            Title = value?.Title ?? ""; Content = value?.Content ?? "";
            Changed(nameof(EditorHeading)); DeleteCommand.Refresh();
        }
    }
    public string EditorHeading => Selected is null ? "نص جديد" : "تعديل النص";
    public string Title { get => _title; set { if (Set(ref _title, value)) Changed(nameof(TitleDirection)); } }
    public string Content { get => _content; set { if (Set(ref _content, value)) Changed(nameof(ContentDirection)); } }
    public FlowDirection TitleDirection => TextDirectionHelper.For(Title, InputLanguage.Arabic);
    public FlowDirection ContentDirection => TextDirectionHelper.For(Content, InputLanguage.Arabic);
    public string Status { get => _status; private set => Set(ref _status, value); }
    public RelayCommand NewCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public AsyncCommand CopyCommand { get; }

    public SnippetsViewModel(JsonStore store, List<Snippet> snippets, ClipboardService clipboard)
    {
        _store = store; Items = new(snippets);
        NewCommand = new(() => { Selected = null; Title = ""; Content = ""; Status = "اكتب العنوان والنص ثم اضغط حفظ النص."; });
        SaveCommand = new(Save);
        DeleteCommand = new(Delete, () => Selected is not null);
        CopyCommand = new(async () =>
        {
            if (Selected is null) { Status = "اختر نصًا محفوظًا أولًا."; return; }
            await clipboard.CopyAsync(Selected.Content); Status = "نُسخ النص المحفوظ إلى الحافظة.";
        }, _ => Status = "الحافظة مشغولة. أعد المحاولة.");
    }

    public async Task CopyItemAsync(Snippet item, ClipboardService clipboard)
    {
        try { await clipboard.CopyAsync(item.Content); Status = "نُسخ النص المحفوظ إلى الحافظة."; }
        catch (Exception) { Status = "الحافظة مشغولة. أعد المحاولة."; }
    }

    private void Save()
    {
        if (string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(Content))
        { Status = "أدخل عنوانًا ونصًا غير فارغين."; return; }
        var item = new Snippet(Selected?.Id ?? Guid.NewGuid(), Title.Trim(), Content, DateTimeOffset.UtcNow);
        var snapshot = Items.ToList();
        var index = Selected is null ? -1 : snapshot.FindIndex(s => s.Id == Selected.Id);
        if (index < 0) snapshot.Add(item); else snapshot[index] = item;
        if (!Persist(snapshot)) return;
        if (index < 0) Items.Add(item); else Items[index] = item;
        Selected = item; Status = "حُفظ النص محليًا.";
    }

    private void Delete()
    {
        if (Selected is null) return;
        if (MessageBox.Show("هل تريد حذف النص المحدد؟", "nbrstype", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign)
            != MessageBoxResult.Yes) return;
        var item = Selected;
        var snapshot = Items.Where(s => s.Id != item.Id).ToList();
        if (!Persist(snapshot)) return;
        Items.Remove(item); Selected = null; Title = ""; Content = ""; Status = "حُذف النص.";
    }

    private bool Persist(List<Snippet> snapshot)
    {
        try { _store.Save("snippets.json", snapshot); return true; }
        catch (Exception) { Status = "تعذر حفظ النصوص. لم تُطبّق العملية؛ تحقق من المجلد والمساحة المتاحة."; return false; }
    }
}
