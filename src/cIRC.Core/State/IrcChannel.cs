using CIrc.Core.Irc;

namespace CIrc.Core.State;

/// <summary>
/// A user known on a network. Instances are shared between channels so that updates such as
/// away-notify or chghost are reflected everywhere.
/// </summary>
public sealed class IrcUser(string nick)
{
    public string Nick { get; internal set; } = nick;

    public string? UserName { get; internal set; }

    public string? Host { get; internal set; }

    public string? RealName { get; internal set; }

    /// <summary>Services account name from account-notify / extended-join / WHOX.</summary>
    public string? Account { get; internal set; }

    public bool IsAway { get; internal set; }

    public string? AwayMessage { get; internal set; }

    public bool IsBot { get; internal set; }

    public bool IsOperator { get; internal set; }

    public bool IsSecure { get; internal set; }

    public string? Server { get; internal set; }

    public string? CertificateFingerprint { get; internal set; }

    public TimeSpan? IdleTime { get; internal set; }

    public DateTimeOffset? SignOnTime { get; internal set; }

    public DateTimeOffset LastSeen { get; internal set; } = DateTimeOffset.Now;

    public string? UserModes { get; internal set; }

    public bool IsMonitored { get; internal set; }

    public bool IsOnline { get; internal set; } = true;

    /// <summary>Metadata values received through the metadata capability.</summary>
    public Dictionary<string, string> Metadata { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string Mask => $"{Nick}!{UserName ?? "*"}@{Host ?? "*"}";

    public bool IsLoggedIn => !string.IsNullOrEmpty(Account) && Account != "*" && Account != "0";

    internal void ApplyPrefix(IrcPrefix? prefix)
    {
        if (prefix is null || prefix.IsServer)
        {
            return;
        }

        if (!string.IsNullOrEmpty(prefix.User))
        {
            UserName = prefix.User;
        }

        if (!string.IsNullOrEmpty(prefix.Host))
        {
            Host = prefix.Host;
        }

        LastSeen = DateTimeOffset.Now;
    }

    public override string ToString() => Nick;
}

/// <summary>
/// Membership of a user in a channel, carrying the prefix modes (op, voice, ...).
/// </summary>
public sealed class IrcChannelMember(IrcUser user)
{
    private readonly List<char> _modes = [];

    public IrcUser User { get; } = user;

    public string Nick => User.Nick;

    public IReadOnlyList<char> PrefixModes => _modes;

    public DateTimeOffset JoinedAt { get; internal set; } = DateTimeOffset.Now;

    public DateTimeOffset? LastActivity { get; internal set; }

    /// <summary>Rank of the highest prefix mode, used for sorting the nick list.</summary>
    public int Rank { get; private set; }

    /// <summary>All prefix symbols in descending rank order, e.g. <c>@+</c>.</summary>
    public string PrefixSymbols { get; private set; } = string.Empty;

    /// <summary>The highest prefix symbol or an empty string.</summary>
    public string HighestPrefix => PrefixSymbols.Length > 0 ? PrefixSymbols[..1] : string.Empty;

    public string DisplayName => HighestPrefix + Nick;

    public bool HasMode(char mode) => _modes.Contains(mode);

    public bool IsOperator => HasMode('o') || HasMode('q') || HasMode('a');

    public bool IsHalfOperator => HasMode('h');

    public bool IsVoiced => HasMode('v');

    internal void AddMode(char mode, IrcIsupport isupport)
    {
        if (_modes.Contains(mode))
        {
            return;
        }

        _modes.Add(mode);
        Refresh(isupport);
    }

    internal void RemoveMode(char mode, IrcIsupport isupport)
    {
        if (_modes.Remove(mode))
        {
            Refresh(isupport);
        }
    }

    internal void SetModes(IEnumerable<char> modes, IrcIsupport isupport)
    {
        _modes.Clear();
        _modes.AddRange(modes);
        Refresh(isupport);
    }

    internal void Refresh(IrcIsupport isupport)
    {
        _modes.Sort((a, b) => isupport.RankOfMode(b).CompareTo(isupport.RankOfMode(a)));
        Rank = _modes.Count == 0 ? 0 : isupport.RankOfMode(_modes[0]);
        PrefixSymbols = string.Concat(_modes.Select(m => isupport.SymbolForMode(m)).Where(s => s.HasValue).Select(s => s!.Value));
    }

    public override string ToString() => DisplayName;
}

/// <summary>
/// State of a joined channel.
/// </summary>
public sealed class IrcChannel
{
    private readonly Dictionary<string, IrcChannelMember> _members;
    private readonly IrcIsupport _isupport;

    public IrcChannel(string name, IrcIsupport isupport)
    {
        Name = name;
        _isupport = isupport;
        _members = new Dictionary<string, IrcChannelMember>(isupport.Comparer);
    }

    public string Name { get; }

    public string? Topic { get; internal set; }

    public string? TopicSetBy { get; internal set; }

    public DateTimeOffset? TopicSetAt { get; internal set; }

    public DateTimeOffset? CreatedAt { get; internal set; }

    /// <summary>Channel modes with their parameter, e.g. <c>l</c> =&gt; <c>50</c>.</summary>
    public Dictionary<char, string?> Modes { get; } = [];

    public List<string> BanList { get; } = [];

    public List<string> ExceptList { get; } = [];

    public List<string> InviteList { get; } = [];

    public IReadOnlyDictionary<string, IrcChannelMember> Members => _members;

    public int MemberCount => _members.Count;

    /// <summary>True after RPL_ENDOFNAMES has been processed.</summary>
    public bool IsSynchronised { get; internal set; }

    /// <summary>True when the client itself is currently joined.</summary>
    public bool IsJoined { get; internal set; }

    public bool HasWhoData { get; internal set; }

    public string? Key => Modes.TryGetValue('k', out var key) ? key : null;

    public int? UserLimit =>
        Modes.TryGetValue('l', out var limit) && int.TryParse(limit, out var value) ? value : null;

    public bool IsModerated => Modes.ContainsKey('m');

    public bool IsInviteOnly => Modes.ContainsKey('i');

    public bool IsSecretOrPrivate => Modes.ContainsKey('s') || Modes.ContainsKey('p');

    public string ModeString
    {
        get
        {
            if (Modes.Count == 0)
            {
                return string.Empty;
            }

            var flags = string.Concat(Modes.Keys.OrderBy(static c => c));
            var parameters = Modes.OrderBy(static kv => kv.Key)
                .Where(static kv => !string.IsNullOrEmpty(kv.Value))
                .Select(static kv => kv.Value);
            var suffix = string.Join(' ', parameters);
            return suffix.Length > 0 ? $"+{flags} {suffix}" : $"+{flags}";
        }
    }

    public IrcChannelMember? GetMember(string nick) => _members.GetValueOrDefault(nick);

    public bool Contains(string nick) => _members.ContainsKey(nick);

    internal IrcChannelMember AddMember(IrcUser user)
    {
        if (_members.TryGetValue(user.Nick, out var existing))
        {
            return existing;
        }

        var member = new IrcChannelMember(user);
        member.Refresh(_isupport);
        _members[user.Nick] = member;
        return member;
    }

    internal IrcChannelMember? RemoveMember(string nick)
    {
        if (_members.Remove(nick, out var member))
        {
            return member;
        }

        return null;
    }

    internal void RenameMember(string oldNick, string newNick)
    {
        if (_members.Remove(oldNick, out var member))
        {
            _members[newNick] = member;
        }
    }

    internal void ClearMembers() => _members.Clear();

    /// <summary>
    /// Members ordered the way a nick list should present them: by prefix rank descending, then
    /// case insensitively by nick.
    /// </summary>
    public IEnumerable<IrcChannelMember> GetSortedMembers() => _members.Values
        .OrderByDescending(static m => m.Rank)
        .ThenBy(static m => m.Nick, StringComparer.OrdinalIgnoreCase);

    /// <summary>Counts of members grouped by their highest prefix symbol.</summary>
    public IReadOnlyDictionary<string, int> GetPrefixStatistics()
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var member in _members.Values)
        {
            var key = member.HighestPrefix.Length > 0 ? member.HighestPrefix : string.Empty;
            result[key] = result.GetValueOrDefault(key) + 1;
        }

        return result;
    }

    public override string ToString() => Name;
}
