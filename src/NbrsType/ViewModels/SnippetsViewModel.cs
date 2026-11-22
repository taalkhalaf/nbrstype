using System.Collections.ObjectModel;
using System.Windows.Threading;
using NbrsType.Core;
using NbrsType.Services;

namespace NbrsType.ViewModels;

internal sealed class SnippetsViewModel : ObservableObject
{
    private readonly JsonStore _store;
    private readonly ClipboardService _clipboard;
    private readonly DispatcherTimer _autosave = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private bool _replacing;
    private Snippet? _selected;
    private string _title = "", _content = "", _status = "اختر نصًا ثم اضغط نسخ، أو أضف نصًا جديدًا.";
    public ObservableCollection<Snippet> Items { get; }
    public Snippet? Selected
    {
        get => _selected;
        set
        {
            if (_replacing || ReferenceEquals(_selected, value)) return;
            CommitPendingEdit();
            _selected = value;
            Title = value?.Title ?? ""; Content = value?.Content ?? "";
            NotifySelection();
        }
    }
    public string EditorHeading => Selected is null ? "نص جديد" : "تعديل النص";
    public Visibility AddVisibility => Selected is null ? Visibility.Visible : Visibility.Collapsed;
    public string Title { get => _title; set { if (Set(ref _title, value)) { Changed(nameof(TitleDirection)); QueueEdit(); } } }
    public string Content { get => _content; set { if (Set(ref _content, value)) { Changed(nameof(ContentDirection)); QueueEdit(); } } }
    public FlowDirection TitleDirection => TextDirectionHelper.For(Title, InputLanguage.Arabic);
    public FlowDirection ContentDirection => TextDirectionHelper.For(Content, InputLanguage.Arabic);
    public string Status { get => _status; private set => Set(ref _status, value); }
    public RelayCommand NewCommand { get; }
    public RelayCommand AddCommand { get; }
    public RelayCommand DeleteCommand { get; }

    public SnippetsViewModel(JsonStore store, List<Snippet> snippets, ClipboardService clipboard)
    {
        _store = store; _clipboard = clipboard; Items = new(snippets);
        _autosave.Tick += (_, _) => CommitPendingEdit();
        NewCommand = new(() => { Selected = null; Title = ""; Content = ""; Status = "اكتب العنوان والنص ثم اضغط إضافة النص."; });
        AddCommand = new(Add);
        DeleteCommand = new(Delete, () => Selected is not null);
    }

    public async Task CopyItemAsync(Snippet item)
    {
        if (Selected?.Id == item.Id) CommitPendingEdit();
        try { await _clipboard.CopyAsync(Items.FirstOrDefault(value => value.Id == item.Id)?.Content ?? item.Content); Status = "نُسخ النص المحفوظ إلى الحافظة."; }
        catch (Exception) { Status = "الحافظة مشغولة. أعد المحاولة."; }
    }

    private void Add()
    {
        if (string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(Content))
        { Status = "أدخل عنوانًا ونصًا غير فارغين."; return; }
        if (Selected is not null) return;
        var item = new Snippet(Guid.NewGuid(), Title.Trim(), Content, DateTimeOffset.UtcNow);
        var snapshot = Items.ToList();
        snapshot.Add(item);
        if (!Persist(snapshot)) return;
        Items.Add(item);
        Selected = item; Status = "حُفظ النص محليًا.";
    }

    private void QueueEdit()
    {
        _autosave.Stop();
        if (Selected is not null) _autosave.Start();
    }

    internal void CommitPendingEdit()
    {
        _autosave.Stop();
        if (_selected is not { } selected || (selected.Title == Title.Trim() && selected.Content == Content)) return;
        if (string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(Content))
        { Status = "أبقِ العنوان والنص غير فارغين ليُحفظ التعديل."; return; }
        var index = Items.IndexOf(selected);
        if (index < 0) return;
        var replacement = new Snippet(selected.Id, Title.Trim(), Content, DateTimeOffset.UtcNow);
        var snapshot = Items.ToList();
        snapshot[index] = replacement;
        if (!Persist(snapshot)) return;
        _replacing = true;
        try
        {
            _selected = replacement;
            Items[index] = replacement;
            Changed(nameof(Selected));
        }
        finally { _replacing = false; }
        Status = "حُفظ التعديل تلقائيًا.";
    }

    private void NotifySelection()
    {
        Changed(nameof(Selected)); Changed(nameof(EditorHeading)); Changed(nameof(AddVisibility)); DeleteCommand.Refresh();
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
        _autosave.Stop();
        _selected = null;
        Items.Remove(item); Title = ""; Content = ""; NotifySelection(); Status = "حُذف النص.";
    }

    private bool Persist(List<Snippet> snapshot)
    {
        try { _store.Save("snippets.json", snapshot); return true; }
        catch (Exception) { Status = "تعذر حفظ النصوص. لم تُطبّق العملية؛ تحقق من المجلد والمساحة المتاحة."; return false; }
    }
}
