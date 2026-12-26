using System.IO;

namespace NbrsType.Services;

/// <summary>Writes diagnostic lifecycle and error events to the local logs\ folder without recording keystrokes or field text.</summary>
internal static class AppLogger
{
    private static readonly object Sync = new();
    private static string? _logFile;

    internal static void Initialize(string baseDirectory)
    {
        try
        {
            var logsDir = Path.Combine(baseDirectory, "logs");
            Directory.CreateDirectory(logsDir);
            _logFile = Path.Combine(logsDir, "nbrs.Type.log");
        }
        catch (Exception)
        {
            _logFile = null;
        }
    }

    internal static void Info(string message) => Write("INFO", message);

    internal static void Error(string context, Exception? exception = null)
    {
        var detail = exception is null ? context : $"{context}: {exception.GetType().Name}: {exception.Message}";
        Write("ERROR", detail);
    }

    private static void Write(string level, string message)
    {
        if (string.IsNullOrEmpty(_logFile)) return;
        try
        {
            var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{level}] {message}{Environment.NewLine}";
            lock (Sync) File.AppendAllText(_logFile, line, System.Text.Encoding.UTF8);
        }
        catch (Exception)
        {
            // Logging must never crash or block the keyboard UI.
        }
    }
}
