using System.Text.Json;
using NbrsType.Core;

var failed = 0;
var passed = 0;
void Check(string name, Action action)
{
    try { action(); Console.WriteLine("PASS " + name); passed++; }
    catch (Exception ex) { Console.WriteLine("FAIL " + name + ": " + ex.Message); failed++; }
}
void Expect(bool condition) { if (!condition) throw new InvalidOperationException("Assertion failed"); }
var root = Path.Combine(Path.GetTempPath(), "nbrstype-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    Check("Arabic regional and layout variants", () =>
    {
        Expect(KeyboardLayoutPolicy.LanguageOf(0x04010401) == InputLanguage.Arabic);
        Expect(KeyboardLayoutPolicy.LanguageOf(0x04010409) == InputLanguage.English);
        Expect(KeyboardLayoutPolicy.LanguageOf(0x00000801) == InputLanguage.Arabic);
        Expect(KeyboardLayoutPolicy.LanguageOf(0x00000809) == InputLanguage.English);
    });
    Check("Toggle uses installed HKL including variant", () =>
    {
        nint[] layouts = [0x00010401, 0x00000809, 0x040c];
        Expect(KeyboardLayoutPolicy.SelectNext(0x0409, layouts) == layouts[0]);
        Expect(KeyboardLayoutPolicy.SelectNext(0x0801, layouts) == layouts[1]);
        Expect(KeyboardLayoutPolicy.SelectNext(0x040c, layouts) == layouts[1]);
        Expect(KeyboardLayoutPolicy.SelectNext(0x0409, [0x0409]) == 0);
    });
    Check("Settings defaults and normalization", () =>
    {
        var settings = new AppSettings { PanelWidth = double.NaN, PanelHeight = -100, PanelTop = double.PositiveInfinity };
        settings.Normalize();
        Expect(!settings.StartWithWindows && !settings.AlwaysOnTop && settings.PanelWidth == 640 &&
               settings.PanelHeight == 360 && settings.PanelTop == 120);
    });
    var store = new JsonStore(root);
    Check("Settings survive reload", () =>
    {
        store.Save("settings.json", new AppSettings { PanelLeft = -720, PanelTop = 50, PanelWidth = 800, AlwaysOnTop = true });
        var loaded = new JsonStore(root).Load("settings.json", () => new AppSettings());
        Expect(loaded.PanelLeft == -720 && loaded.PanelTop == 50 && loaded.PanelWidth == 800 && loaded.AlwaysOnTop);
    });
    Check("Snippet add edit delete survive reload with Arabic and newlines", () =>
    {
        var id = Guid.NewGuid();
        var items = new List<Snippet> { new(id, "تحية", "مرحبًا\nHello 👋", DateTimeOffset.UtcNow) };
        store.Save("snippets.json", items);
        var loaded = store.Load("snippets.json", () => new List<Snippet>());
        Expect(loaded.Single().Content == items[0].Content && loaded[0].Id == id);
        items[0] = items[0] with { Content = "تم التعديل" }; store.Save("snippets.json", items);
        Expect(store.Load("snippets.json", () => new List<Snippet>())[0].Content == "تم التعديل");
        store.Save("snippets.json", new List<Snippet>());
        Expect(store.Load("snippets.json", () => new List<Snippet>()).Count == 0);
    });
    Check("Atomic replacement keeps previous version as backup", () =>
    {
        store.Save("counter.json", 1); store.Save("counter.json", 2);
        Expect(File.ReadAllText(Path.Combine(root, "counter.json.bak")).Trim() == "1");
        Expect(store.Load("counter.json", () => 0) == 2);
        Expect(Directory.GetFiles(root, "*.tmp-*").Length == 0);
    });
    Check("Corruption recovers backup and preserves original", () =>
    {
        File.WriteAllText(Path.Combine(root, "counter.json"), "{damaged");
        var warnings = new List<string>(); store.Warning += warnings.Add;
        Expect(store.Load("counter.json", () => 0) == 1);
        Expect(warnings.Count == 1 && Directory.GetFiles(root, "counter.json.corrupt-*").Length == 1);
        Expect(new JsonStore(root).Load("counter.json", () => 0) == 1);
        store.Save("counter.json", 3); Expect(store.Load("counter.json", () => 0) == 3);
    });
    Check("Invalid schema and null use defaults", () =>
    {
        File.WriteAllText(Path.Combine(root, "bad.json"), "null");
        Expect(store.Load("bad.json", () => new List<Snippet>()).Count == 0);
        File.WriteAllText(Path.Combine(root, "invalid.json"), "[-1]");
        Expect(store.Load("invalid.json", () => new List<int>(), xs => xs.All(n => n > 0)).Count == 0);
    });
    Check("Failed save leaves previous file intact", () =>
    {
        store.Save("locked.json", 5);
        using (File.Open(Path.Combine(root, "locked.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            try { store.Save("locked.json", 6); throw new InvalidOperationException("Expected IO failure"); }
            catch (IOException) { }
        }
        Expect(store.Load("locked.json", () => 0) == 5);
    });
    Check("Path traversal rejected", () =>
    {
        try { store.Save("../escape.json", 1); throw new InvalidOperationException("Expected rejection"); }
        catch (ArgumentException) { }
    });
    Check("Unreadable existing JSON cannot be silently overwritten", () =>
    {
        var path = Path.Combine(root, "unreadable.json");
        File.WriteAllText(path, "invalid");
        try { store.Save("unreadable.json", 2); throw new InvalidOperationException("Expected rejection"); }
        catch (JsonException) { }
        Expect(File.ReadAllText(path) == "invalid");
    });
}
finally { Directory.Delete(root, true); }
Console.WriteLine($"{passed} passed; {failed} failed.");
return failed == 0 ? 0 : 1;
