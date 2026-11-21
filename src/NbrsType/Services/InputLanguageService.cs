using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using NbrsType.Core;
using NbrsType.Interop;

namespace NbrsType.Services;

internal sealed record InputTarget(nint Window, uint WindowThread, uint Process, nint Focus, uint InputThread);
internal sealed record SwitchResult(bool Success, string Message);

/// <summary>Observes window identities/layouts only. Never reads external field content.</summary>
internal sealed class InputLanguageService
{
    private InputTarget? _lastTarget;
    private bool _switching;
    public nint CurrentLayout { get; private set; }
    public bool IsFullScreen { get; private set; }
    public event Action? StateChanged;
    internal InputTarget? LastTarget => IsValid(_lastTarget) ? _lastTarget : null;
    internal void RememberExternalWindow(nint window)
    {
        var target = Capture(window);
        if (IsValid(target)) _lastTarget = target;
    }

    internal InputTarget? ActiveExternalTarget()
    {
        var target = Capture(NativeMethods.GetForegroundWindow());
        return IsValid(target) && !IsFullScreenWindow(target!.Window) ? target : null;
    }

    public void Observe()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        var target = Capture(foreground);
        var fullScreen = IsFullScreenWindow(foreground) ||
                         (target is null && IsValid(_lastTarget) && IsFullScreenWindow(_lastTarget!.Window));
        if (target is not null) _lastTarget = target;
        var layout = target is not null ? NativeMethods.GetKeyboardLayout(target.InputThread)
            : IsValid(_lastTarget) ? NativeMethods.GetKeyboardLayout(_lastTarget!.InputThread)
            : NativeMethods.GetKeyboardLayout(0);
        if (layout == CurrentLayout && fullScreen == IsFullScreen) return;
        CurrentLayout = layout;
        IsFullScreen = fullScreen;
        StateChanged?.Invoke();
    }

    public async Task<SwitchResult> ToggleAsync()
    {
        if (_switching) return new(false, "طلب تبديل اللغة قيد التنفيذ.");
        Observe();
        if (IsFullScreen) return new(false, "أُوقف الطلب لأن النافذة الحالية تعمل بملء الشاشة.");
        var target = Capture(NativeMethods.GetForegroundWindow()) ?? _lastTarget;
        if (!IsValid(target))
            return new(false, "لا توجد نافذة كتابة متاحة. افتح تطبيقًا أو لوحة الكتابة ثم أعد المحاولة.");
        if (IsShellWindow(NativeMethods.GetForegroundWindow()))
        {
            if (!NativeMethods.SetForegroundWindow(target!.Window))
                return new(false, "تعذر إعادة نافذة الكتابة للمقدمة. انقر الحقل ثم أعد التبديل.");
            await Task.Delay(30);
            if (NativeMethods.GetForegroundWindow() != target.Window)
                return new(false, "تغيّرت النافذة النشطة؛ أُوقف طلب التبديل.");
        }

        var count = NativeMethods.GetKeyboardLayoutList(0, null);
        var layouts = new nint[Math.Max(0, count)];
        var actual = NativeMethods.GetKeyboardLayoutList(layouts.Length, layouts);
        var installed = layouts.Take(Math.Max(0, actual)).ToArray();
        // Both languages must already be installed; never LoadKeyboardLayout or change OS settings.
        if (!installed.Any(l => KeyboardLayoutPolicy.LanguageOf(l) == InputLanguage.Arabic) ||
            !installed.Any(l => KeyboardLayoutPolicy.LanguageOf(l) == InputLanguage.English))
            return new(false, "يلزم وجود تخطيط عربي وآخر إنجليزي مثبتين في إعدادات Windows › الوقت واللغة › اللغة والمنطقة. لا يضيف nbrstype تخطيطات تلقائيًا.");

        var current = NativeMethods.GetKeyboardLayout(target!.InputThread);
        var next = KeyboardLayoutPolicy.SelectNext(current, installed);
        _switching = true;
        try
        {
            var recipient = target.Focus != 0 ? target.Focus : target.Window;
            if (!NativeMethods.PostMessage(recipient, NativeMethods.WmInputLanguageChangeRequest, 0, next))
                return new(false, $"رفض Windows طلب التبديل (الرمز {Marshal.GetLastWin32Error()}). قد تكون النافذة بصلاحيات أعلى.");

            for (var attempt = 0; attempt < 8; attempt++)
            {
                await Task.Delay(80);
                if (!IsValid(target)) return new(false, "أُغلقت النافذة المستهدفة قبل التحقق من التبديل.");
                if (NativeMethods.GetKeyboardLayout(target.InputThread) == next)
                {
                    Observe();
                    return new(true, $"لغة الإدخال: {KeyboardLayoutPolicy.Label(next)}");
                }
                // Some frameworks route language changes through their top-level window.
                if (attempt == 3 && recipient != target.Window)
                    NativeMethods.PostMessage(target.Window, NativeMethods.WmInputLanguageChangeRequest, 0, next);
            }
            return new(false, "أُرسل طلب التبديل، لكن لم يُؤكَّد تغيير لغة النافذة. قد يرفض التطبيق الطلب أو يدير الإدخال بطريقة خاصة.");
        }
        finally { _switching = false; }
    }

    private static InputTarget? Capture(nint window)
    {
        if (window == 0 || !NativeMethods.IsWindowVisible(window) || IsShellWindow(window)) return null;
        var thread = NativeMethods.GetWindowThreadProcessId(window, out var process);
        // Keyboard/settings/popups must never replace the external destination.
        if (thread == 0 || process == Environment.ProcessId) return null;
        var info = new NativeMethods.GuiThreadInfo { Size = Marshal.SizeOf<NativeMethods.GuiThreadInfo>() };
        var focus = NativeMethods.GetGUIThreadInfo(thread, ref info) ? info.Focus : 0;
        var inputThread = focus != 0 ? NativeMethods.GetWindowThreadProcessId(focus, out _) : thread;
        return new(window, thread, process, focus, inputThread == 0 ? thread : inputThread);
    }

    private static bool IsValid(InputTarget? target) => target is not null &&
        NativeMethods.IsWindow(target.Window) && NativeMethods.IsWindowVisible(target.Window) &&
        !NativeMethods.IsIconic(target.Window) &&
        NativeMethods.GetWindowThreadProcessId(target.Window, out var process) == target.WindowThread &&
        process == target.Process && (target.Focus == 0 ||
        (NativeMethods.IsWindow(target.Focus) && NativeMethods.GetWindowThreadProcessId(target.Focus, out _) == target.InputThread));

    private static bool IsShellWindow(nint hwnd)
    {
        var name = new StringBuilder(128);
        NativeMethods.GetClassName(hwnd, name, name.Capacity);
        return name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow"
            or "TopLevelWindowForOverflowXamlIsland" or "Progman" or "WorkerW" or "#32768"
            or "tooltips_class32" or "XamlExplorerHostIslandWindow" or "ControlCenterWindow"
            or "TaskListThumbnailWnd";
    }

    internal static bool IsFullScreenWindow(nint window)
    {
        if (window == 0 || IsShellWindow(window) || !NativeMethods.IsWindowVisible(window)) return false;
        // Maximized ordinary windows retain WS_CAPTION; do not misidentify them as games/fullscreen.
        if (((long)NativeMethods.GetWindowLongPtr(window, -16) & 0x00C00000) != 0) return false;
        var info = new NativeMethods.MonitorInfo { Size = Marshal.SizeOf<NativeMethods.MonitorInfo>() };
        if (!NativeMethods.GetMonitorInfo(NativeMethods.MonitorFromWindow(window, 2), ref info) ||
            !NativeMethods.GetWindowRect(window, out var bounds)) return false;
        return bounds.Left <= info.Monitor.Left && bounds.Top <= info.Monitor.Top &&
               bounds.Right >= info.Monitor.Right && bounds.Bottom >= info.Monitor.Bottom;
    }
}
