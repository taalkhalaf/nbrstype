using System.Diagnostics;

namespace NbrsType.Services;

internal static class WindowsSettings
{
    internal static bool TryOpen(string page)
    {
        try
        {
            Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception) { return false; }
    }
}
