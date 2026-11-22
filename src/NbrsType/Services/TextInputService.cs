using System.Runtime.InteropServices;
using NbrsType.Interop;

namespace NbrsType.Services;

internal sealed record InputResult(bool Success, string Message);

/// <summary>Explicit user input only. No clipboard, hooks, field reads or background focus changes.</summary>
internal sealed class TextInputService(InputLanguageService language)
{
    private bool _sending;
    internal nint KeyboardWindow { get; set; }
    internal Func<bool>? NativeInputBlocked { get; set; }
    internal bool IsNativeInputBlocked => NativeInputBlocked?.Invoke() == true;
    private InputTarget? _browserTarget;
    internal void BindBrowserTarget(InputTarget target) => _browserTarget = target;
    internal void ClearBrowserTarget() => _browserTarget = null;

    public Task<InputResult> SendTextAsync(string text) => SendAsync(BuildText(text));
    public Task<InputResult> SendKeyAsync(ushort virtualKey) => SendAsync(KeyPair(virtualKey));
    internal async Task<bool> PrepareExternalTargetAsync() => await FindDestinationAsync() is not null;

    internal static bool SendChord(ushort modifier, ushort key)
    {
        var outer = KeyPair(modifier);
        var inner = KeyPair(key);
        NativeMethods.NativeInput[] chord = [outer[0], inner[0], inner[1], outer[1]];
        var size = Marshal.SizeOf<NativeMethods.NativeInput>();
        var sent = NativeMethods.SendInput(4, chord, size);
        if (sent is 1 or 2 or 3)
        {
            NativeMethods.NativeInput[] release = sent == 2 ? [inner[1], outer[1]] : [outer[1]];
            NativeMethods.SendInput((uint)release.Length, release, size);
        }
        return sent == 4;
    }

    internal static NativeMethods.NativeInput[] KeyPair(ushort key) =>
        [new() { Type = 1, VirtualKey = key }, new() { Type = 1, VirtualKey = key, Flags = 2 }];

    internal static NativeMethods.NativeInput[] BuildText(string text)
    {
        var events = new List<NativeMethods.NativeInput>();
        foreach (var character in text)
        {
            if (char.IsControl(character)) continue;
            events.Add(new() { Type = 1, Scan = character, Flags = 4 });
            events.Add(new() { Type = 1, Scan = character, Flags = 4 | 2 });
        }
        return events.ToArray();
    }

    internal async Task<InputTarget?> FindDestinationAsync()
    {
        if (IsNativeInputBlocked) return null;
        var target = language.ActiveExternalTarget();
        // A browser-opened panel never restores a window or follows focus into another app.
        if (_browserTarget is not null)
            return SameDestination(_browserTarget, target, true) ? target : null;
        // Taskbar/accessibility clients can explicitly activate WS_EX_NOACTIVATE windows.
        // Only an explicit key press in our registered keyboard may restore its previous destination.
        // Never restore from settings, a popup, or a different foreground application.
        if (target is null && KeyboardWindow != 0 && NativeMethods.GetForegroundWindow() == KeyboardWindow &&
            language.LastTarget is { } previous && !InputLanguageService.IsFullScreenWindow(previous.Window))
        {
            // Explorer can commit/cancel a rename on deactivation. Bringing back its window
            // cannot restore the transient editor and could send keys to the file list instead.
            if (previous.RequiresOriginalFocus) return null;
            if (NativeMethods.SetForegroundWindow(previous.Window))
            {
                InputTarget? stable = null;
                target = null;
                // Foreground activation and Chromium's focus HWND restoration are asynchronous.
                // Wait for two matching, nonzero focus observations before pinning the destination.
                for (var attempt = 0; attempt < 12; attempt++)
                {
                    var candidate = language.ActiveExternalTarget();
                    if (candidate is not null && candidate.Window == previous.Window && candidate.Process == previous.Process &&
                        candidate.Focus != 0 && stable is not null && SameDestination(stable, candidate, true))
                    { target = candidate; break; }
                    stable = candidate;
                    await Task.Delay(15);
                }
                if (target?.Window != previous.Window || target?.Process != previous.Process) target = null;
            }
        }
        return target;
    }

    internal static bool ModifiersPressed() => new[] { 0x10, 0x11, 0x12, 0x5b, 0x5c }
        .Any(key => NativeMethods.GetAsyncKeyState(key) < 0);

    private async Task<InputResult> SendAsync(NativeMethods.NativeInput[] events)
    {
        if (_sending) return new(false, "انتظر اكتمال إدراج النص السابق.");
        _sending = true;
        try
        {
            if (IsNativeInputBlocked) return new(false, "الإدخال محجوز لجلسة المتصفح؛ لا تحويل تلقائي إلى Windows.");
            if (ModifiersPressed()) return new(false, "حرّر مفاتيح Shift وCtrl وAlt أولًا، ثم اضغط زر اللوحة.");
            var planned = language.ActiveExternalTarget();
            var plannedWasForeground = planned is not null;
            if (planned is null && NativeMethods.GetForegroundWindow() == KeyboardWindow) planned = language.LastTarget;
            var target = await FindDestinationAsync();
            if (target is null) return new(false, "انقر حقل كتابة في تطبيق عادي أولًا، ثم استخدم اللوحة. لا إدخال في نوافذ nbrstype أو ملء الشاشة.");
            if (!SameDestination(planned, target, plannedWasForeground))
                return new(false, "تغيّرت الوجهة قبل بدء الإدراج؛ أُوقف الطلب.");
            for (var offset = 0; offset < events.Length;)
            {
                if (IsNativeInputBlocked) return new(false, "توقف إدخال Windows لأن مسار المتصفح أصبح نشطًا.");
                if (ModifiersPressed()) return new(false, "توقف الإدراج لأن مفتاح تعديل أصبح مضغوطًا. لم تُعَد المحاولة تلقائيًا.");
                var active = language.ActiveExternalTarget();
                if (active is null || active.Window != target.Window || active.Process != target.Process || active.Focus != target.Focus)
                    return new(false, "توقف الإدراج لأن النافذة أو التركيز تغيّر. لم تُعَد محاولة النص تلقائيًا.");
                // Give TSF/RichEdit time to commit each character. A large VK_PACKET burst
                // can be coalesced by modern editors. Keep each surrogate pair atomic.
                var count = offset + 3 < events.Length && char.IsHighSurrogate((char)events[offset].Scan) ? 4 : 2;
                var chunk = events.Skip(offset).Take(count).ToArray();
                var sent = NativeMethods.SendInput((uint)chunk.Length, chunk, Marshal.SizeOf<NativeMethods.NativeInput>());
                if (sent != chunk.Length)
                    return new(false, "لم يقبل Windows كامل الإدخال. قد تكون النافذة بصلاحيات أعلى أو محمية؛ لا تتوفر صلاحية لتجاوزها.");
                offset += count;
                if (offset < events.Length) await Task.Delay(30);
            }
            return new(true, "أُرسل الإدخال إلى التطبيق النشط.");
        }
        finally { _sending = false; }
    }

    // Chromium may discard its native focus HWND on deactivation and restore a new one.
    // Validate process/window across restoration, then pin the restored focus for every input unit.
    internal static bool SameDestination(InputTarget? planned, InputTarget? current, bool compareFocus) =>
        planned is not null && current is not null && planned.Window == current.Window &&
        planned.Process == current.Process && planned.WindowThread == current.WindowThread &&
        (!compareFocus || planned.Focus == current.Focus);
}
