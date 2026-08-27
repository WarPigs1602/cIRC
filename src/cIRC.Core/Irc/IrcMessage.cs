using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace CIrc.Core.Irc;

/// <summary>
/// Escaping/unescaping helpers for IRCv3 message tag values.
/// </summary>
public static class IrcTagCodec
{
    public static string Unescape(string value)
    {
        if (value.Length == 0 || value.IndexOf('\\') < 0)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c != '\\')
            {
                builder.Append(c);
                continue;
            }

            if (i + 1 >= value.Length)
            {
                // Lone trailing backslash is dropped per specification.
                break;
            }

            i++;
            builder.Append(value[i] switch
            {
                ':' => ';',
                's' => ' ',
                '\\' => '\\',
                'r' => '\r',
                'n' => '\n',
                var other => other,
            });
        }

        return builder.ToString();
    }

    public static string Escape(string value)
    {
        if (value.Length == 0)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length + 8);
        foreach (var c in value)
        {
            switch (c)
            {
                case ';':
                    builder.Append("\\:");
                    break;
                case ' ':
                    builder.Append("\\s");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return builder.ToString();
    }
}

/// <summary>
/// A parsed <c>nick!user@host</c> or server source prefix.
/// </summary>
public sealed class IrcPrefix : IEquatable<IrcPrefix>
{
    public IrcPrefix(string name, string? user = null, string? host = null)
    {
        Name = name;
        User = user;
        Host = host;
    }

    /// <summary>Nickname for user prefixes, server name for server prefixes.</summary>
    public string Name { get; }

    public string? User { get; }

    public string? Host { get; }

    /// <summary>True when the prefix denotes a server rather than a user.</summary>
    public bool IsServer => User is null && Host is null && Name.Contains('.');

    public string Nick => Name;

    public static IrcPrefix Parse(string raw)
    {
        var bang = raw.IndexOf('!');
        var at = raw.IndexOf('@', bang < 0 ? 0 : bang);

        if (bang > 0 && at > bang)
        {
            return new IrcPrefix(raw[..bang], raw[(bang + 1)..at], raw[(at + 1)..]);
        }

        if (bang > 0)
        {
            return new IrcPrefix(raw[..bang], raw[(bang + 1)..]);
        }

        if (at > 0)
        {
            return new IrcPrefix(raw[..at], null, raw[(at + 1)..]);
        }

        return new IrcPrefix(raw);
    }

    public string ToMask() => ToString();

    public override string ToString()
    {
        if (User is not null && Host is not null)
        {
            return $"{Name}!{User}@{Host}";
        }

        if (Host is not null)
        {
            return $"{Name}@{Host}";
        }

        if (User is not null)
        {
            return $"{Name}!{User}";
        }

        return Name;
    }

    public bool Equals(IrcPrefix? other) =>
        other is not null &&
        string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(User, other.User, StringComparison.Ordinal) &&
        string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase);

    public override bool Equals(object? obj) => Equals(obj as IrcPrefix);

    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Name);
}

/// <summary>
/// An IRC protocol message including IRCv3 message tags.
/// </summary>
public sealed class IrcMessage
{
    private static readonly IReadOnlyDictionary<string, string> EmptyTags =
        new Dictionary<string, string>(0, StringComparer.Ordinal);

    private static readonly string[] EmptyParameters = [];

    public IrcMessage(
        string command,
        IReadOnlyList<string>? parameters = null,
        IReadOnlyDictionary<string, string>? tags = null,
        IrcPrefix? prefix = null,
        string? raw = null)
    {
        Command = command.ToUpperInvariant();
        Parameters = parameters ?? EmptyParameters;
        Tags = tags ?? EmptyTags;
        Prefix = prefix;
        _raw = raw;
    }

    private string? _raw;

    public IReadOnlyDictionary<string, string> Tags { get; }

    public IrcPrefix? Prefix { get; }

    /// <summary>Upper-cased command name or three digit numeric.</summary>
    public string Command { get; }

    public IReadOnlyList<string> Parameters { get; }

    /// <summary>The original wire representation (without CR-LF) when the message was parsed.</summary>
    public string Raw => _raw ??= ToRawString();

    public bool IsNumeric => Command.Length == 3 && char.IsAsciiDigit(Command[0]);

    public int Numeric => IsNumeric ? int.Parse(Command, CultureInfo.InvariantCulture) : -1;

    public string? SourceNick => Prefix?.IsServer == false ? Prefix.Nick : null;

    public string this[int index] => GetParameter(index);

    public string GetParameter(int index) => index >= 0 && index < Parameters.Count ? Parameters[index] : string.Empty;

    public string? GetParameterOrNull(int index) => index >= 0 && index < Parameters.Count ? Parameters[index] : null;

    /// <summary>Last parameter, commonly the message text.</summary>
    public string Trailing => Parameters.Count > 0 ? Parameters[^1] : string.Empty;

    public bool HasTag(string name) => Tags.ContainsKey(name);

    public string? GetTag(string name) => Tags.TryGetValue(name, out var value) ? value : null;

    /// <summary>Value of the IRCv3 <c>server-time</c> tag, if present and valid.</summary>
    public DateTimeOffset? ServerTime =>
        Tags.TryGetValue(IrcTagNames.Time, out var raw) &&
        DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : null;

    public DateTimeOffset Timestamp => ServerTime ?? DateTimeOffset.Now;

    public string? MessageId => GetTag(IrcTagNames.MsgId);

    public string? Account => GetTag(IrcTagNames.Account);

    public string? Label => GetTag(IrcTagNames.Label);

    public string? Batch => GetTag(IrcTagNames.Batch);

    public static IrcMessage Create(string command, params string[] parameters) => new(command, parameters);

    public static IrcMessage Create(string command, IReadOnlyDictionary<string, string>? tags, params string[] parameters) =>
        new(command, parameters, tags);

    public IrcMessage WithTag(string name, string value)
    {
        var tags = new Dictionary<string, string>(Tags, StringComparer.Ordinal) { [name] = value };
        return new IrcMessage(Command, Parameters, tags, Prefix);
    }

    /// <summary>
    /// Parses a single line of IRC protocol data.
    /// </summary>
    public static bool TryParse(string? line, [NotNullWhen(true)] out IrcMessage? message)
    {
        message = null;
        if (string.IsNullOrEmpty(line))
        {
            return false;
        }

        var raw = line.TrimEnd('\r', '\n');
        var span = raw.AsSpan();
        var position = 0;

        Dictionary<string, string>? tags = null;
        if (position < span.Length && span[position] == '@')
        {
            var end = span[position..].IndexOf(' ');
            if (end < 0)
            {
                return false;
            }

            tags = ParseTags(span.Slice(position + 1, end - 1));
            position += end;
            position = SkipSpaces(span, position);
        }

        IrcPrefix? prefix = null;
        if (position < span.Length && span[position] == ':')
        {
            var end = span[position..].IndexOf(' ');
            if (end < 0)
            {
                // Prefix without a command is invalid.
                return false;
            }

            prefix = IrcPrefix.Parse(span.Slice(position + 1, end - 1).ToString());
            position += end;
            position = SkipSpaces(span, position);
        }

        if (position >= span.Length)
        {
            return false;
        }

        var commandEnd = span[position..].IndexOf(' ');
        string command;
        if (commandEnd < 0)
        {
            command = span[position..].ToString();
            position = span.Length;
        }
        else
        {
            command = span.Slice(position, commandEnd).ToString();
            position += commandEnd;
            position = SkipSpaces(span, position);
        }

        if (command.Length == 0)
        {
            return false;
        }

        var parameters = new List<string>(8);
        while (position < span.Length)
        {
            if (span[position] == ':')
            {
                parameters.Add(span[(position + 1)..].ToString());
                break;
            }

            var next = span[position..].IndexOf(' ');
            if (next < 0)
            {
                parameters.Add(span[position..].ToString());
                break;
            }

            parameters.Add(span.Slice(position, next).ToString());
            position += next;
            position = SkipSpaces(span, position);
        }

        message = new IrcMessage(command, parameters, tags, prefix, raw);
        return true;
    }

    public static IrcMessage Parse(string line) =>
        TryParse(line, out var message) ? message : throw new FormatException($"Malformed IRC message: {line}");

    private static int SkipSpaces(ReadOnlySpan<char> span, int position)
    {
        while (position < span.Length && span[position] == ' ')
        {
            position++;
        }

        return position;
    }

    private static Dictionary<string, string> ParseTags(ReadOnlySpan<char> span)
    {
        var tags = new Dictionary<string, string>(StringComparer.Ordinal);
        while (!span.IsEmpty)
        {
            var separator = span.IndexOf(';');
            var chunk = separator < 0 ? span : span[..separator];
            span = separator < 0 ? [] : span[(separator + 1)..];

            if (chunk.IsEmpty)
            {
                continue;
            }

            var equals = chunk.IndexOf('=');
            if (equals < 0)
            {
                tags[chunk.ToString()] = string.Empty;
            }
            else
            {
                var key = chunk[..equals].ToString();
                if (key.Length > 0)
                {
                    tags[key] = IrcTagCodec.Unescape(chunk[(equals + 1)..].ToString());
                }
            }
        }

        return tags;
    }

    /// <summary>
    /// Serialises the message for transmission (without the trailing CR-LF).
    /// </summary>
    public string ToRawString(bool includeTags = true)
    {
        var builder = new StringBuilder(128);

        if (includeTags && Tags.Count > 0)
        {
            builder.Append('@');
            var first = true;
            foreach (var (key, value) in Tags)
            {
                if (!first)
                {
                    builder.Append(';');
                }

                first = false;
                builder.Append(key);
                if (!string.IsNullOrEmpty(value))
                {
                    builder.Append('=').Append(IrcTagCodec.Escape(value));
                }
            }

            builder.Append(' ');
        }

        if (Prefix is not null)
        {
            builder.Append(':').Append(Prefix).Append(' ');
        }

        builder.Append(Command);

        for (var i = 0; i < Parameters.Count; i++)
        {
            var parameter = Parameters[i];
            var mustBeTrailing = parameter.Length == 0 || parameter[0] == ':' || parameter.Contains(' ');

            builder.Append(' ');
            if (mustBeTrailing || i == Parameters.Count - 1 && NeedsColon(parameter))
            {
                builder.Append(':');
            }

            builder.Append(parameter);
        }

        return builder.ToString();

        static bool NeedsColon(string parameter) =>
            parameter.Length == 0 || parameter[0] == ':' || parameter.Contains(' ');
    }

    public override string ToString() => Raw;
}
