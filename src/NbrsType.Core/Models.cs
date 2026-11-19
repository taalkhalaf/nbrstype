namespace NbrsType.Core;

public sealed class AppSettings
{
    public bool StartWithWindows { get; set; }
    public bool AlwaysOnTop { get; set; }
    public double PanelLeft { get; set; } = 120;
    public double PanelTop { get; set; } = 120;
    public double PanelWidth { get; set; } = 640;
    public double PanelHeight { get; set; } = 460;

    public void Normalize()
    {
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
