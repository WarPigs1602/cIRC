using CIrc.Core.Capabilities;
using CIrc.Core.Irc;

namespace CIrc.Core.State;

/// <summary>
/// All state belonging to one server connection: own identity, ISUPPORT, capabilities,
/// channels and the user table.
/// </summary>
public sealed class IrcSessionState
{
    private Dictionary<string, IrcUser> _users = new(IrcNameComparer.Rfc1459);
    private Dictionary<string, IrcChannel> _channels = new(IrcNameComparer.Rfc1459);

    public IrcIsupport Isupport { get; } = new();

    public CapabilitySet Capabilities { get; } = new();

    public BatchTracker Batches { get; } = new();

    public LabelTracker Labels { get; } = new();

    /// <summary>Current nickname of this connection.</summary>
    public string Nickname { get; internal set; } = string.Empty;

    public string? UserName { get; internal set; }

    public string? Host { get; internal set; }

    public string? RealName { get; internal set; }

    public string? Account { get; internal set; }

    public string? ServerName { get; internal set; }

    public string? ServerVersion { get; internal set; }

    public string? NetworkName => Isupport.NetworkName;

    public bool IsRegistered { get; internal set; }

    public bool IsAway { get; internal set; }

    public string? AwayMessage { get; internal set; }

    public string UserModes { get; internal set; } = string.Empty;

    public DateTimeOffset? ConnectedAt { get; internal set; }

    public DateTimeOffset? RegisteredAt { get; internal set; }

    public List<string> Motd { get; } = [];

    public HashSet<string> MonitoredNicks { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, IrcChannel> Channels => _channels;

    public IReadOnlyDictionary<string, IrcUser> Users => _users;

    public IrcNameComparer Comparer => Isupport.Comparer;

    public bool IsMe(string? nick) => !string.IsNullOrEmpty(nick) && Comparer.Equals(nick, Nickname);

    /// <summary>Re-creates the dictionaries when the server changes CASEMAPPING.</summary>
    internal void RebuildIndexes()
    {
        if (ReferenceEquals(_users.Comparer, Isupport.Comparer))
        {
            return;
        }

        _users = new Dictionary<string, IrcUser>(_users, Isupport.Comparer);
        _channels = new Dictionary<string, IrcChannel>(_channels, Isupport.Comparer);
    }

    public IrcUser GetOrCreateUser(string nick)
    {
        if (_users.TryGetValue(nick, out var user))
        {
            return user;
        }

        user = new IrcUser(nick);
        _users[nick] = user;
        return user;
    }

    public IrcUser? FindUser(string nick) => _users.GetValueOrDefault(nick);

    internal void RenameUser(string oldNick, string newNick)
    {
        if (_users.Remove(oldNick, out var user))
        {
            user.Nick = newNick;
            _users[newNick] = user;
        }

        foreach (var channel in _channels.Values)
        {
            channel.RenameMember(oldNick, newNick);
        }
    }

    internal void RemoveUser(string nick)
    {
        _users.Remove(nick);
        foreach (var channel in _channels.Values)
        {
            channel.RemoveMember(nick);
        }
    }

    /// <summary>Drops users that are no longer visible in any channel and not monitored.</summary>
    internal void PruneUsers()
    {
        var visible = new HashSet<string>(Comparer);
        foreach (var channel in _channels.Values)
        {
            foreach (var nick in channel.Members.Keys)
            {
                visible.Add(nick);
            }
        }

        foreach (var nick in _users.Keys.ToList())
        {
            if (visible.Contains(nick) || MonitoredNicks.Contains(nick) || IsMe(nick))
            {
                continue;
            }

            _users.Remove(nick);
        }
    }

    public IrcChannel GetOrCreateChannel(string name)
    {
        if (_channels.TryGetValue(name, out var channel))
        {
            return channel;
        }

        channel = new IrcChannel(name, Isupport);
        _channels[name] = channel;
        return channel;
    }

    public IrcChannel? FindChannel(string name) => _channels.GetValueOrDefault(name);

    internal IrcChannel? RemoveChannel(string name) =>
        _channels.Remove(name, out var channel) ? channel : null;

    public IEnumerable<IrcChannel> JoinedChannels => _channels.Values.Where(static c => c.IsJoined);

    /// <summary>Channels the given nick shares with this connection.</summary>
    public IEnumerable<IrcChannel> GetChannelsWith(string nick) =>
        _channels.Values.Where(channel => channel.Contains(nick));

    internal void Reset()
    {
        _users.Clear();
        _channels.Clear();
        Motd.Clear();
        Isupport.Reset();
        Capabilities.Clear();
        Batches.Clear();
        Labels.Clear();
        IsRegistered = false;
        IsAway = false;
        AwayMessage = null;
        Account = null;
        UserModes = string.Empty;
        ServerName = null;
        ServerVersion = null;
        RegisteredAt = null;
        ConnectedAt = null;
    }

    /// <summary>Keeps channel state but marks everything as unsynchronised for a reconnect.</summary>
    internal void PrepareForReconnect()
    {
        foreach (var channel in _channels.Values)
        {
            channel.ClearMembers();
            channel.IsSynchronised = false;
            channel.IsJoined = false;
            channel.HasWhoData = false;
        }

        _users.Clear();
        Motd.Clear();
        Isupport.Reset();
        Capabilities.Clear();
        Batches.Clear();
        Labels.Clear();
        IsRegistered = false;
    }
}
