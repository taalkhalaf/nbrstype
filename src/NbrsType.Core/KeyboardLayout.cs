namespace NbrsType.Core;

public enum KeyAction { Text, Shift, Backspace, Enter }
public sealed record KeyboardKey(string Id, string Label, string Text = "", KeyAction Action = KeyAction.Text, double Units = 1);
public sealed record KeyboardRow(IReadOnlyList<KeyboardKey> Keys);

public static class KeyboardLayout
{
    public static IReadOnlyList<KeyboardKey> Numbers { get; } = "1234567890".Select(c => TextKey(c.ToString())).ToArray();

    public static IReadOnlyList<KeyboardRow> Create(InputLanguage language, bool shift, bool symbols)
    {
        string[][] rows = symbols
            ? [ ["!", "@", "#", "$", "%", "^", "&", "*", "(", ")"],
                ["-", "_", "=", "+", "[", "]", "{", "}", "\\", "|"],
                ["أ", "إ", "آ", "؟", "،", "؛", ":", "\"", "'", "/", "~"] ]
            : language == InputLanguage.Arabic
                ? [ ["ض", "ص", "ث", "ق", "ف", "غ", "ع", "ه", "خ", "ح", "ج", "د"],
                    ["ش", "س", "ي", "ب", "ل", "ا", "ت", "ن", "م", "ك", "ط"],
                    ["ئ", "ء", "ؤ", "ر", "لا", "ى", "ة", "و", "ز", "ظ"] ]
                : [ "qwertyuiop".Select(c => c.ToString()).ToArray(),
                    "asdfghjkl".Select(c => c.ToString()).ToArray(),
                    "zxcvbnm".Select(c => c.ToString()).ToArray() ];
        var result = rows.Select(row => row.Select(s => TextKey(shift && !symbols && language != InputLanguage.Arabic
            ? s.ToUpperInvariant() : s)).ToList()).ToArray();
        result[0].Add(new("backspace", "⌫", Action: KeyAction.Backspace, Units: 1.5));
        result[1].Add(new("enter", "↵", Action: KeyAction.Enter, Units: 1.6));
        if (!symbols && language != InputLanguage.Arabic)
            result[2].Insert(0, new("shift", shift ? "⇧ •" : "⇧", Action: KeyAction.Shift, Units: 1.5));
        result[2].Add(TextKey(",")); result[2].Add(TextKey("."));
        return result.Select(row => new KeyboardRow(row)).ToArray();
    }

    private static KeyboardKey TextKey(string text) => new("text:" + text, text, text);
}
