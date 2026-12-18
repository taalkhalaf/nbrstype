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
    Check("0.4 settings upgrade keeps preferences and defaults browser integration off", () =>
    {
        File.WriteAllText(Path.Combine(root, "v040.json"), "{\"StartWithWindows\":true,\"KeyboardFloating\":false,\"KeyboardShortcut\":\"Ctrl+Alt+J\",\"BubbleX\":-420}");
        var settings = store.Load("v040.json", () => new AppSettings());
        Expect(!settings.BrowserIntegrationEnabled && settings.StartWithWindows && !settings.KeyboardFloating && settings.BubbleX == -420);
        settings.BrowserIntegrationEnabled = true; store.Save("v040.json", settings);
        var restored = new JsonStore(root).Load("v040.json", () => new AppSettings());
        Expect(restored.BrowserIntegrationEnabled && restored.StartWithWindows && restored.KeyboardShortcut == "Ctrl+Alt+J");
    });
    Check("Keyboard distribution, one-shot Shift, Arabic lam-alef and symbols", () =>
    {
        var english = KeyboardLayout.Create(InputLanguage.English, false, false);
        Expect(english.Count == 3 && english[0].Keys[0].Text == "q" && english[1].Keys[0].Text == "a");
        Expect(english[2].Keys[0].Action == KeyAction.Shift && english[0].Keys.Last().Action == KeyAction.Backspace);
        Expect(english[1].Keys.Last().Action == KeyAction.Enter && KeyboardLayout.Numbers.Count == 10);
        Expect(KeyboardLayout.Create(InputLanguage.English, true, false)[0].Keys[0].Text == "Q");
        Expect(KeyboardLayout.Create(InputLanguage.Arabic, false, false)[2].Keys.Any(k => k.Text == "لا"));
        Expect(KeyboardLayout.Create(InputLanguage.Arabic, false, false)[2].Keys.Any(k => k.Text == "ذ"));
        Expect(KeyboardLayout.Create(InputLanguage.Arabic, false, false)[2].Keys.Any(k => k.Text == "،"));
        Expect(KeyboardLayout.Create(InputLanguage.Arabic, true, false)[0].Keys.Any(k => k.Text == "َ"));
        Expect(KeyboardLayout.Create(InputLanguage.Arabic, true, false)[1].Keys.Any(k => k.Text == "أ"));
        Expect(KeyboardLayout.Create(InputLanguage.English, false, true)[0].Keys.Any(k => k.Text == "@"));
        var control = KeyboardLayout.Create(InputLanguage.Arabic, true, KeyboardMode.Control, ctrl: true);
        Expect(control.Count == 3);
        Expect(control[0].Keys.Any(k => k.Action == KeyAction.Copy));
        Expect(control[1].Keys.Any(k => k.Action == KeyAction.ArrowUp));
        Expect(control[2].Keys.First(k => k.Action == KeyAction.Ctrl).IsActive);
        Expect(control[2].Keys.First(k => k.Action == KeyAction.Shift).IsActive);
        Expect(!control[2].Keys.First(k => k.Action == KeyAction.Alt).IsActive);
    });
    Check("New profiles float and 0.2 saved docked mode is preserved", () =>
    {
        File.WriteAllText(Path.Combine(root, "legacy.json"), "{\"PanelLeft\":180,\"PanelWidth\":800,\"AlwaysOnTop\":false}");
        var settings = store.Load("legacy.json", () => new AppSettings());
        Expect(settings.KeyboardFloating && settings.KeepKeyboardVisible && settings.ShowNumberRow &&
            settings.KeyboardScale == 1 && settings.KeyboardShortcut == "Ctrl+Alt+K" && settings.PanelLeft == 180 && settings.PanelWidth == 800);
        settings.KeyboardFloating = false; settings.KeyboardScale = 1.2; settings.ShowNumberRow = false; settings.KeyboardShortcut = "Ctrl+Alt+J";
        settings.BubbleX = -300; settings.BubbleY = 120;
        store.Save("legacy.json", settings);
        var reloaded = new JsonStore(root).Load("legacy.json", () => new AppSettings());
        Expect(!reloaded.KeyboardFloating && reloaded.KeyboardScale == 1.2 && !reloaded.ShowNumberRow &&
            reloaded.KeyboardShortcut == "Ctrl+Alt+J" && reloaded.BubbleX == -300 && reloaded.BubbleY == 120);
    });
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
