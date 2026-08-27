using System.Globalization;
using System.Text;

namespace CIrc.Core.Text;

public enum TextRunKind
{
    Text,
    Emoji,
}

/// <summary>
/// A run of text that should be rendered with a single font, either a normal text font or an
/// emoji font. Used by front-ends to apply correct font fallback for colour emoji.
/// </summary>
public readonly record struct TextRun(string Text, TextRunKind Kind);

/// <summary>
/// Unicode aware helpers for emoji handling: grapheme cluster segmentation, emoji detection,
/// presentation normalisation and terminal column widths.
/// </summary>
public static class EmojiSupport
{
    public const char VariationSelector16 = '\uFE0F';
    public const char VariationSelector15 = '\uFE0E';
    public const char ZeroWidthJoiner = '\u200D';
    public const char CombiningKeycap = '\u20E3';

    // Codepoints with Emoji_Presentation = Yes (render as colour emoji by default).
    private static readonly (int Start, int End)[] EmojiPresentationRanges =
    [
        (0x231A, 0x231B), (0x23E9, 0x23EC), (0x23F0, 0x23F0), (0x23F3, 0x23F3),
        (0x25FD, 0x25FE), (0x2614, 0x2615), (0x2648, 0x2653), (0x267F, 0x267F),
        (0x2693, 0x2693), (0x26A1, 0x26A1), (0x26AA, 0x26AB), (0x26BD, 0x26BE),
        (0x26C4, 0x26C5), (0x26CE, 0x26CE), (0x26D4, 0x26D4), (0x26EA, 0x26EA),
        (0x26F2, 0x26F3), (0x26F5, 0x26F5), (0x26FA, 0x26FA), (0x26FD, 0x26FD),
        (0x2705, 0x2705), (0x270A, 0x270B), (0x2728, 0x2728), (0x274C, 0x274C),
        (0x274E, 0x274E), (0x2753, 0x2755), (0x2757, 0x2757), (0x2795, 0x2797),
        (0x27B0, 0x27B0), (0x27BF, 0x27BF), (0x2B1B, 0x2B1C), (0x2B50, 0x2B50),
        (0x2B55, 0x2B55), (0x1F004, 0x1F004), (0x1F0CF, 0x1F0CF), (0x1F18E, 0x1F18E),
        (0x1F191, 0x1F19A), (0x1F1E6, 0x1F1FF), (0x1F201, 0x1F201), (0x1F21A, 0x1F21A),
        (0x1F22F, 0x1F22F), (0x1F232, 0x1F236), (0x1F238, 0x1F23A), (0x1F250, 0x1F251),
        (0x1F300, 0x1F320), (0x1F32D, 0x1F335), (0x1F337, 0x1F37C), (0x1F37E, 0x1F393),
        (0x1F3A0, 0x1F3CA), (0x1F3CF, 0x1F3D3), (0x1F3E0, 0x1F3F0), (0x1F3F4, 0x1F3F4),
        (0x1F3F8, 0x1F43E), (0x1F440, 0x1F440), (0x1F442, 0x1F4FC), (0x1F4FF, 0x1F53D),
        (0x1F54B, 0x1F54E), (0x1F550, 0x1F567), (0x1F57A, 0x1F57A), (0x1F595, 0x1F596),
        (0x1F5A4, 0x1F5A4), (0x1F5FB, 0x1F64F), (0x1F680, 0x1F6C5), (0x1F6CC, 0x1F6CC),
        (0x1F6D0, 0x1F6D2), (0x1F6D5, 0x1F6D7), (0x1F6DC, 0x1F6DF), (0x1F6EB, 0x1F6EC),
        (0x1F6F4, 0x1F6FC), (0x1F7E0, 0x1F7EB), (0x1F7F0, 0x1F7F0), (0x1F90C, 0x1F93A),
        (0x1F93C, 0x1F945), (0x1F947, 0x1F9FF), (0x1FA70, 0x1FA7C), (0x1FA80, 0x1FA89),
        (0x1FA8F, 0x1FAC6), (0x1FACE, 0x1FADC), (0x1FADF, 0x1FAE9), (0x1FAF0, 0x1FAF8),
    ];

    // Extended_Pictographic codepoints that default to text presentation and need U+FE0F to
    // request the colour emoji glyph.
    private static readonly (int Start, int End)[] TextPresentationRanges =
    [
        (0x00A9, 0x00A9), (0x00AE, 0x00AE), (0x203C, 0x203C), (0x2049, 0x2049),
        (0x2122, 0x2122), (0x2139, 0x2139), (0x2194, 0x2199), (0x21A9, 0x21AA),
        (0x2328, 0x2328), (0x23CF, 0x23CF), (0x23ED, 0x23EF), (0x23F1, 0x23F2),
        (0x23F8, 0x23FA), (0x24C2, 0x24C2), (0x25AA, 0x25AB), (0x25B6, 0x25B6),
        (0x25C0, 0x25C0), (0x25FB, 0x25FC), (0x2600, 0x2604), (0x260E, 0x260E),
        (0x2611, 0x2611), (0x2618, 0x2618), (0x261D, 0x261D), (0x2620, 0x2620),
        (0x2622, 0x2623), (0x2626, 0x2626), (0x262A, 0x262A), (0x262E, 0x262F),
        (0x2638, 0x263A), (0x2640, 0x2640), (0x2642, 0x2642), (0x265F, 0x2660),
        (0x2663, 0x2663), (0x2665, 0x2666), (0x2668, 0x2668), (0x267B, 0x267B),
        (0x267E, 0x267E), (0x2692, 0x2692), (0x2694, 0x2697), (0x2699, 0x2699),
        (0x269B, 0x269C), (0x26A0, 0x26A0), (0x26A7, 0x26A7), (0x26B0, 0x26B1),
        (0x26C8, 0x26C8), (0x26CF, 0x26CF), (0x26D1, 0x26D1), (0x26D3, 0x26D3),
        (0x26E9, 0x26E9), (0x26F0, 0x26F1), (0x26F4, 0x26F4), (0x26F7, 0x26F9),
        (0x2702, 0x2702), (0x2708, 0x2709), (0x270C, 0x270D), (0x270F, 0x270F),
        (0x2712, 0x2712), (0x2714, 0x2714), (0x2716, 0x2716), (0x271D, 0x271D),
        (0x2721, 0x2721), (0x2733, 0x2734), (0x2744, 0x2744), (0x2747, 0x2747),
        (0x2763, 0x2764), (0x27A1, 0x27A1), (0x2934, 0x2935), (0x2B05, 0x2B07),
        (0x3030, 0x3030), (0x303D, 0x303D), (0x3297, 0x3297), (0x3299, 0x3299),
        (0x1F170, 0x1F171), (0x1F17E, 0x1F17F), (0x1F202, 0x1F202), (0x1F237, 0x1F237),
        (0x1F321, 0x1F321), (0x1F324, 0x1F32C), (0x1F336, 0x1F336), (0x1F37D, 0x1F37D),
        (0x1F396, 0x1F397), (0x1F399, 0x1F39B), (0x1F39E, 0x1F39F), (0x1F3CB, 0x1F3CE),
        (0x1F3D4, 0x1F3DF), (0x1F3F3, 0x1F3F3), (0x1F3F5, 0x1F3F7), (0x1F43F, 0x1F43F),
        (0x1F441, 0x1F441), (0x1F4FD, 0x1F4FD), (0x1F549, 0x1F54A), (0x1F56F, 0x1F570),
        (0x1F573, 0x1F579), (0x1F587, 0x1F587), (0x1F58A, 0x1F58D), (0x1F590, 0x1F590),
        (0x1F5A5, 0x1F5A5), (0x1F5A8, 0x1F5A8), (0x1F5B1, 0x1F5B2), (0x1F5BC, 0x1F5BC),
        (0x1F5C2, 0x1F5C4), (0x1F5D1, 0x1F5D3), (0x1F5DC, 0x1F5DE), (0x1F5E1, 0x1F5E1),
        (0x1F5E3, 0x1F5E3), (0x1F5E8, 0x1F5E8), (0x1F5EF, 0x1F5EF), (0x1F5F3, 0x1F5F3),
        (0x1F5FA, 0x1F5FA), (0x1F6CB, 0x1F6CB), (0x1F6CD, 0x1F6CF), (0x1F6E0, 0x1F6E5),
        (0x1F6E9, 0x1F6E9), (0x1F6F0, 0x1F6F0), (0x1F6F3, 0x1F6F3),
    ];

    // East Asian Wide / Fullwidth ranges (two terminal columns).
    private static readonly (int Start, int End)[] WideRanges =
    [
        (0x1100, 0x115F), (0x2E80, 0x303E), (0x3041, 0x33FF), (0x3400, 0x4DBF),
        (0x4E00, 0x9FFF), (0xA000, 0xA4CF), (0xA960, 0xA97F), (0xAC00, 0xD7A3),
        (0xF900, 0xFAFF), (0xFE10, 0xFE19), (0xFE30, 0xFE6F), (0xFF00, 0xFF60),
        (0xFFE0, 0xFFE6), (0x17000, 0x18AFF), (0x1B000, 0x1B12F), (0x1B170, 0x1B2FF),
        (0x20000, 0x2FFFD), (0x30000, 0x3FFFD),
    ];

    private static bool InRanges((int Start, int End)[] ranges, int codepoint)
    {
        var low = 0;
        var high = ranges.Length - 1;
        while (low <= high)
        {
            var mid = (low + high) / 2;
            var (start, end) = ranges[mid];
            if (codepoint < start)
            {
                high = mid - 1;
            }
            else if (codepoint > end)
            {
                low = mid + 1;
            }
            else
            {
                return true;
            }
        }

        return false;
    }

    public static bool HasEmojiPresentation(int codepoint) => InRanges(EmojiPresentationRanges, codepoint);

    public static bool HasTextPresentation(int codepoint) => InRanges(TextPresentationRanges, codepoint);

    public static bool IsExtendedPictographic(int codepoint) =>
        HasEmojiPresentation(codepoint) || HasTextPresentation(codepoint) ||
        codepoint is >= 0x1F000 and <= 0x1FAFF;

    public static bool IsSkinToneModifier(int codepoint) => codepoint is >= 0x1F3FB and <= 0x1F3FF;

    public static bool IsRegionalIndicator(int codepoint) => codepoint is >= 0x1F1E6 and <= 0x1F1FF;

    public static bool IsTagCharacter(int codepoint) => codepoint is >= 0xE0020 and <= 0xE007F;

    /// <summary>
    /// Enumerates grapheme clusters (user perceived characters), so that ZWJ sequences,
    /// skin tone modifiers and flags are never split apart.
    /// </summary>
    public static IEnumerable<string> EnumerateGraphemes(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            yield break;
        }

        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext())
        {
            yield return (string)enumerator.Current;
        }
    }

    public static int CountGraphemes(string text) => new StringInfo(text).LengthInTextElements;

    /// <summary>
    /// True when the grapheme cluster should be rendered by an emoji font.
    /// </summary>
    public static bool IsEmojiGrapheme(string grapheme)
    {
        if (string.IsNullOrEmpty(grapheme))
        {
            return false;
        }

        var hasVariationSelector16 = grapheme.Contains(VariationSelector16);
        var hasKeycap = grapheme.Contains(CombiningKeycap);

        foreach (var rune in grapheme.EnumerateRunes())
        {
            var value = rune.Value;

            if (value is VariationSelector16 or VariationSelector15 or ZeroWidthJoiner or CombiningKeycap)
            {
                continue;
            }

            if (HasEmojiPresentation(value) || IsRegionalIndicator(value) || IsSkinToneModifier(value))
            {
                return true;
            }

            if (HasTextPresentation(value) && (hasVariationSelector16 || hasKeycap))
            {
                return true;
            }

            if (hasKeycap && (value is 0x23 or 0x2A || value is >= 0x30 and <= 0x39))
            {
                return true;
            }

            if (value is >= 0x1F000 and <= 0x1FAFF)
            {
                return true;
            }
        }

        return false;
    }

    public static bool ContainsEmoji(string text)
    {
        foreach (var grapheme in EnumerateGraphemes(text))
        {
            if (IsEmojiGrapheme(grapheme))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Splits text into alternating text and emoji runs so a front-end can apply an emoji font
    /// only where required. Consecutive graphemes of the same kind are merged.
    /// </summary>
    public static IReadOnlyList<TextRun> SplitRuns(string text)
    {
        var runs = new List<TextRun>();
        if (string.IsNullOrEmpty(text))
        {
            return runs;
        }

        var builder = new StringBuilder();
        TextRunKind? currentKind = null;

        foreach (var grapheme in EnumerateGraphemes(text))
        {
            var kind = IsEmojiGrapheme(grapheme) ? TextRunKind.Emoji : TextRunKind.Text;
            if (currentKind is null)
            {
                currentKind = kind;
            }
            else if (kind != currentKind)
            {
                runs.Add(new TextRun(builder.ToString(), currentKind.Value));
                builder.Clear();
                currentKind = kind;
            }

            builder.Append(grapheme);
        }

        if (builder.Length > 0 && currentKind is not null)
        {
            runs.Add(new TextRun(builder.ToString(), currentKind.Value));
        }

        return runs;
    }

    /// <summary>
    /// Adds U+FE0F to pictographs that default to a monochrome text glyph so renderers pick the
    /// colour emoji presentation, e.g. U+2764 becomes U+2764 U+FE0F.
    /// </summary>
    public static string EnsureEmojiPresentation(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length + 4);
        var changed = false;

        foreach (var grapheme in EnumerateGraphemes(text))
        {
            if (grapheme.Contains(VariationSelector15) || grapheme.Contains(CombiningKeycap))
            {
                builder.Append(grapheme);
                continue;
            }

            var runes = grapheme.EnumerateRunes().ToArray();
            var appended = false;
            for (var i = 0; i < runes.Length; i++)
            {
                builder.Append(runes[i].ToString());
                var next = i + 1 < runes.Length ? runes[i + 1].Value : -1;
                if (HasTextPresentation(runes[i].Value) && next != VariationSelector16 && next != VariationSelector15)
                {
                    builder.Append(VariationSelector16);
                    appended = true;
                }
            }

            changed |= appended;
        }

        return changed ? builder.ToString() : text;
    }

    /// <summary>
    /// Number of terminal columns a grapheme cluster occupies (1 for normal, 2 for emoji and
    /// East Asian wide characters, 0 for combining marks and control characters).
    /// </summary>
    public static int GetGraphemeWidth(string grapheme)
    {
        if (string.IsNullOrEmpty(grapheme))
        {
            return 0;
        }

        if (IsEmojiGrapheme(grapheme))
        {
            return 2;
        }

        var width = 0;
        foreach (var rune in grapheme.EnumerateRunes())
        {
            var value = rune.Value;
            if (value is 0x200B or ZeroWidthJoiner or VariationSelector15 or VariationSelector16)
            {
                continue;
            }

            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark or UnicodeCategory.Format)
            {
                continue;
            }

            if (category is UnicodeCategory.Control)
            {
                continue;
            }

            if (width == 0)
            {
                width = InRanges(WideRanges, value) ? 2 : 1;
            }
        }

        return width;
    }

    /// <summary>Total display width of a string in terminal columns.</summary>
    public static int GetStringWidth(string text)
    {
        var width = 0;
        foreach (var grapheme in EnumerateGraphemes(text))
        {
            width += GetGraphemeWidth(grapheme);
        }

        return width;
    }

    /// <summary>
    /// Truncates text to the given column width without breaking grapheme clusters.
    /// </summary>
    public static string TruncateToWidth(string text, int maxWidth, string ellipsis = "\u2026")
    {
        if (maxWidth <= 0)
        {
            return string.Empty;
        }

        if (GetStringWidth(text) <= maxWidth)
        {
            return text;
        }

        var limit = Math.Max(0, maxWidth - GetStringWidth(ellipsis));
        var builder = new StringBuilder();
        var width = 0;
        foreach (var grapheme in EnumerateGraphemes(text))
        {
            var graphemeWidth = GetGraphemeWidth(grapheme);
            if (width + graphemeWidth > limit)
            {
                break;
            }

            builder.Append(grapheme);
            width += graphemeWidth;
        }

        return builder.Append(ellipsis).ToString();
    }

    /// <summary>
    /// Splits a UTF-8 byte limited string on grapheme boundaries, used when a message must be
    /// split across multiple PRIVMSGs without corrupting emoji sequences.
    /// </summary>
    public static IReadOnlyList<string> SplitByUtf8Length(string text, int maxBytes)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text) || maxBytes <= 0)
        {
            return result;
        }

        var builder = new StringBuilder();
        var bytes = 0;

        foreach (var grapheme in EnumerateGraphemes(text))
        {
            var graphemeBytes = Encoding.UTF8.GetByteCount(grapheme);
            if (bytes + graphemeBytes > maxBytes && builder.Length > 0)
            {
                result.Add(builder.ToString());
                builder.Clear();
                bytes = 0;
            }

            builder.Append(grapheme);
            bytes += graphemeBytes;
        }

        if (builder.Length > 0)
        {
            result.Add(builder.ToString());
        }

        return result;
    }
}
