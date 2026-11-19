using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using NbrsType.Interop;

namespace NbrsType.Services;

internal sealed class HotKeyService : IDisposable
{
    private const int Id = 0x4e42;
    private readonly HwndSource _source;
    public bool Registered { get; }
    public string Status { get; }
    public event Action? Pressed;

    public HotKeyService()
    {
        _source = new HwndSource(new HwndSourceParameters("nbrstype.hotkey")
        { ParentWindow = new nint(-3), Width = 0, Height = 0, WindowStyle = 0 });
        _source.AddHook(WndProc);
        Registered = NativeMethods.RegisterHotKey(_source.Handle, Id, 0x4000 | 0x0002 | 0x0001, 0x4b);
        Status = Registered ? "الاختصار فعّال" : "تعذر تسجيل الاختصار؛ قد يستخدمه تطبيق آخر. افتح اللوحة من الأيقونة. (" +
            new Win32Exception(Marshal.GetLastWin32Error()).NativeErrorCode + ")";
    }

    private nint WndProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == NativeMethods.WmHotKey && wParam == Id)
        { handled = true; Pressed?.Invoke(); }
        return 0;
    }

    public void Dispose()
    {
        if (Registered) NativeMethods.UnregisterHotKey(_source.Handle, Id);
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
