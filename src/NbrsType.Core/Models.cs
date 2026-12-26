namespace NbrsType.Core;

public sealed class AppSettings
{
    public bool BrowserIntegrationEnabled { get; set; }
    public bool StartWithWindows { get; set; }
    public bool AlwaysOnTop { get; set; }
    public bool KeyboardFloating { get; set; } = true;
    public bool ReplaceWindowsIndicator { get; set; }
    public int? BubbleX { get; set; }
    public int? BubbleY { get; set; }
    public bool ShowNumberRow { get; set; } = true;
    public bool KeepKeyboardVisible { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;
    public double KeyboardScale { get; set; } = 1;
    public string KeyboardShortcut { get; set; } = "Ctrl+Alt+K";
    public double PanelLeft { get; set; } = 120;
    public double PanelTop { get; set; } = 120;
    public double PanelWidth { get; set; } = 640;
    public double PanelHeight { get; set; } = 460;

    public void Normalize()
    {
        KeyboardScale = double.IsFinite(KeyboardScale) ? Math.Clamp(KeyboardScale, 0.8, 1.4) : 1;
        if (!new[] { "Ctrl+Alt+K", "Ctrl+Alt+J", "Ctrl+Alt+Space" }.Contains(KeyboardShortcut))
            KeyboardShortcut = "Ctrl+Alt+K";
        PanelWidth = double.IsFinite(PanelWidth) ? Math.Clamp(PanelWidth, 480, 2400) : 640;
        PanelHeight = double.IsFinite(PanelHeight) ? Math.Clamp(PanelHeight, 360, 1600) : 460;
        if (!double.IsFinite(PanelLeft)) PanelLeft = 120;
        if (!double.IsFinite(PanelTop)) PanelTop = 120;
    }
}

public sealed record Snippet(Guid Id, string Title, string Content, DateTimeOffset UpdatedAt);

public enum InputLanguage { Other, Arabic, English }

public static class KeyboardLayoutPolicy
{
    // PRIMARYLANGID: accepts every Arabic/English region and installed variant.
    public static InputLanguage LanguageOf(nint layout) => ((long)layout & 0x3ff) switch
    {
        0x01 => InputLanguage.Arabic,
        0x09 => InputLanguage.English,
        _ => InputLanguage.Other
    };

    public static nint SelectNext(nint current, IReadOnlyList<nint> installed)
    {
        var desired = LanguageOf(current) == InputLanguage.English
            ? InputLanguage.Arabic : InputLanguage.English;
        return installed.FirstOrDefault(layout => LanguageOf(layout) == desired);
    }

    public static string Label(nint layout) => LanguageOf(layout) switch
    {
        InputLanguage.Arabic => "ع",
        InputLanguage.English => "EN",
        _ => "—"
    };
}
