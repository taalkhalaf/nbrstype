using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace NbrsType.Views;

internal static class WindowAppearance
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    internal static void Apply(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            var enabled = 1;
            var handle = new WindowInteropHelper(window).Handle;
            if (DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int)) != 0)
                DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
        };
    }
}
