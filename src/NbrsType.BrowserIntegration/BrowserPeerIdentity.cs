using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace NbrsType.BrowserIntegration;

public sealed record BrowserPeer(int HostProcessId, int BrowserProcessId);

public static class BrowserPeerIdentity
{
    public static string PipeName(string directory)
    {
        var identity = WindowsIdentity.GetCurrent().User?.Value ?? throw new InvalidOperationException("Missing Windows SID");
        var key = identity + "|" + Process.GetCurrentProcess().SessionId + "|" + Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)).ToUpperInvariant();
        return "nbrstype.browser.v1." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32];
    }

    public static bool MatchesProcess(int processId, string executable)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.SessionId == Process.GetCurrentProcess().SessionId && !process.HasExited &&
                string.Equals(process.MainModule?.FileName, Path.GetFullPath(executable), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    public static BrowserPeer? AuthenticateClient(NamedPipeServerStream pipe, string directory)
    {
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var client) ||
            !MatchesProcess((int)client, Path.Combine(directory, NativeHostRegistration.HostExecutable))) return null;
        // CurrentUserOnly is supplemented by an explicit impersonated SID check.
        var currentSid = WindowsIdentity.GetCurrent().User?.Value;
        string? peerSid = null;
        pipe.RunAsClient(() => peerSid = WindowsIdentity.GetCurrent().User?.Value);
        if (currentSid is null || peerSid != currentSid) return null;
        var browser = FindBrowserAncestor((int)client);
        return browser is null ? null : new((int)client, browser.Value);
    }

    public static bool AuthenticateServer(NamedPipeClientStream pipe, string directory) =>
        GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) && MatchesProcess((int)server, Path.Combine(directory, "nbrs.Type.exe"));

    // Compare the full registered browser image path, not its process name or a caller-supplied PID.
    // This is defense in depth within the current Windows user, not an anti-malware boundary.
    public static int? FindBrowserAncestor(int processId)
    {
        using var snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot.IsInvalid) return null;
        var parents = new Dictionary<int, int>();
        var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
        if (Process32First(snapshot, ref entry))
            do { parents[(int)entry.ProcessId] = (int)entry.ParentProcessId; } while (Process32Next(snapshot, ref entry));
        var paths = RegisteredBrowserPaths();
        for (var depth = 0; depth < 4 && parents.TryGetValue(processId, out processId); depth++)
            if (paths.Any(path => MatchesProcess(processId, path))) return processId;
        return null;
    }

    private static HashSet<string> RegisteredBrowserPaths()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        foreach (var exe in new[] { "chrome.exe", "msedge.exe", "brave.exe", "firefox.exe" })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
            if (key?.GetValue(null) is string path && Path.IsPathFullyQualified(path.Trim('"')))
                result.Add(Path.GetFullPath(path.Trim('"')));
        }
        return result;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size, Usage, ProcessId;
        public nuint DefaultHeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(SafeFileHandle snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(SafeFileHandle snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
}
