using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using NbrsType.Interop;

namespace NbrsType.Services;

internal sealed class HotKeyService : IDisposable
{
    private int _id = 0x4e42;
    private readonly HwndSource _source;
    public bool Registered { get; private set; }
    public string Status { get; private set; } = "";
    public string Shortcut { get; private set; } = "Ctrl+Alt+K";
    public event Action? Pressed;

    public HotKeyService(string shortcut = "Ctrl+Alt+K")
    {
        _source = new HwndSource(new HwndSourceParameters("nbrstype.hotkey")
        { ParentWindow = new nint(-3), Width = 0, Height = 0, WindowStyle = 0 });
        _source.AddHook(WndProc);
        TryChange(shortcut);
    }

    public bool TryChange(string shortcut)
    {
        var key = shortcut switch { "Ctrl+Alt+K" => 0x4bu, "Ctrl+Alt+J" => 0x4au, "Ctrl+Alt+Space" => 0x20u, _ => 0u };
        if (key == 0) { Status = "اختصار غير مدعوم."; return false; }
        if (Registered && Shortcut == shortcut) return true;
        var candidateId = _id == 0x4e42 ? 0x4e43 : 0x4e42;
        if (!NativeMethods.RegisterHotKey(_source.Handle, candidateId, 0x4000 | 0x0002 | 0x0001, key))
        {
            Status = "تعذر تسجيل الاختصار؛ قد يستخدمه تطبيق آخر. بقي الاختصار السابق إن وُجد. (" +
                new Win32Exception(Marshal.GetLastWin32Error()).NativeErrorCode + ")";
            return false;
        }
        if (Registered) NativeMethods.UnregisterHotKey(_source.Handle, _id);
        _id = candidateId; Shortcut = shortcut; Registered = true; Status = "الاختصار فعّال"; return true;
    }

    private nint WndProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == NativeMethods.WmHotKey && wParam == _id)
        { handled = true; Pressed?.Invoke(); }
        return 0;
    }

    public void Dispose()
    {
        if (Registered) NativeMethods.UnregisterHotKey(_source.Handle, _id);
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
