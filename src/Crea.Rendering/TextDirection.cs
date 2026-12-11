namespace Crea.Rendering;

/// <summary>
/// The writing direction of a text (liferea's common_get_text_direction): that of its first
/// strongly directed character. liferea asked FriBidi; Crea treats letters of the right-to-left
/// scripts (Hebrew, Arabic, Syriac, Thaana, N'Ko, Samaritan, Mandaic and their presentation forms)
/// as right-to-left and every other letter as left-to-right.
/// </summary>
public static class TextDirection
{
    /// <summary>"rtl" or "ltr" for a text; "ltr" when it has no letter.</summary>
    /// <param name="text">The text, or null.</param>
    /// <returns>The direction.</returns>
    public static string Of(string? text)
    {
        if (text is null)
        {
            return "ltr";
        }

        foreach (System.Text.Rune rune in text.EnumerateRunes())
        {
            if (IsRightToLeft(rune.Value))
            {
                return "rtl";
            }

            if (System.Text.Rune.IsLetter(rune))
            {
                return "ltr";
            }
        }

        return "ltr";
    }

    /// <summary>
    /// The direction of an item (liferea's item_get_text_direction): from its title, else its
    /// description's text. liferea looked at the description's markup, so the first "letter" was
    /// that of a tag and an untitled right-to-left item read left-to-right.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="description">The description (HTML).</param>
    /// <returns>The direction.</returns>
    public static string OfItem(string? title, string? description) =>
        !string.IsNullOrEmpty(title) ? Of(title) : Of(description is null ? null : Crea.Core.Markup.Xhtml.Unhtmlize(description));

    private static bool IsRightToLeft(int codePoint) =>
        codePoint is >= 0x0590 and <= 0x08FF
            or >= 0xFB1D and <= 0xFDFF
            or >= 0xFE70 and <= 0xFEFF
            or >= 0x10800 and <= 0x10FFF
            or >= 0x1E800 and <= 0x1EFFF;
}
