using System.Globalization;
using System.Text;

namespace CIrc.Core.Sasl;

/// <summary>
/// SASLprep (RFC 4013) preparation of user names and passwords: mapping, normalisation and
/// prohibited output checks.
/// </summary>
public static class SaslPrep
{
    /// <summary>
    /// Prepares a string as a SASL "stored string". Non ASCII space characters are mapped to
    /// SPACE, zero width characters are removed and the result is normalised with NFKC.
    /// </summary>
    public static string Prepare(string value, bool allowUnassigned = true)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var builder = new StringBuilder(value.Length);

        foreach (var rune in value.EnumerateRunes())
        {
            var code = rune.Value;

            if (IsMappedToNothing(code))
            {
                continue;
            }

            if (IsNonAsciiSpace(code))
            {
                builder.Append(' ');
                continue;
            }

            if (IsProhibited(code))
            {
                throw new FormatException(
                    $"The value contains a character that SASLprep prohibits (U+{code:X4}).");
            }

            builder.Append(rune.ToString());
        }

        var normalised = builder.ToString().Normalize(NormalizationForm.FormKC);

        if (!allowUnassigned)
        {
            foreach (var rune in normalised.EnumerateRunes())
            {
                if (CharUnicodeInfo.GetUnicodeCategory(rune.ToString(), 0) == UnicodeCategory.OtherNotAssigned)
                {
                    throw new FormatException("The value contains unassigned code points.");
                }
            }
        }

        CheckBidirectional(normalised);
        return normalised;
    }

    /// <summary>Prepares a value and falls back to the original string when preparation fails.</summary>
    public static string PrepareOrOriginal(string value)
    {
        try
        {
            return Prepare(value);
        }
        catch (FormatException)
        {
            return value;
        }
    }

    private static bool IsMappedToNothing(int code) => code is
        0x00AD or 0x034F or 0x1806 or 0x180B or 0x180C or 0x180D or
        0x200B or 0x200C or 0x200D or 0x2060 or
        0xFE00 or 0xFE01 or 0xFE02 or 0xFE03 or 0xFE04 or 0xFE05 or 0xFE06 or 0xFE07 or
        0xFE08 or 0xFE09 or 0xFE0A or 0xFE0B or 0xFE0C or 0xFE0D or 0xFE0E or 0xFE0F or
        0xFEFF;

    private static bool IsNonAsciiSpace(int code) => code is
        0x00A0 or 0x1680 or 0x2000 or 0x2001 or 0x2002 or 0x2003 or 0x2004 or 0x2005 or
        0x2006 or 0x2007 or 0x2008 or 0x2009 or 0x200A or 0x200B or 0x202F or 0x205F or 0x3000;

    private static bool IsProhibited(int code)
    {
        // ASCII control characters.
        if (code is < 0x20 or 0x7F)
        {
            return true;
        }

        // Non-ASCII control characters and various prohibited blocks (RFC 3454 tables C.2.2-C.9).
        return code switch
        {
            >= 0x0080 and <= 0x009F => true,
            0x06DD or 0x070F or 0x180E or 0x200C or 0x200D or 0x2028 or 0x2029 => true,
            >= 0x2060 and <= 0x2063 => true,
            >= 0x206A and <= 0x206F => true,
            0xFEFF => true,
            >= 0xFFF9 and <= 0xFFFC => true,
            >= 0xE000 and <= 0xF8FF => true,
            >= 0xFDD0 and <= 0xFDEF => true,
            >= 0xD800 and <= 0xDFFF => true,
            >= 0xE0001 and <= 0xE007F => true,
            >= 0xF0000 and <= 0xFFFFD => true,
            >= 0x100000 and <= 0x10FFFD => true,
            _ => (code & 0xFFFE) == 0xFFFE,
        };
    }

    private static void CheckBidirectional(string value)
    {
        var hasRandAl = false;
        var hasL = false;

        foreach (var rune in value.EnumerateRunes())
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(rune.ToString(), 0);
            switch (category)
            {
                case UnicodeCategory.OtherLetter when IsRightToLeft(rune.Value):
                    hasRandAl = true;
                    break;
                case UnicodeCategory.LowercaseLetter or UnicodeCategory.UppercaseLetter
                    or UnicodeCategory.OtherLetter or UnicodeCategory.TitlecaseLetter
                    or UnicodeCategory.ModifierLetter when !IsRightToLeft(rune.Value):
                    hasL = true;
                    break;
            }
        }

        if (hasRandAl && hasL)
        {
            throw new FormatException("The value mixes right-to-left and left-to-right characters.");
        }
    }

    private static bool IsRightToLeft(int code) => code switch
    {
        >= 0x0590 and <= 0x05FF => true,
        >= 0x0600 and <= 0x06FF => true,
        >= 0x0700 and <= 0x074F => true,
        >= 0xFB1D and <= 0xFDFF => true,
        >= 0xFE70 and <= 0xFEFF => true,
        _ => false,
    };
}
