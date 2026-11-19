using Microsoft.Win32;

namespace NbrsType.Services;

internal sealed class StartupService(string registryKey = @"Software\Microsoft\Windows\CurrentVersion\Run")
{
    private const string Name = "nbrstype";
    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(registryKey);
        return string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
    }

    private static string Command => "\"" + Environment.ProcessPath + "\"";

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(registryKey, true)
            ?? throw new InvalidOperationException("تعذر فتح إعداد التشغيل التلقائي للمستخدم الحالي.");
        if (enabled) key.SetValue(Name, Command);
        else key.DeleteValue(Name, false);
    }
}
