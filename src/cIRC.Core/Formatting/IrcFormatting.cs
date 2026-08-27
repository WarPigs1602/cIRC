using System.Text;

namespace CIrc.Core.Formatting;

/// <summary>
/// IRC in-band formatting control characters.
/// </summary>
public static class IrcControlCodes
{
    public const char Bold = '\x02';
    public const char Color = '\x03';
    public const char HexColor = '\x04';
    public const char Reset = '\x0F';
    public const char Monospace = '\x11';
    public const char ReverseColor = '\x16';
    public const char Italic = '\x1D';
    public const char Strikethrough = '\x1E';
    public const char Underline = '\x1F';
    public const char CtcpDelimiter = '\x01';

    public static bool IsFormattingCharacter(char c) => c is Bold or Color or HexColor or Reset or Monospace
        or ReverseColor or Italic or Strikethrough or Underline;
}

[Flags]
public enum IrcTextStyle
{
    None = 0,
    Bold = 1 << 0,
    Italic = 1 << 1,
    Underline = 1 << 2,
    Strikethrough = 1 << 3,
    Monospace = 1 << 4,
    Reverse = 1 << 5,
}

/// <summary>
/// A run of text sharing the same visual attributes.
/// </summary>
public sealed record IrcTextSegment(
    string Text,
    IrcTextStyle Style,
    int? Foreground,
    int? Background,
    string? ForegroundHex,
    string? BackgroundHex)
{
    public bool HasColor => Foreground.HasValue || Background.HasValue || ForegroundHex is not null || BackgroundHex is not null;
}

/// <summary>
/// Parser and builder for mIRC style formatted text.
/// </summary>
public static class IrcFormatting
{
    /// <summary>The 100 entry mIRC colour palette as RGB hex strings.</summary>
    public static readonly string[] Palette =
    [
        "FFFFFF", "000000", "00007F", "009300", "FF0000", "7F0000", "9C009C", "FC7F00",
        "FFFF00", "00FC00", "009393", "00FFFF", "0000FC", "FF00FF", "7F7F7F", "D2D2D2",
        "470000", "472100", "474700", "324700", "004700", "00472C", "004747", "002747",
        "000047", "2E0047", "470047", "47002A", "740000", "743A00", "747400", "517400",
        "007400", "007449", "007474", "004074", "000074", "4B0074", "740074", "740045",
        "B50000", "B56300", "B5B500", "7DB500", "00B500", "00B571", "00B5B5", "0063B5",
        "0000B5", "7500B5", "B500B5", "B5006B", "FF0000", "FF8C00", "FFFF00", "B2FF00",
        "00FF00", "00FFA0", "00FFFF", "008CFF", "0000FF", "A500FF", "FF00FF", "FF0098",
        "FF5959", "FFB459", "FFFF71", "CFFF60", "6FFF6F", "65FFC9", "6DFFFF", "59B4FF",
        "5959FF", "C459FF", "FF66FF", "FF59BC", "FF9C9C", "FFD39C", "FFFF9C", "E2FF9C",
        "9CFF9C", "9CFFDB", "9CFFFF", "9CD3FF", "9C9CFF", "DC9CFF", "FF9CFF", "FF94D3",
        "000000", "131313", "282828", "363636", "4D4D4D", "656565", "818181", "9F9F9F",
        "BCBCBC", "E2E2E2", "FFFFFF",
    ];

    /// <summary>Colour index used by mIRC to reset to the default colour.</summary>
    public const int DefaultColor = 99;

    public static string? ColorToHex(int index) =>
        index >= 0 && index < Palette.Length ? Palette[index] : null;

    /// <summary>
    /// Splits formatted text into styled segments. Control characters are consumed.
    /// </summary>
    public static IReadOnlyList<IrcTextSegment> Parse(string text)
    {
        var segments = new List<IrcTextSegment>();
        if (string.IsNullOrEmpty(text))
        {
            return segments;
        }

        var style = IrcTextStyle.None;
        int? foreground = null;
        int? background = null;
        string? foregroundHex = null;
        string? backgroundHex = null;
        var builder = new StringBuilder(text.Length);

        void Flush()
        {
            if (builder.Length == 0)
            {
                return;
            }

            segments.Add(new IrcTextSegment(builder.ToString(), style, foreground, background, foregroundHex, backgroundHex));
            builder.Clear();
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case IrcControlCodes.Bold:
                    Flush();
                    style ^= IrcTextStyle.Bold;
                    break;
                case IrcControlCodes.Italic:
                    Flush();
                    style ^= IrcTextStyle.Italic;
                    break;
                case IrcControlCodes.Underline:
                    Flush();
                    style ^= IrcTextStyle.Underline;
                    break;
                case IrcControlCodes.Strikethrough:
                    Flush();
                    style ^= IrcTextStyle.Strikethrough;
                    break;
                case IrcControlCodes.Monospace:
                    Flush();
                    style ^= IrcTextStyle.Monospace;
                    break;
                case IrcControlCodes.ReverseColor:
                    Flush();
                    style ^= IrcTextStyle.Reverse;
                    break;
                case IrcControlCodes.Reset:
                    Flush();
                    style = IrcTextStyle.None;
                    foreground = background = null;
                    foregroundHex = backgroundHex = null;
                    break;
                case IrcControlCodes.Color:
                {
                    Flush();
                    var consumed = ReadColorCodes(text, i + 1, out var fg, out var bg);
                    if (consumed == 0)
                    {
                        foreground = background = null;
                    }
                    else
                    {
                        if (fg.HasValue)
                        {
                            foreground = fg.Value == DefaultColor ? null : fg;
                            foregroundHex = null;
                        }

                        if (bg.HasValue)
                        {
                            background = bg.Value == DefaultColor ? null : bg;
                            backgroundHex = null;
                        }
                    }

                    i += consumed;
                    break;
                }

                case IrcControlCodes.HexColor:
                {
                    Flush();
                    var consumed = ReadHexColors(text, i + 1, out var fg, out var bg);
                    if (consumed == 0)
                    {
                        foregroundHex = backgroundHex = null;
                    }
                    else
                    {
                        if (fg is not null)
                        {
                            foregroundHex = fg;
                            foreground = null;
                        }

                        if (bg is not null)
                        {
                            backgroundHex = bg;
                            background = null;
                        }
                    }

                    i += consumed;
                    break;
                }

                default:
                    builder.Append(c);
                    break;
            }
        }

        Flush();
        return segments;
    }

    private static int ReadColorCodes(string text, int start, out int? foreground, out int? background)
    {
        foreground = null;
        background = null;
        var position = start;
        var digits = 0;
        var value = 0;

        while (position < text.Length && digits < 2 && char.IsAsciiDigit(text[position]))
        {
            value = value * 10 + (text[position] - '0');
            position++;
            digits++;
        }

        if (digits == 0)
        {
            return 0;
        }

        foreground = value;

        if (position < text.Length && text[position] == ',' &&
            position + 1 < text.Length && char.IsAsciiDigit(text[position + 1]))
        {
            position++;
            digits = 0;
            value = 0;
            while (position < text.Length && digits < 2 && char.IsAsciiDigit(text[position]))
            {
                value = value * 10 + (text[position] - '0');
                position++;
                digits++;
            }

            background = value;
        }

        return position - start;
    }

    private static int ReadHexColors(string text, int start, out string? foreground, out string? background)
    {
        foreground = null;
        background = null;
        var position = start;

        if (!TryReadHex(text, ref position, out foreground))
        {
            return 0;
        }

        if (position < text.Length && text[position] == ',')
        {
            var afterComma = position + 1;
            if (TryReadHex(text, ref afterComma, out background))
            {
                position = afterComma;
            }
        }

        return position - start;

        static bool TryReadHex(string source, ref int index, out string? color)
        {
            color = null;
            if (index + 6 > source.Length)
            {
                return false;
            }

            for (var i = 0; i < 6; i++)
            {
                if (!char.IsAsciiHexDigit(source[index + i]))
                {
                    return false;
                }
            }

            color = source.Substring(index, 6).ToUpperInvariant();
            index += 6;
            return true;
        }
    }

    /// <summary>
    /// Removes all formatting control characters from the given text.
    /// </summary>
    public static string Strip(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var needsWork = false;
        foreach (var c in text)
        {
            if (IrcControlCodes.IsFormattingCharacter(c))
            {
                needsWork = true;
                break;
            }
        }

        if (!needsWork)
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var segment in Parse(text))
        {
            builder.Append(segment.Text);
        }

        return builder.ToString();
    }

    /// <summary>Wraps text in bold control characters.</summary>
    public static string Bold(string text) => $"{IrcControlCodes.Bold}{text}{IrcControlCodes.Bold}";

    public static string Italic(string text) => $"{IrcControlCodes.Italic}{text}{IrcControlCodes.Italic}";

    public static string Underline(string text) => $"{IrcControlCodes.Underline}{text}{IrcControlCodes.Underline}";

    public static string Colored(string text, int foreground, int? background = null)
    {
        var code = background.HasValue
            ? $"{IrcControlCodes.Color}{foreground:00},{background.Value:00}"
            : $"{IrcControlCodes.Color}{foreground:00}";
        return $"{code}{text}{IrcControlCodes.Reset}";
    }

    /// <summary>
    /// Translates a small set of markdown-ish shortcuts (<c>*bold*</c>, <c>_underline_</c>,
    /// <c>/italic/</c>) into IRC control codes. Escaped markers (<c>\*</c>) are preserved.
    /// </summary>
    public static string FromMarkup(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length && text[i + 1] is '*' or '_' or '/')
            {
                builder.Append(text[i + 1]);
                i++;
                continue;
            }

            builder.Append(c switch
            {
                '*' => IrcControlCodes.Bold,
                '_' => IrcControlCodes.Underline,
                _ => c,
            });
        }

        return builder.ToString();
    }
}
