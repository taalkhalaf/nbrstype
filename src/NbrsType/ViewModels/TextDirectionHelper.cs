using System.Globalization;
using System.Text;
using NbrsType.Core;

namespace NbrsType.ViewModels;

internal static class TextDirectionHelper
{
    internal static FlowDirection For(string text, InputLanguage fallback)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category is not (UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or
                UnicodeCategory.TitlecaseLetter or UnicodeCategory.OtherLetter or UnicodeCategory.ModifierLetter)) continue;
            return rune.Value is >= 0x0590 and <= 0x08ff or >= 0xfb1d and <= 0xfdff or >= 0xfe70 and <= 0xfeff
                ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }
        return fallback == InputLanguage.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    }
}
