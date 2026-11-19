using System.Runtime.InteropServices;

namespace NbrsType.Services;

internal sealed class ClipboardService
{
    public async Task CopyAsync(string text)
    {
        await RetryAsync(() => { Clipboard.SetText(text); return true; });
    }

    public Task<string> ReadAsync() => RetryAsync(() => Clipboard.ContainsText() ? Clipboard.GetText() : "");

    private static async Task<T> RetryAsync<T>(Func<T> action)
    {
        for (var i = 0; ; i++)
        {
            try { return action(); }
            catch (COMException) when (i < 3) { await Task.Delay(60); }
        }
    }
}
