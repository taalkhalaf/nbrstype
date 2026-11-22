using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using NbrsType.Interop;
using static NbrsType.Interop.ClipboardNative;

namespace NbrsType.Services;

internal sealed class SnippetPasteService(InputLanguageService language, TextInputService keys) : IDisposable
{
    private HwndSource? _owner;
    private uint _ownerSequence;
    private nint _pendingText;
    private bool _busy, _restoreIncomplete, _textChanged, _lease;
    private List<ClipboardEntry>? _backup;
    private WinEventCallback? _valueChanged;
    private nint _eventHook;
    private InputTarget? _destination;
    internal event Action? LeaseChanged;
    public bool HasLease => _lease;

    internal static byte[] Encode(string text) =>
        Encoding.Unicode.GetBytes(text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n") + '\0');

    public async Task<InputResult> PasteAsync(string text)
    {
        if (keys.IsNativeInputBlocked) return new(false, "جلسة المتصفح لا تستخدم لصق Windows.");
        if (_busy) return new(false, "انتظر اكتمال اللصق السابق.");
        if (_backup is not null && !RestorePrevious())
            return new(false, "الحافظة مشغولة. انتظر استعادتها ثم أعد المحاولة.");
        if (text.Contains('\0')) return new(false, "تحتوي العبارة على محرف لا يدعمه لصق Windows.");
        _busy = true;
        _restoreIncomplete = false;
        _textChanged = false;
        try
        {
            var target = await keys.FindDestinationAsync();
            if (keys.IsNativeInputBlocked || target is null || target.Focus == 0 || TextInputService.ModifiersPressed())
                return new(false, "حدد حقل الكتابة وحرّر مفاتيح التعديل ثم أعد الإدراج.");
            _owner ??= CreateOwner();
            if (!OpenClipboard(_owner.Handle)) return new(false, "الحافظة مشغولة. أعد المحاولة.");
            var prepared = false;
            try
            {
                if (keys.IsNativeInputBlocked || !TextInputService.SameDestination(target, language.ActiveExternalTarget(), true))
                    return new(false, "تغيّر حقل الكتابة قبل اللصق.");
                var snapshot = Snapshot();
                if (snapshot is null)
                    return new(false, "تعذر حفظ أحد تنسيقات الحافظة بأمان. لم تُلصق العبارة.");
                _pendingText = Allocate(Encode(text));
                var exclusionFormat = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
                var exclusion = Allocate([0, 0, 0, 0]);
                if (_pendingText == 0 || exclusionFormat == 0 || exclusion == 0 || !EmptyClipboard())
                {
                    if (exclusion != 0) GlobalFree(exclusion);
                    Release(snapshot);
                    return new(false, "تعذر إعداد الحافظة المؤقتة.");
                }
                _backup = snapshot;
                if (SetClipboardData(exclusionFormat, exclusion) == 0) GlobalFree(exclusion);
                else if (SetClipboardData(UnicodeText, _pendingText) != 0)
                {
                    _pendingText = 0;
                    prepared = true;
                }
            }
            finally
            {
                CloseClipboard();
                _ownerSequence = GetClipboardSequenceNumber();
            }

            if (!prepared || keys.IsNativeInputBlocked || TextInputService.ModifiersPressed() ||
                !TextInputService.SameDestination(target, language.ActiveExternalTarget(), true))
                return new(false, "أُوقف اللصق قبل الإرسال لتعذر إعداد الحافظة أو لتغير التركيز.");

            _destination = target;
            // MSAA value-change events carry no text. They let us distinguish a
            // completed edit from a browser's first (possibly preliminary) clipboard read.
            _valueChanged = OnValueChanged;
            _eventHook = SetWinEventHook(0x800E, 0x800E, 0, _valueChanged, target.Process, 0, 0);
            if (!TextInputService.SendChord(0x11, 0x56))
                return new(false, "لم يقبل Windows أمر اللصق.");

            // A timeout never guesses that the paste completed. Keep the temporary
            // clipboard available until the edit is observed, focus leaves, or the user restores it.
            var until = Environment.TickCount64 + 500;
            do
            {
                await Task.Delay(15);
                if (GetClipboardOwner() != _owner.Handle || _textChanged) break;
                if (!TextInputService.SameDestination(target, language.ActiveExternalTarget(), true)) break;
            }
            while (Environment.TickCount64 < until);

            if (!_textChanged && GetClipboardOwner() == _owner.Handle &&
                TextInputService.SameDestination(target, language.ActiveExternalTarget(), true))
            {
                _lease = true;
                LeaseChanged?.Invoke();
                return new(true, "أُرسل أمر اللصق. تحقق من الحقل. تُستعاد الحافظة عند مغادرته أو الضغط على استعادتها.");
            }
            var restored = await RestoreAsync();
            if (!restored) return new(false, _backup is not null
                ? "الحافظة مشغولة. سيحاول التطبيق استعادتها عند توفرها."
                : "تعذرت استعادة كل تنسيقات الحافظة.");
            return _textChanged
                ? new(true, "رُصد تغيير الحقل بعد اللصق.")
                : new(false, "تغيّر التركيز أو محتوى الحافظة أثناء اللصق. تحقق من الحقل قبل إعادة المحاولة.");
        }
        finally
        {
            try { if (_backup is not null && !_lease) await RestoreAsync(); }
            finally
            {
                if (_pendingText != 0) { GlobalFree(_pendingText); _pendingText = 0; }
                _busy = false;
            }
        }
    }

    private void OnValueChanged(nint hook, uint code, nint hwnd, int objectId, int childId, uint thread, uint time)
    {
        if (_destination is { } target && (hwnd == target.Focus || hwnd == target.Window))
            _textChanged = true;
    }

    private HwndSource CreateOwner()
    {
        var window = new HwndSource(new HwndSourceParameters("nbrstype clipboard") { ParentWindow = new nint(-3) });
        return window;
    }

    private async Task<bool> RestoreAsync()
    {
        var deadline = Environment.TickCount64 + 600;
        while (!TryRestore() && Environment.TickCount64 < deadline) await Task.Delay(20);
        return _backup is null && !_restoreIncomplete;
    }

    internal void RetryRestore()
    {
        if (_busy || _backup is null) return;
        if (!_lease || _textChanged || _owner is null || GetClipboardOwner() != _owner.Handle ||
            !TextInputService.SameDestination(_destination, language.ActiveExternalTarget(), true))
            RestorePrevious();
    }

    internal bool RestorePrevious()
    {
        if (_busy || !TryRestore()) return false;
        return !_restoreIncomplete;
    }

    private bool TryRestore()
    {
        if (_backup is not { } snapshot || _owner is null) return true;
        if (!OpenClipboard(_owner.Handle)) return false;
        try
        {
            // Never overwrite a newer copy. EmptyClipboard changes the owner, even when the
            // new data is rendered lazily. Sequence is an additional check under the lock.
            if (GetClipboardOwner() == _owner.Handle)
            {
                if (GetClipboardSequenceNumber() != _ownerSequence) _restoreIncomplete = true;
                else
                {
                    if (!EmptyClipboard()) return false;
                    foreach (var entry in snapshot)
                        if (SetClipboardData(entry.Format, entry.Handle) != 0) entry.Handle = 0;
                    _restoreIncomplete = snapshot.Any(entry => entry.Handle != 0);
                }
            }
            _backup = null;
            Release(snapshot);
            ReleaseObserver();
            return true;
        }
        finally { CloseClipboard(); }
    }

    private static List<ClipboardEntry>? Snapshot()
    {
        var entries = new List<ClipboardEntry>();
        var count = CountClipboardFormats();
        nuint bytes = 0;
        uint format = 0;
        while ((format = EnumClipboardFormats(format)) != 0)
        {
            if (!CanDuplicate(format)) break;
            var original = GetClipboardData(format);
            if (original == 0) break;
            if (format is not (2 or 9 or 14))
            {
                var size = GlobalSize(original);
                if (size == 0 || size > 64 * 1024 * 1024 - bytes) break;
                bytes += size;
            }
            var copy = OleDuplicateData(original, (ushort)format, 2);
            if (copy == 0) break;
            entries.Add(new(format, copy));
        }
        if (format == 0 && entries.Count == count) return entries;
        Release(entries);
        return null;
    }

    private static bool CanDuplicate(uint format)
    {
        if (format is >= 1 and <= 17) return format != 3; // CF_METAFILEPICT embeds another handle.
        if (format < 0xC000) return false;
        var name = new StringBuilder(256);
        if (GetClipboardFormatName(format, name, name.Capacity) == 0) return false;
        return name.ToString() is not ("Ole Private Data" or "DataObject" or "OwnerLink" or "ObjectLink" or "Embed Source" or "Embedded Object" or "Link Source" or "FileContents");
    }

    private static nint Allocate(byte[] bytes)
    {
        var handle = GlobalAlloc(2, (nuint)bytes.Length);
        if (handle == 0) return 0;
        var pointer = GlobalLock(handle);
        if (pointer == 0) { GlobalFree(handle); return 0; }
        try { Marshal.Copy(bytes, 0, pointer, bytes.Length); }
        finally { GlobalUnlock(handle); }
        return handle;
    }

    private static void Release(IEnumerable<ClipboardEntry> entries)
    {
        foreach (var entry in entries)
        {
            if (entry.Handle == 0) continue;
            if (entry.Format is 2 or 9) DeleteObject(entry.Handle);
            else if (entry.Format == 14) DeleteEnhMetaFile(entry.Handle);
            else GlobalFree(entry.Handle);
        }
    }

    public void Dispose()
    {
        TryRestore();
        if (_pendingText != 0) { GlobalFree(_pendingText); _pendingText = 0; }
        if (_backup is { } entries) Release(entries);
        _backup = null;
        ReleaseObserver();
        _owner?.Dispose();
        _owner = null;
    }

    private void ReleaseObserver()
    {
        if (_eventHook != 0) UnhookWinEvent(_eventHook);
        _eventHook = 0;
        _valueChanged = null;
        _destination = null;
        if (!_lease) return;
        _lease = false;
        LeaseChanged?.Invoke();
    }

    private sealed class ClipboardEntry(uint format, nint handle)
    {
        public uint Format { get; } = format;
        public nint Handle { get; set; } = handle;
    }
}
