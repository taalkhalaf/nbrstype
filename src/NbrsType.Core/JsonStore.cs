using System.Text.Json;

namespace NbrsType.Core;

/// <summary>Atomic local writes; never overwrites unreadable source data.</summary>
public sealed class JsonStore(string directory)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public string DirectoryPath { get; } = Path.GetFullPath(directory);
    public event Action<string>? Warning;

    public T Load<T>(string name, Func<T> createDefault, Func<T, bool>? validate = null)
    {
        var path = GetPath(name);
        if (!File.Exists(path))
        {
            // Also covers interruption after quarantining a corrupt primary file.
            if (File.Exists(path + ".bak"))
            {
                try
                {
                    var recovered = Read<T>(path + ".bak", validate);
                    Warning?.Invoke($"استُعيد {name} من النسخة الاحتياطية لغياب الملف الأساسي.");
                    return recovered;
                }
                catch (Exception ex) when (IsStorageException(ex))
                { Warning?.Invoke($"تعذر قراءة النسخة الاحتياطية لـ {name}. استُخدمت قيم أولية."); }
            }
            return createDefault();
        }
        try { return Read<T>(path, validate); }
        catch (Exception ex) when (IsStorageException(ex))
        {
            // Preserve the damaged original before allowing future writes.
            try
            {
                File.Move(path, path + ".corrupt-" + Guid.NewGuid().ToString("N"));
            }
            catch (Exception preserveError) when (IsStorageException(preserveError))
            {
                Warning?.Invoke($"تعذر قراءة {name} أو حفظ نسخة منه. لن يُستبدل الملف غير المقروء.");
                return createDefault();
            }
            try
            {
                var recovered = Read<T>(path + ".bak", validate);
                Warning?.Invoke($"استُعيد {name} من النسخة الاحتياطية. حُفظ الملف التالف للمراجعة.");
                return recovered;
            }
            catch (Exception backupError) when (IsStorageException(backupError))
            {
                Warning?.Invoke($"تعذر قراءة {name}. استُخدمت قيم أولية مع الاحتفاظ بالملف التالف.");
                return createDefault();
            }
        }
    }

    public void Save<T>(string name, T value)
    {
        Directory.CreateDirectory(DirectoryPath);
        var path = GetPath(name);
        // Refuse to silently replace a file that became unreadable since Load.
        if (File.Exists(path)) _ = Read<T>(path, null);
        var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, value, Options);
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak", true);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static T Read<T>(string path, Func<T, bool>? validate)
    {
        using var stream = File.OpenRead(path);
        var value = JsonSerializer.Deserialize<T>(stream, Options);
        if (value is null || (validate is not null && !validate(value)))
            throw new JsonException("Invalid local data.");
        return value;
    }

    private string GetPath(string name)
    {
        if (Path.GetFileName(name) != name || string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Use a file name, not a path.", nameof(name));
        return Path.Combine(DirectoryPath, name);
    }

    private static bool IsStorageException(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException;
}
