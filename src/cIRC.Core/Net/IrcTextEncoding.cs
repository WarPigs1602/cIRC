using System.Text;

namespace CIrc.Core.Net;

/// <summary>
/// Encoding helpers for the IRC wire protocol. IRC has no mandatory charset, therefore lines are
/// decoded as UTF-8 when valid and fall back to a legacy single byte encoding otherwise.
/// </summary>
public sealed class IrcTextEncoding
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public IrcTextEncoding(string? primary = "utf-8", string? fallback = "iso-8859-1")
    {
        Primary = ResolveEncoding(primary) ?? Encoding.UTF8;
        Fallback = ResolveEncoding(fallback) ?? Latin1;
    }

    public static IrcTextEncoding Default { get; } = new();

    public static Encoding Latin1 { get; } = Encoding.Latin1;

    public Encoding Primary { get; }

    public Encoding Fallback { get; }

    private static Encoding? ResolveEncoding(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        try
        {
            return name.ToLowerInvariant() switch
            {
                "utf-8" or "utf8" => Encoding.UTF8,
                "latin1" or "iso-8859-1" or "iso8859-1" => Encoding.Latin1,
                _ => Encoding.GetEncoding(name),
            };
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Decodes a protocol line, transparently handling non UTF-8 servers.</summary>
    public string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        if (Primary.CodePage == Encoding.UTF8.CodePage)
        {
            try
            {
                return StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return Fallback.GetString(bytes);
            }
        }

        return Primary.GetString(bytes);
    }

    public byte[] Encode(string text) => Primary.GetBytes(text);

    public int GetByteCount(string text) => Primary.GetByteCount(text);
}
