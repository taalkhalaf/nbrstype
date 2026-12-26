namespace NbrsType.Core;

public enum KeyAction
{
    Text,
    Shift,
    Ctrl,
    Alt,
    Win,
    Backspace,
    Enter,
    Tab,
    Escape,
    Delete,
    ArrowUp,
    ArrowDown,
    ArrowLeft,
    ArrowRight,
    Home,
    End,
    PageUp,
    PageDown,
    Copy,
    Cut,
    Paste,
    SelectAll,
    Undo
}

public enum KeyboardMode { Letters, Symbols, Control }

public sealed record KeyboardKey(
    string Id,
    string Label,
    string Text = "",
    KeyAction Action = KeyAction.Text,
    double Units = 1,
    bool IsActive = false);

public sealed record KeyboardRow(IReadOnlyList<KeyboardKey> Keys);

public static class KeyboardLayout
{
    public static IReadOnlyList<KeyboardKey> Numbers { get; } =
        new[] { "ذ", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" }.Select(TextKey).ToArray();

    public static IReadOnlyList<KeyboardRow> Create(InputLanguage language, bool shift, bool symbols)
        => Create(language, shift, symbols ? KeyboardMode.Symbols : KeyboardMode.Letters);

    public static IReadOnlyList<KeyboardRow> Create(
        InputLanguage language,
        bool shift,
        KeyboardMode mode,
        bool ctrl = false,
        bool alt = false,
        bool win = false)
    {
        if (mode == KeyboardMode.Control)
            return CreateControlLayout(shift, ctrl, alt, win);

        if (mode == KeyboardMode.Symbols)
            return CreateSymbolsLayout();

        if (language == InputLanguage.Arabic)
            return shift ? CreateArabicShiftLayout() : CreateArabicLayout();

        return CreateEnglishLayout(shift);
    }

    private static IReadOnlyList<KeyboardRow> CreateArabicLayout()
    {
        string[][] rows =
        [
            ["ض", "ص", "ث", "ق", "ف", "غ", "ع", "ه", "خ", "ح", "ج", "د"],
            ["ش", "س", "ي", "ب", "ل", "ا", "ت", "ن", "م", "ك", "ط"],
            ["ئ", "ء", "ؤ", "ر", "لا", "ى", "ة", "و", "ز", "ظ"]
        ];
        var result = rows.Select(row => row.Select(TextKey).ToList()).ToArray();
        result[0].Add(new("backspace", "⌫", Action: KeyAction.Backspace, Units: 1.5));
        result[1].Add(new("enter", "↵", Action: KeyAction.Enter, Units: 1.6));
        result[2].Insert(0, new("shift", "⇧", Action: KeyAction.Shift, Units: 1.3));
        result[2].Add(TextKey("،"));
        result[2].Add(TextKey("."));
        return result.Select(row => new KeyboardRow(row)).ToArray();
    }

    private static IReadOnlyList<KeyboardRow> CreateArabicShiftLayout()
    {
        KeyboardKey[] row0 =
        [
            MarkKey("ـَ", "َ"), MarkKey("ـً", "ً"), MarkKey("ـُ", "ُ"), MarkKey("ـٌ", "ٌ"),
            MarkKey("ـِ", "ِ"), MarkKey("ـٍ", "ٍ"), MarkKey("ـْ", "ْ"), MarkKey("ـّ", "ّ"),
            TextKey("ـ"), TextKey("؛"), TextKey("؟"), TextKey("«"),
            new("backspace", "⌫", Action: KeyAction.Backspace, Units: 1.5)
        ];
        KeyboardKey[] row1 =
        [
            TextKey("أ"), TextKey("إ"), TextKey("آ"), TextKey("ء"),
            TextKey("ؤ"), TextKey("ئ"), TextKey("ة"), TextKey("ى"),
            TextKey("لا"), TextKey("لأ"), TextKey("لإ"),
            new("enter", "↵", Action: KeyAction.Enter, Units: 1.6)
        ];
        KeyboardKey[] row2 =
        [
            new("shift", "⇧ •", Action: KeyAction.Shift, Units: 1.3, IsActive: true),
            TextKey("لآ"), TextKey("»"), TextKey("“"), TextKey("”"),
            TextKey("("), TextKey(")"), TextKey("["), TextKey("]"),
            TextKey("-"), TextKey("_"), TextKey("،"), TextKey(".")
        ];
        return [new KeyboardRow(row0), new KeyboardRow(row1), new KeyboardRow(row2)];
    }

    private static IReadOnlyList<KeyboardRow> CreateEnglishLayout(bool shift)
    {
        string[][] rows =
        [
            "qwertyuiop".Select(c => c.ToString()).ToArray(),
            "asdfghjkl".Select(c => c.ToString()).ToArray(),
            "zxcvbnm".Select(c => c.ToString()).ToArray()
        ];
        var result = rows.Select(row => row.Select(s => TextKey(shift ? s.ToUpperInvariant() : s)).ToList()).ToArray();
        result[0].Add(new("backspace", "⌫", Action: KeyAction.Backspace, Units: 1.5));
        result[1].Add(new("enter", "↵", Action: KeyAction.Enter, Units: 1.6));
        result[2].Insert(0, new("shift", shift ? "⇧ •" : "⇧", Action: KeyAction.Shift, Units: 1.5, IsActive: shift));
        result[2].Add(TextKey(","));
        result[2].Add(TextKey("."));
        return result.Select(row => new KeyboardRow(row)).ToArray();
    }

    private static IReadOnlyList<KeyboardRow> CreateSymbolsLayout()
    {
        string[][] rows =
        [
            ["!", "@", "#", "$", "%", "^", "&", "*", "(", ")"],
            ["-", "_", "=", "+", "[", "]", "{", "}", "\\", "|"],
            ["أ", "إ", "آ", "؟", "،", "؛", ":", "\"", "'", "/", "~"]
        ];
        var result = rows.Select(row => row.Select(TextKey).ToList()).ToArray();
        result[0].Add(new("backspace", "⌫", Action: KeyAction.Backspace, Units: 1.5));
        result[1].Add(new("enter", "↵", Action: KeyAction.Enter, Units: 1.6));
        result[2].Add(TextKey(","));
        result[2].Add(TextKey("."));
        return result.Select(row => new KeyboardRow(row)).ToArray();
    }

    private static IReadOnlyList<KeyboardRow> CreateControlLayout(bool shift, bool ctrl, bool alt, bool win)
    {
        KeyboardKey[] row0 =
        [
            new("esc", "Esc", Action: KeyAction.Escape, Units: 1.0),
            new("tab", "Tab ⇥", Action: KeyAction.Tab, Units: 1.2),
            new("select-all", "تحديد الكل", Action: KeyAction.SelectAll, Units: 1.6),
            new("copy", "نسخ", Action: KeyAction.Copy, Units: 1.1),
            new("cut", "قص", Action: KeyAction.Cut, Units: 1.1),
            new("paste", "لصق", Action: KeyAction.Paste, Units: 1.1),
            new("undo", "تراجع", Action: KeyAction.Undo, Units: 1.2),
            new("backspace", "⌫", Action: KeyAction.Backspace, Units: 1.7)
        ];
        KeyboardKey[] row1 =
        [
            new("home", "Home", Action: KeyAction.Home, Units: 1.25),
            new("end", "End", Action: KeyAction.End, Units: 1.25),
            new("pgup", "PgUp", Action: KeyAction.PageUp, Units: 1.25),
            new("pgdn", "PgDn", Action: KeyAction.PageDown, Units: 1.25),
            new("delete", "Del", Action: KeyAction.Delete, Units: 1.25),
            new("arrow-up", "↑", Action: KeyAction.ArrowUp, Units: 1.25),
            new("enter", "↵", Action: KeyAction.Enter, Units: 2.5)
        ];
        KeyboardKey[] row2 =
        [
            new("ctrl", ctrl ? "Ctrl •" : "Ctrl", Action: KeyAction.Ctrl, Units: 1.25, IsActive: ctrl),
            new("shift", shift ? "Shift •" : "Shift", Action: KeyAction.Shift, Units: 1.25, IsActive: shift),
            new("alt", alt ? "Alt •" : "Alt", Action: KeyAction.Alt, Units: 1.25, IsActive: alt),
            new("win", win ? "Win •" : "Win", Action: KeyAction.Win, Units: 1.25, IsActive: win),
            new("arrow-left", "←", Action: KeyAction.ArrowLeft, Units: 1.25),
            new("arrow-down", "↓", Action: KeyAction.ArrowDown, Units: 1.25),
            new("arrow-right", "→", Action: KeyAction.ArrowRight, Units: 1.25),
            new("spacer-enter", "", Action: KeyAction.Text, Units: 1.25)
        ];
        return [new KeyboardRow(row0), new KeyboardRow(row1), new KeyboardRow(row2)];
    }

    private static KeyboardKey TextKey(string text) => new("text:" + text, text, text);
    private static KeyboardKey MarkKey(string label, string text) => new("text:" + text, label, text);
}
