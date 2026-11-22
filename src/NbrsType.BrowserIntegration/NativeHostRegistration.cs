using Microsoft.Win32;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NbrsType.BrowserIntegration;

public sealed record NativeHostGrant(string ManifestPath, bool Firefox, string[] AllowedCallers);

/// <summary>Read-only discovery. 0.5.0 creates no manifests, extension IDs or browser registry keys.</summary>
public static class NativeHostRegistration
{
    public const string HostName = "com.nbrstype.keyboard";
    public const string HostExecutable = "nbrstype-browser-host.exe";
    private static readonly string[] RegistryPaths = [
        @"Software\Google\Chrome\NativeMessagingHosts\" + HostName,
        @"Software\Microsoft\Edge\NativeMessagingHosts\" + HostName,
        @"Software\Mozilla\NativeMessagingHosts\" + HostName];

    public static IReadOnlyList<NativeHostGrant> Discover(string directory)
    {
        var result = new List<NativeHostGrant>();
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        foreach (var path in RegistryPaths)
        {
            try
            {
                using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view);
                using var key = user.OpenSubKey(path);
                if (key?.GetValue(null) is not string manifest || !Path.IsPathFullyQualified(manifest) ||
                    !string.Equals(Path.GetDirectoryName(Path.GetFullPath(manifest)), Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) ||
                    !File.Exists(Path.Combine(directory, HostExecutable))) continue;
                var info = new FileInfo(manifest);
                if (!info.Exists || info.Length > 16384) continue;
                var grant = ParseManifest(File.ReadAllBytes(manifest), manifest, directory, path.Contains("Mozilla", StringComparison.Ordinal));
                if (grant is not null) result.Add(grant);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { }
        }
        return result;
    }

    public static NativeHostGrant? ParseManifest(ReadOnlyMemory<byte> bytes, string manifestPath, string directory, bool firefox)
    {
        if (bytes.Length > 16384) return null;
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
            var root = doc.RootElement;
            var names = new HashSet<string>(StringComparer.Ordinal);
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Any(p => !names.Add(p.Name))) return null;
            if (root.GetProperty("name").GetString() != HostName || root.GetProperty("type").GetString() != "stdio") return null;
            var path = root.GetProperty("path").GetString();
            if (path is null || !Path.IsPathFullyQualified(path) || !string.Equals(Path.GetFullPath(path),
                Path.GetFullPath(Path.Combine(directory, HostExecutable)), StringComparison.OrdinalIgnoreCase)) return null;
            var callers = root.GetProperty(firefox ? "allowed_extensions" : "allowed_origins");
            if (callers.ValueKind != JsonValueKind.Array || callers.GetArrayLength() is 0 or > 16) return null;
            var allowed = callers.EnumerateArray().Select(c => c.GetString()).ToArray();
            if (allowed.Any(c => c is null || !ValidCaller(c, firefox))) return null;
            return new(Path.GetFullPath(manifestPath), firefox, allowed.Select(c => c!).Distinct(StringComparer.Ordinal).ToArray());
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException) { return null; }
    }

    private static bool ValidCaller(string value, bool firefox) => firefox
        ? value.Length <= 128 && (Regex.IsMatch(value, @"^[A-Za-z0-9._-]+@[A-Za-z0-9._-]+$") ||
            Regex.IsMatch(value, @"^\{[0-9a-fA-F-]{36}\}$"))
        : Regex.IsMatch(value, @"^chrome-extension://[a-p]{32}/$");

    public static bool AuthorizeLaunch(IReadOnlyList<NativeHostGrant> grants, string[] args)
    {
        if (args.Length is < 1 or > 2) return false;
        return grants.Any(grant => grant.Firefox
            ? args.Length == 2 && string.Equals(grant.ManifestPath, args[0], StringComparison.OrdinalIgnoreCase) && grant.AllowedCallers.Contains(args[1], StringComparer.Ordinal)
            : grant.AllowedCallers.Contains(args[0], StringComparer.Ordinal) &&
                (args.Length == 1 || Regex.IsMatch(args[1], @"^--parent-window=[0-9]{1,20}$")));
    }
}
