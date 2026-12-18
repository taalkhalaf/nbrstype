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

    public async Task<InputResult> SendChordAsync(IReadOnlyList<ushort> modifiers, ushort virtualKey)
    {
        if (modifiers.Count == 0) return await SendKeyAsync(virtualKey);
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

            var chord = BuildChord(modifiers, virtualKey);
            var size = Marshal.SizeOf<NativeMethods.NativeInput>();
            var sent = (int)NativeMethods.SendInput((uint)chord.Length, chord, size);
            if (sent == chord.Length) return new(true, "أُرسل الاختصار إلى التطبيق النشط.");

            // Release any modifiers that may have been pressed before failure.
            var release = BuildModifierReleases(modifiers, virtualKey, sent);
            if (release.Length > 0) NativeMethods.SendInput((uint)release.Length, release, size);
            return new(false, "لم يقبل Windows كامل الاختصار. قد تكون النافذة بصلاحيات أعلى أو محمية؛ لا تتوفر صلاحية لتجاوزها.");
        }
        finally { _sending = false; }
    }

    internal static bool TryMapTextToVirtualKey(string text, out ushort virtualKey)
    {
        virtualKey = 0;
        if (string.IsNullOrEmpty(text) || text.Length != 1) return false;
        var ch = char.ToUpperInvariant(text[0]);
        if (ch is (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
        {
            virtualKey = ch;
            return true;
        }
        if (ch == ' ') { virtualKey = 0x20; return true; }
        virtualKey = ch switch
        {
            'ض' => (ushort)'Q', 'ص' => (ushort)'W', 'ث' => (ushort)'E', 'ق' => (ushort)'R', 'ف' => (ushort)'T',
            'غ' => (ushort)'Y', 'ع' => (ushort)'U', 'ه' => (ushort)'I', 'خ' => (ushort)'O', 'ح' => (ushort)'P',
            'ش' => (ushort)'A', 'س' => (ushort)'S', 'ي' => (ushort)'D', 'ب' => (ushort)'F', 'ل' => (ushort)'G',
            'ا' => (ushort)'H', 'ت' => (ushort)'J', 'ن' => (ushort)'K', 'م' => (ushort)'L',
            'ئ' => (ushort)'Z', 'ء' => (ushort)'X', 'ؤ' => (ushort)'C', 'ر' => (ushort)'V',
            'ى' => (ushort)'N', 'ة' => (ushort)'M', 'و' => 0xBC, 'ز' => 0xBE, 'ظ' => 0xBF,
            'ذ' => 0xC0,
            _ => 0
        };
        return virtualKey != 0;
    }

    internal async Task<bool> PrepareExternalTargetAsync() => await FindDestinationAsync() is not null;

    internal static bool SendChord(ushort modifier, ushort key)
    {
        var chord = BuildChord([modifier], key);
        var size = Marshal.SizeOf<NativeMethods.NativeInput>();
        var sent = (int)NativeMethods.SendInput((uint)chord.Length, chord, size);
        if (sent > 0 && sent < chord.Length)
        {
            var release = BuildModifierReleases([modifier], key, sent);
            if (release.Length > 0) NativeMethods.SendInput((uint)release.Length, release, size);
        }
        return sent == chord.Length;
    }

    private static NativeMethods.NativeInput[] BuildChord(IReadOnlyList<ushort> modifiers, ushort key)
    {
        var events = new List<NativeMethods.NativeInput>(modifiers.Count * 2 + 2);
        foreach (var mod in modifiers) events.Add(KeyDown(mod));
        events.Add(KeyDown(key));
        events.Add(KeyUp(key));
        for (var i = modifiers.Count - 1; i >= 0; i--) events.Add(KeyUp(modifiers[i]));
        return events.ToArray();
    }

    private static NativeMethods.NativeInput[] BuildModifierReleases(IReadOnlyList<ushort> modifiers, ushort key, int sent)
    {
        var release = new List<NativeMethods.NativeInput>();
        var keyUpIndex = modifiers.Count + 1;
        if (sent > modifiers.Count && sent <= keyUpIndex) release.Add(KeyUp(key));
        var pressedMods = Math.Min(sent, modifiers.Count);
        for (var i = pressedMods - 1; i >= 0; i--)
        {
            var releaseIndex = modifiers.Count + 2 + (modifiers.Count - 1 - i);
            if (sent <= releaseIndex) release.Add(KeyUp(modifiers[i]));
        }
        return release.ToArray();
    }

    private static bool IsExtendedKey(ushort key) =>
        key is (>= 0x21 and <= 0x28) or 0x2D or 0x2E or 0x5B or 0x5C;

    private static NativeMethods.NativeInput KeyDown(ushort key) =>
        new() { Type = 1, VirtualKey = key, Flags = IsExtendedKey(key) ? 1u : 0u };

    private static NativeMethods.NativeInput KeyUp(ushort key) =>
        new() { Type = 1, VirtualKey = key, Flags = IsExtendedKey(key) ? 3u : 2u };

    internal static NativeMethods.NativeInput[] KeyPair(ushort key) => [KeyDown(key), KeyUp(key)];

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
