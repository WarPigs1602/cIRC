using System.Globalization;

namespace CIrc.Core.Irc;

/// <summary>
/// Case mapping used when comparing nicknames and channel names.
/// </summary>
public enum IrcCaseMapping
{
    Ascii,
    Rfc1459,
    Rfc1459Strict,
}

/// <summary>
/// Comparer that honours the server advertised CASEMAPPING.
/// </summary>
public sealed class IrcNameComparer : IEqualityComparer<string>, IComparer<string>
{
    public static readonly IrcNameComparer Ascii = new(IrcCaseMapping.Ascii);
    public static readonly IrcNameComparer Rfc1459 = new(IrcCaseMapping.Rfc1459);
    public static readonly IrcNameComparer Rfc1459Strict = new(IrcCaseMapping.Rfc1459Strict);

    private IrcNameComparer(IrcCaseMapping mapping) => Mapping = mapping;

    public IrcCaseMapping Mapping { get; }

    public static IrcNameComparer For(IrcCaseMapping mapping) => mapping switch
    {
        IrcCaseMapping.Rfc1459 => Rfc1459,
        IrcCaseMapping.Rfc1459Strict => Rfc1459Strict,
        _ => Ascii,
    };

    public char ToLower(char c) => c switch
    {
        >= 'A' and <= 'Z' => (char)(c + 32),
        '[' when Mapping != IrcCaseMapping.Ascii => '{',
        ']' when Mapping != IrcCaseMapping.Ascii => '}',
        '\\' when Mapping != IrcCaseMapping.Ascii => '|',
        '~' when Mapping == IrcCaseMapping.Rfc1459 => '^',
        _ => c,
    };

    public string ToLower(string value)
    {
        Span<char> buffer = value.Length <= 128 ? stackalloc char[value.Length] : new char[value.Length];
        for (var i = 0; i < value.Length; i++)
        {
            buffer[i] = ToLower(value[i]);
        }

        return new string(buffer);
    }

    public bool Equals(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return true;
        }

        if (x is null || y is null || x.Length != y.Length)
        {
            return false;
        }

        for (var i = 0; i < x.Length; i++)
        {
            if (ToLower(x[i]) != ToLower(y[i]))
            {
                return false;
            }
        }

        return true;
    }

    public int GetHashCode(string obj)
    {
        var hash = new HashCode();
        foreach (var c in obj)
        {
            hash.Add(ToLower(c));
        }

        return hash.ToHashCode();
    }

    public int Compare(string? x, string? y)
    {
        if (x is null)
        {
            return y is null ? 0 : -1;
        }

        if (y is null)
        {
            return 1;
        }

        var length = Math.Min(x.Length, y.Length);
        for (var i = 0; i < length; i++)
        {
            var difference = ToLower(x[i]) - ToLower(y[i]);
            if (difference != 0)
            {
                return difference;
            }
        }

        return x.Length - y.Length;
    }
}

/// <summary>
/// A channel membership prefix, e.g. mode <c>o</c> rendered as <c>@</c>.
/// </summary>
public readonly record struct IrcChannelPrefix(char Mode, char Symbol);

/// <summary>
/// Parsed RPL_ISUPPORT (005) state of a connection.
/// </summary>
public sealed class IrcIsupport
{
    private readonly Dictionary<string, string?> _tokens = new(StringComparer.OrdinalIgnoreCase);
    private List<IrcChannelPrefix> _prefixes = [.. DefaultPrefixes];

    private static readonly IrcChannelPrefix[] DefaultPrefixes =
    [
        new('o', '@'),
        new('v', '+'),
    ];

    public IReadOnlyDictionary<string, string?> Tokens => _tokens;

    public IReadOnlyList<IrcChannelPrefix> Prefixes => _prefixes;

    public IrcCaseMapping CaseMapping { get; private set; } = IrcCaseMapping.Rfc1459;

    public IrcNameComparer Comparer { get; private set; } = IrcNameComparer.Rfc1459;

    public string? NetworkName => Get("NETWORK");

    public string ChannelPrefixes => Get("CHANTYPES") ?? "#&";

    public string StatusMessagePrefixes => Get("STATUSMSG") ?? string.Empty;

    /// <summary>Type A channel modes: always take a parameter and manage a list.</summary>
    public string ListModes { get; private set; } = "beI";

    /// <summary>Type B channel modes: always take a parameter.</summary>
    public string ParameterModes { get; private set; } = "k";

    /// <summary>Type C channel modes: take a parameter only when set.</summary>
    public string SettingModes { get; private set; } = "l";

    /// <summary>Type D channel modes: never take a parameter.</summary>
    public string FlagModes { get; private set; } = "imnpst";

    public int NickLength => GetInt("NICKLEN") ?? 9;

    public int ChannelNameLength => GetInt("CHANNELLEN") ?? 200;

    public int TopicLength => GetInt("TOPICLEN") ?? 390;

    public int KickLength => GetInt("KICKLEN") ?? 255;

    public int AwayLength => GetInt("AWAYLEN") ?? 200;

    public int UserLength => GetInt("USERLEN") ?? 10;

    public int HostLength => GetInt("HOSTLEN") ?? 64;

    public int LineLength => GetInt("LINELEN") ?? 512;

    public int MaxModesPerCommand => GetInt("MODES") ?? 3;

    public int MonitorLimit => GetInt("MONITOR") ?? 0;

    public bool SupportsMonitor => _tokens.ContainsKey("MONITOR");

    public int WatchLimit => GetInt("WATCH") ?? 0;

    public bool SupportsWhoX => _tokens.ContainsKey("WHOX");

    public bool SupportsSafeList => _tokens.ContainsKey("SAFELIST");

    public bool Utf8Only => _tokens.ContainsKey("UTF8ONLY");

    public bool SupportsExtendedBan => _tokens.ContainsKey("EXTBAN");

    public bool SupportsAccountExtBan => _tokens.ContainsKey("ACCOUNTEXTBAN");

    public bool SupportsInvex => _tokens.ContainsKey("INVEX");

    public bool SupportsExcepts => _tokens.ContainsKey("EXCEPTS");

    public bool SupportsKnock => _tokens.ContainsKey("KNOCK");

    public bool SupportsCallerId => _tokens.ContainsKey("CALLERID");

    public bool SupportsElistMask => Get("ELIST")?.Contains('M', StringComparison.OrdinalIgnoreCase) ?? false;

    public char? BotMode => Get("BOT") is { Length: > 0 } value ? value[0] : null;

    public char ExceptsMode => Get("EXCEPTS") is { Length: > 0 } value ? value[0] : 'e';

    public char InvexMode => Get("INVEX") is { Length: > 0 } value ? value[0] : 'I';

    public string? ChanModesRaw => Get("CHANMODES");

    public string? UserModesRaw => Get("USERMODES");

    /// <summary>Server software name as reported by RPL_MYINFO.</summary>
    public string? ServerName { get; internal set; }

    public string? ServerVersion { get; internal set; }

    public string? AvailableUserModes { get; internal set; }

    public string? AvailableChannelModes { get; internal set; }

    public string? Get(string token) => _tokens.TryGetValue(token, out var value) ? value : null;

    public bool Has(string token) => _tokens.ContainsKey(token);

    public int? GetInt(string token) =>
        _tokens.TryGetValue(token, out var value) && int.TryParse(value, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;

    /// <summary>Maximum simultaneous targets for a command according to TARGMAX.</summary>
    public int GetMaxTargets(string command)
    {
        var targmax = Get("TARGMAX");
        if (string.IsNullOrEmpty(targmax))
        {
            return command.Equals(IrcCommands.PrivMsg, StringComparison.OrdinalIgnoreCase) ? 4 : 1;
        }

        foreach (var entry in targmax.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split(':', 2);
            if (!parts[0].Equals(command, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (parts.Length < 2 || parts[1].Length == 0)
            {
                return int.MaxValue;
            }

            return int.TryParse(parts[1], CultureInfo.InvariantCulture, out var limit) ? limit : 1;
        }

        return 1;
    }

    /// <summary>Maximum number of channels of a given type that may be joined.</summary>
    public int GetChannelLimit(char prefix)
    {
        var chanLimit = Get("CHANLIMIT");
        if (string.IsNullOrEmpty(chanLimit))
        {
            return int.MaxValue;
        }

        foreach (var entry in chanLimit.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split(':', 2);
            if (!parts[0].Contains(prefix))
            {
                continue;
            }

            if (parts.Length < 2 || parts[1].Length == 0)
            {
                return int.MaxValue;
            }

            return int.TryParse(parts[1], CultureInfo.InvariantCulture, out var limit) ? limit : int.MaxValue;
        }

        return int.MaxValue;
    }

    public void Reset()
    {
        _tokens.Clear();
        _prefixes = [.. DefaultPrefixes];
        ListModes = "beI";
        ParameterModes = "k";
        SettingModes = "l";
        FlagModes = "imnpst";
        CaseMapping = IrcCaseMapping.Rfc1459;
        Comparer = IrcNameComparer.Rfc1459;
        ServerName = null;
        ServerVersion = null;
    }

    /// <summary>
    /// Applies all tokens of an RPL_ISUPPORT numeric. The first parameter is the nickname and the
    /// last parameter is the human readable trailer, both are skipped.
    /// </summary>
    public void Apply(IrcMessage message)
    {
        for (var i = 1; i < message.Parameters.Count - 1; i++)
        {
            ApplyToken(message.Parameters[i]);
        }
    }

    public void ApplyToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        if (token[0] == '-')
        {
            _tokens.Remove(token[1..]);
            Refresh();
            return;
        }

        var separator = token.IndexOf('=');
        if (separator < 0)
        {
            _tokens[token] = string.Empty;
        }
        else
        {
            _tokens[token[..separator]] = UnescapeValue(token[(separator + 1)..]);
        }

        Refresh();
    }

    private static string UnescapeValue(string value)
    {
        if (!value.Contains("\\x", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        var result = new System.Text.StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 3 < value.Length && (value[i + 1] == 'x' || value[i + 1] == 'X') &&
                byte.TryParse(value.AsSpan(i + 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
            {
                result.Append((char)code);
                i += 3;
            }
            else
            {
                result.Append(value[i]);
            }
        }

        return result.ToString();
    }

    private void Refresh()
    {
        if (Get("CASEMAPPING") is { Length: > 0 } mapping)
        {
            CaseMapping = mapping.ToLowerInvariant() switch
            {
                "ascii" => IrcCaseMapping.Ascii,
                "rfc1459-strict" => IrcCaseMapping.Rfc1459Strict,
                _ => IrcCaseMapping.Rfc1459,
            };

            Comparer = IrcNameComparer.For(CaseMapping);
        }

        if (Get("CHANMODES") is { Length: > 0 } chanModes)
        {
            var groups = chanModes.Split(',');
            ListModes = groups.Length > 0 ? groups[0] : string.Empty;
            ParameterModes = groups.Length > 1 ? groups[1] : string.Empty;
            SettingModes = groups.Length > 2 ? groups[2] : string.Empty;
            FlagModes = groups.Length > 3 ? groups[3] : string.Empty;
        }

        if (Get("PREFIX") is { } prefix)
        {
            _prefixes = ParsePrefix(prefix);
        }
    }

    private static List<IrcChannelPrefix> ParsePrefix(string value)
    {
        var result = new List<IrcChannelPrefix>();
        if (string.IsNullOrEmpty(value))
        {
            return result;
        }

        var open = value.IndexOf('(');
        var close = value.IndexOf(')');
        if (open != 0 || close < 0)
        {
            return [.. DefaultPrefixes];
        }

        var modes = value[(open + 1)..close];
        var symbols = value[(close + 1)..];
        var count = Math.Min(modes.Length, symbols.Length);
        for (var i = 0; i < count; i++)
        {
            result.Add(new IrcChannelPrefix(modes[i], symbols[i]));
        }

        return result.Count == 0 ? [.. DefaultPrefixes] : result;
    }

    public bool IsChannel(string? target) =>
        !string.IsNullOrEmpty(target) && ChannelPrefixes.Contains(target[0]);

    public bool IsPrefixSymbol(char symbol) => _prefixes.Any(p => p.Symbol == symbol);

    public bool IsPrefixMode(char mode) => _prefixes.Any(p => p.Mode == mode);

    public char? SymbolForMode(char mode)
    {
        foreach (var prefix in _prefixes)
        {
            if (prefix.Mode == mode)
            {
                return prefix.Symbol;
            }
        }

        return null;
    }

    public char? ModeForSymbol(char symbol)
    {
        foreach (var prefix in _prefixes)
        {
            if (prefix.Symbol == symbol)
            {
                return prefix.Mode;
            }
        }

        return null;
    }

    /// <summary>
    /// Rank of a prefix mode, higher means more privileged. Returns 0 for unknown modes.
    /// </summary>
    public int RankOfMode(char mode)
    {
        for (var i = 0; i < _prefixes.Count; i++)
        {
            if (_prefixes[i].Mode == mode)
            {
                return _prefixes.Count - i;
            }
        }

        return 0;
    }

    public int RankOfSymbol(char symbol)
    {
        for (var i = 0; i < _prefixes.Count; i++)
        {
            if (_prefixes[i].Symbol == symbol)
            {
                return _prefixes.Count - i;
            }
        }

        return 0;
    }

    /// <summary>
    /// Splits leading membership prefixes (as sent in NAMES with multi-prefix) from a nickname.
    /// </summary>
    public string SplitMemberPrefixes(string entry, out string prefixes)
    {
        var index = 0;
        while (index < entry.Length && IsPrefixSymbol(entry[index]))
        {
            index++;
        }

        prefixes = entry[..index];
        return entry[index..];
    }

    /// <summary>
    /// Removes STATUSMSG prefixes such as <c>@#channel</c> from a message target.
    /// </summary>
    public string StripStatusPrefix(string target, out string statusPrefix)
    {
        var index = 0;
        while (index < target.Length && (StatusMessagePrefixes.Contains(target[index]) || IsPrefixSymbol(target[index])))
        {
            if (index + 1 < target.Length && IsChannel(target[(index + 1)..]))
            {
                index++;
                continue;
            }

            break;
        }

        statusPrefix = target[..index];
        return target[index..];
    }

    /// <summary>Returns the channel mode type according to CHANMODES.</summary>
    public IrcModeType GetModeType(char mode)
    {
        if (IsPrefixMode(mode))
        {
            return IrcModeType.Membership;
        }

        if (ListModes.Contains(mode))
        {
            return IrcModeType.List;
        }

        if (ParameterModes.Contains(mode))
        {
            return IrcModeType.Parameter;
        }

        if (SettingModes.Contains(mode))
        {
            return IrcModeType.Setting;
        }

        if (FlagModes.Contains(mode))
        {
            return IrcModeType.Flag;
        }

        return IrcModeType.Unknown;
    }
}

public enum IrcModeType
{
    Unknown,
    /// <summary>Type A, list mode (bans etc.).</summary>
    List,
    /// <summary>Type B, always takes a parameter.</summary>
    Parameter,
    /// <summary>Type C, takes a parameter when set.</summary>
    Setting,
    /// <summary>Type D, never takes a parameter.</summary>
    Flag,
    /// <summary>Prefix (membership) mode from PREFIX.</summary>
    Membership,
}

public readonly record struct IrcModeChange(bool Added, char Mode, string? Parameter, IrcModeType Type);

/// <summary>
/// Parses MODE strings using the server's ISUPPORT information.
/// </summary>
public static class IrcModeParser
{
    public static List<IrcModeChange> Parse(
        IrcIsupport isupport,
        string modeString,
        IReadOnlyList<string> parameters,
        int parameterOffset = 0,
        bool isChannel = true)
    {
        var changes = new List<IrcModeChange>();
        var adding = true;
        var argumentIndex = parameterOffset;

        foreach (var c in modeString)
        {
            switch (c)
            {
                case '+':
                    adding = true;
                    continue;
                case '-':
                    adding = false;
                    continue;
            }

            if (!isChannel)
            {
                changes.Add(new IrcModeChange(adding, c, null, IrcModeType.Flag));
                continue;
            }

            var type = isupport.GetModeType(c);
            var needsParameter = type switch
            {
                IrcModeType.Membership => true,
                IrcModeType.List => true,
                IrcModeType.Parameter => true,
                IrcModeType.Setting => adding,
                _ => false,
            };

            string? parameter = null;
            if (needsParameter && argumentIndex < parameters.Count)
            {
                parameter = parameters[argumentIndex++];
            }

            changes.Add(new IrcModeChange(adding, c, parameter, type));
        }

        return changes;
    }
}
