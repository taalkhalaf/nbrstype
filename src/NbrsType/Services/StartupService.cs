using Microsoft.Win32;

namespace NbrsType.Services;

internal sealed class StartupService(string registryKey = StartupService.RunKey)
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "nbrstype";
    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(registryKey);
        var value = key?.GetValue(Name) as string;
        return registryKey == RunKey ? !string.IsNullOrWhiteSpace(value) :
            string.Equals(value, Command, StringComparison.OrdinalIgnoreCase);
    }

    private string Command
    {
        get
        {
            if (registryKey == RunKey)
            {
                using var install = Registry.CurrentUser.OpenSubKey(@"Software\nbrstype\Installer");
                if (install?.GetValue("InstallExe") is string executable && System.IO.File.Exists(executable))
                    return "\"" + executable + "\"";
            }
            return "\"" + Environment.ProcessPath + "\"";
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(registryKey, true)
            ?? throw new InvalidOperationException("تعذر فتح إعداد التشغيل التلقائي للمستخدم الحالي.");
        if (enabled) key.SetValue(Name, Command);
        else key.DeleteValue(Name, false);
    }
}
