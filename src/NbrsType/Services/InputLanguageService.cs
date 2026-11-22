using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using NbrsType.Core;
using NbrsType.Interop;

namespace NbrsType.Services;

internal sealed record InputTarget(nint Window, uint WindowThread, uint Process, nint Focus, uint InputThread,
    bool RequiresOriginalFocus = false);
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

    private InputLanguage _pending;
    private InputTarget? _lastAttempt;

    public void Observe()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        var target = Capture(foreground);
        var fullScreen = IsFullScreenWindow(foreground);
        if (target is not null) _lastTarget = target;
        var actual = target is not null ? NativeMethods.GetKeyboardLayout(target.InputThread) : NativeMethods.GetKeyboardLayout(0);
        if (_pending != InputLanguage.Other)
        {
            if (!fullScreen && target is { Focus: not 0 })
            {
                if (!_switching && KeyboardLayoutPolicy.LanguageOf(actual) == _pending)
                {
                    _pending = InputLanguage.Other;
                    _lastAttempt = null;
                }
                else if (!_switching && target != _lastAttempt)
                {
                    var layout = InstalledLayout(_pending);
                    if (layout != 0)
                    {
                        _lastAttempt = target;
                        Request(target, layout);
                    }
                }
            }
            if (_pending != InputLanguage.Other) actual = DisplayLayout(_pending);
        }
        else if (target is null && IsValid(_lastTarget))
            actual = NativeMethods.GetKeyboardLayout(_lastTarget!.InputThread);
        UpdateState(actual, fullScreen);
    }

    public async Task<SwitchResult> ToggleAsync()
    {
        Observe();
        var desired = KeyboardLayoutPolicy.LanguageOf(CurrentLayout) == InputLanguage.English
            ? InputLanguage.Arabic : InputLanguage.English;
        _pending = desired;
        _lastAttempt = null;
        UpdateState(DisplayLayout(desired), IsFullScreen);
        var layout = InstalledLayout(desired);
        if (layout == 0) return new(false, "تغيّر تخطيط اللوحة. ثبّت تخطيط اللغة المطلوبة من إعدادات Windows لمزامنة الإدخال.");
        if (_switching) return new(true, "تغيّر تخطيط اللوحة. ستُزامن اللغة عند تنشيط حقل كتابة.");

        var target = ActiveExternalTarget();
        var foreground = NativeMethods.GetForegroundWindow();
        if (target is null && IsShellWindow(foreground) && LastTarget is { } previous &&
            !IsFullScreenWindow(previous.Window) && NativeMethods.SetForegroundWindow(previous.Window))
        {
            await Task.Delay(30);
            var restored = ActiveExternalTarget();
            if (restored?.Window == previous.Window) target = restored;
        }
        if (target is not { Focus: not 0 })
            return new(true, "تغيّر تخطيط اللوحة. ستُزامن اللغة عند تنشيط حقل كتابة.");

        _lastAttempt = target;
        _switching = true;
        try
        {
            if (!Request(target, layout))
                return new(false, "تغيّر تخطيط اللوحة، لكن Windows رفض تغيير لغة النافذة.");
            for (var attempt = 0; attempt < 6 && _pending == desired; attempt++)
            {
                await Task.Delay(45);
                if (!TextInputService.SameDestination(target, ActiveExternalTarget(), true)) break;
                var actual = NativeMethods.GetKeyboardLayout(target.InputThread);
                if (KeyboardLayoutPolicy.LanguageOf(actual) == desired)
                {
                    _pending = InputLanguage.Other;
                    UpdateState(actual, IsFullScreen);
                    return new(true, "لغة الإدخال: " + KeyboardLayoutPolicy.Label(actual));
                }
                if (attempt == 3 && target.Focus != target.Window)
                    NativeMethods.PostMessage(target.Window, NativeMethods.WmInputLanguageChangeRequest, 0, layout);
            }
            return new(true, "تغيّر تخطيط اللوحة. لم يؤكد التطبيق الخارجي مزامنة اللغة.");
        }
        finally { _switching = false; }
    }

    private void UpdateState(nint layout, bool fullScreen)
    {
        if (layout == CurrentLayout && fullScreen == IsFullScreen) return;
        CurrentLayout = layout;
        IsFullScreen = fullScreen;
        StateChanged?.Invoke();
    }

    private static nint DisplayLayout(InputLanguage language) => language == InputLanguage.Arabic ? 0x401 : 0x409;

    private static nint InstalledLayout(InputLanguage language)
    {
        var count = NativeMethods.GetKeyboardLayoutList(0, null);
        if (count <= 0) return 0;
        var layouts = new nint[count];
        var actual = NativeMethods.GetKeyboardLayoutList(count, layouts);
        return layouts.Take(actual).FirstOrDefault(layout => KeyboardLayoutPolicy.LanguageOf(layout) == language);
    }

    private static bool Request(InputTarget target, nint layout) =>
        NativeMethods.PostMessage(target.Focus, NativeMethods.WmInputLanguageChangeRequest, 0, layout) ||
        (target.Focus != target.Window && NativeMethods.PostMessage(target.Window, NativeMethods.WmInputLanguageChangeRequest, 0, layout));
    private static InputTarget? Capture(nint window)
    {
        if (window == 0 || !NativeMethods.IsWindowVisible(window)) return null;
        var windowClass = WindowClass(window);
        var desktop = windowClass is "Progman" or "WorkerW";
        if (IsShellClass(windowClass) && !desktop) return null;
        var thread = NativeMethods.GetWindowThreadProcessId(window, out var process);
        // Keyboard/settings/popups must never replace the external destination.
        if (thread == 0 || process == Environment.ProcessId) return null;
        var info = new NativeMethods.GuiThreadInfo { Size = Marshal.SizeOf<NativeMethods.GuiThreadInfo>() };
        var focus = NativeMethods.GetGUIThreadInfo(thread, ref info) ? info.Focus : 0;
        if (desktop && !IsDesktopRenameEdit(window, process, focus))
        {
            // The shell can keep its focused rename editor on a different input thread.
            if (!NativeMethods.GetGUIThreadInfo(0, ref info) || !IsDesktopRenameEdit(window, process, info.Focus))
                return null;
            focus = info.Focus;
        }
        var inputThread = focus != 0 ? NativeMethods.GetWindowThreadProcessId(focus, out _) : thread;
        return new(window, thread, process, focus, inputThread == 0 ? thread : inputThread,
            desktop || windowClass is "CabinetWClass" or "ExploreWClass");
    }

    private static bool IsValid(InputTarget? target) => target is not null &&
        NativeMethods.IsWindow(target.Window) && NativeMethods.IsWindowVisible(target.Window) &&
        !NativeMethods.IsIconic(target.Window) &&
        NativeMethods.GetWindowThreadProcessId(target.Window, out var process) == target.WindowThread &&
        process == target.Process && (target.Focus == 0 ||
        (NativeMethods.IsWindow(target.Focus) && NativeMethods.GetWindowThreadProcessId(target.Focus, out _) == target.InputThread));

    private static bool IsDesktopRenameEdit(nint desktop, uint process, nint focus) =>
        focus != 0 && NativeMethods.IsWindowVisible(focus) && NativeMethods.IsChild(desktop, focus) &&
        NativeMethods.GetWindowThreadProcessId(focus, out var focusProcess) != 0 && focusProcess == process &&
        WindowClass(focus).Equals("Edit", StringComparison.OrdinalIgnoreCase) &&
        ((long)NativeMethods.GetWindowLongPtr(focus, -16) & 0x08000800) == 0; // WS_DISABLED / ES_READONLY

    private static string WindowClass(nint hwnd)
    {
        var name = new StringBuilder(128);
        NativeMethods.GetClassName(hwnd, name, name.Capacity);
        return name.ToString();
    }

    private static bool IsShellWindow(nint hwnd) => IsShellClass(WindowClass(hwnd));

    private static bool IsShellClass(string name) =>
        name is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow"
            or "TopLevelWindowForOverflowXamlIsland" or "Progman" or "WorkerW" or "#32768"
            or "tooltips_class32" or "XamlExplorerHostIslandWindow" or "ControlCenterWindow"
            or "TaskListThumbnailWnd";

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
