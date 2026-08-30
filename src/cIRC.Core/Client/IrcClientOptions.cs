using CIrc.Core.Capabilities;
using CIrc.Core.Formatting;
using CIrc.Core.Irc;
using CIrc.Core.Net;
using CIrc.Core.State;

namespace CIrc.Core.Client;

public sealed class SaslOptions
{
    public bool Enabled { get; set; }

    /// <summary>Preference order; the first mechanism the server supports is used.</summary>
    public List<string> Mechanisms { get; set; } = [.. Sasl.SaslMechanismSelector.DefaultPreferences];

    public string? Username { get; set; }

    public string? Password { get; set; }

    public string? AuthorizationId { get; set; }

    /// <summary>Abort the connection when authentication fails instead of continuing unauthenticated.</summary>
    public bool RequireSuccess { get; set; } = true;

    /// <summary>Try the next advertised mechanism when one fails (also driven by RPL_SASLMECHS).</summary>
    public bool FallbackToNextMechanism { get; set; } = true;
}

public sealed class ReconnectOptions
{
    public bool Enabled { get; set; } = true;

    public TimeSpan InitialDelay { get; set; } = TimeSpan.FromSeconds(5);

    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromMinutes(5);

    public double BackoffMultiplier { get; set; } = 2.0;

    /// <summary>Zero or a negative value means unlimited.</summary>
    public int MaxAttempts { get; set; } = 0;

    /// <summary>Randomised extra delay to avoid reconnect storms.</summary>
    public TimeSpan Jitter { get; set; } = TimeSpan.FromSeconds(3);
}

public sealed class CtcpOptions
{
    public bool AnswerVersion { get; set; } = true;

    public bool AnswerPing { get; set; } = true;

    public bool AnswerTime { get; set; } = true;

    public bool AnswerClientInfo { get; set; } = true;

    public bool AnswerSource { get; set; } = true;

    public bool AnswerUserInfo { get; set; } = true;

    public string VersionReply { get; set; } = "cIRC 1.0 (IRCv3.2, .NET)";

    public string SourceReply { get; set; } = "https://github.com/";

    public string UserInfoReply { get; set; } = "cIRC user";
}

public sealed class CtcpEventArgs : EventArgs
{
    public required string SenderNick { get; init; }

    public required string Target { get; init; }

    public required string Command { get; init; }

    public string? Arguments { get; init; }

    /// <summary>True when this is a reply to a request we sent, false for an inbound request.</summary>
    public bool IsReply { get; init; }

    public IrcChannel? Channel { get; init; }
}

public sealed class AutoJoinChannel
{
    public string Name { get; set; } = string.Empty;

    public string? Key { get; set; }

    public int Delay { get; set; }
}

/// <summary>
/// Everything the client needs to connect to one network.
/// </summary>
public sealed class IrcClientOptions
{
    public string NetworkName { get; set; } = "Network";

    public IrcConnectionOptions Connection { get; set; } = new();

    public string Nickname { get; set; } = "cIRCuser";

    public List<string> AlternateNicknames { get; set; } = [];

    public string UserName { get; set; } = "circ";

    public string RealName { get; set; } = "cIRC user";

    public string? ServerPassword { get; set; }

    public SaslOptions Sasl { get; set; } = new();

    public ReconnectOptions Reconnect { get; set; } = new();

    public CtcpOptions Ctcp { get; set; } = new();

    /// <summary>Capabilities to request in addition to the defaults.</summary>
    public List<string> AdditionalCapabilities { get; set; } = [];

    /// <summary>Capabilities that must never be requested.</summary>
    public List<string> DisabledCapabilities { get; set; } = [];

    public List<AutoJoinChannel> AutoJoinChannels { get; set; } = [];

    /// <summary>Raw commands or client commands executed after registration.</summary>
    public List<string> PerformCommands { get; set; } = [];

    public List<string> MonitorNicks { get; set; } = [];

    public string QuitMessage { get; set; } = "cIRC";

    public string? UserModesOnConnect { get; set; }

    public bool AutoRejoinOnKick { get; set; }

    public TimeSpan AutoRejoinDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Before auto-joining, wait until the server has been quiet for this duration (no inbound
    /// traffic). This lets the connection burst (MOTD, bans, …) settle and avoids join floods.
    /// <c>TimeSpan.Zero</c> disables the wait.
    /// </summary>
    public TimeSpan AutoJoinQuietDelay { get; set; } = TimeSpan.Zero;

    /// <summary>Send WHO after joining to learn accounts, away state and real names.</summary>
    public bool RequestWhoOnJoin { get; set; } = true;

    /// <summary>Use extended WHOX when the server supports it.</summary>
    public bool UseWhoX { get; set; } = true;

    public bool UseMonitor { get; set; } = true;

    /// <summary>Number of messages to request via CHATHISTORY when joining, 0 disables it.</summary>
    public int ChatHistoryLimit { get; set; } = 0;

    /// <summary>Expand :shortcodes: in outgoing messages.</summary>
    public bool ExpandEmojiShortcodes { get; set; } = true;

    /// <summary>Add U+FE0F to text presentation pictographs in outgoing messages.</summary>
    public bool NormaliseOutgoingEmoji { get; set; } = true;
}

public sealed class IrcRawEventArgs(string line, bool outgoing) : EventArgs
{
    public string Line { get; } = line;

    public bool Outgoing { get; } = outgoing;
}

public sealed class IrcNoticeOrMessageEventArgs : EventArgs
{
    public required IrcMessage Raw { get; init; }

    public required string Target { get; init; }

    public required string SenderNick { get; init; }

    public IrcUser? Sender { get; init; }

    public IrcChannel? Channel { get; init; }

    public required string Text { get; init; }

    public bool IsNotice { get; init; }

    public bool IsAction { get; init; }

    public bool IsPrivate { get; init; }

    /// <summary>True for echoed copies of our own messages (echo-message).</summary>
    public bool IsSelfMessage { get; init; }

    /// <summary>Set when the message was sent to @#channel or +#channel.</summary>
    public string? StatusPrefix { get; init; }

    public CtcpMessage? Ctcp { get; init; }

    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;

    public string? MessageId { get; init; }

    public string? Account { get; init; }

    public IrcBatch? Batch { get; init; }

    /// <summary>True when the message was replayed from chat history or ZNC playback.</summary>
    public bool IsHistorical { get; init; }

    public bool IsTagOnly { get; init; }
}

public sealed class IrcChannelUserEventArgs : EventArgs
{
    public required IrcChannel Channel { get; init; }

    public required IrcUser User { get; init; }

    public IrcChannelMember? Member { get; init; }

    public string? Reason { get; init; }

    public string? ActorNick { get; init; }

    public bool IsSelf { get; init; }

    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;

    public IrcBatch? Batch { get; init; }
}

public sealed class IrcQuitEventArgs : EventArgs
{
    public required IrcUser User { get; init; }

    public string? Reason { get; init; }

    public IReadOnlyList<IrcChannel> Channels { get; init; } = [];

    public bool IsNetSplit { get; init; }

    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
}

public sealed class IrcNickChangedEventArgs : EventArgs
{
    public required IrcUser User { get; init; }

    public required string OldNick { get; init; }

    public required string NewNick { get; init; }

    public bool IsSelf { get; init; }

    public IReadOnlyList<IrcChannel> Channels { get; init; } = [];

    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
}

public sealed class IrcModeChangedEventArgs : EventArgs
{
    public IrcChannel? Channel { get; init; }

    public required string Target { get; init; }

    public required string ActorNick { get; init; }

    public required IReadOnlyList<IrcModeChange> Changes { get; init; }

    public required string RawModes { get; init; }

    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
}

public sealed class IrcTopicEventArgs : EventArgs
{
    public required IrcChannel Channel { get; init; }

    public string? Topic { get; init; }

    public string? SetBy { get; init; }

    public bool IsInitial { get; init; }

    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
}

public sealed class IrcCapabilityEventArgs(CapabilitySet capabilities, string action, IReadOnlyList<string> affected) : EventArgs
{
    public CapabilitySet Capabilities { get; } = capabilities;

    public string Action { get; } = action;

    public IReadOnlyList<string> Affected { get; } = affected;
}

public sealed class SaslProgressEventArgs(string mechanism, bool success, string? message, IReadOnlyList<string> availableMechanisms) : EventArgs
{
    public string Mechanism { get; } = mechanism;

    public bool Success { get; } = success;

    public string? Message { get; } = message;

    public IReadOnlyList<string> AvailableMechanisms { get; } = availableMechanisms;
}

public sealed class IrcWhoisEventArgs : EventArgs
{
    public required IrcUser User { get; init; }

    /// <summary>The channel the WHOIS was requested from, or null for the network/server window.</summary>
    public string? Target { get; init; }

    public List<string> Channels { get; } = [];

    public List<string> ExtraLines { get; } = [];
}

public sealed class StandardReplyEventArgs : EventArgs
{
    /// <summary>FAIL, WARN or NOTE.</summary>
    public required string Severity { get; init; }

    public required string Command { get; init; }

    public required string Code { get; init; }

    public IReadOnlyList<string> Context { get; init; } = [];

    public required string Description { get; init; }
}

public sealed class IrcNumericEventArgs(IrcMessage message) : EventArgs
{
    public IrcMessage Message { get; } = message;

    public int Numeric => Message.Numeric;
}

public sealed class IrcMonitorEventArgs(IReadOnlyList<string> nicks, bool online) : EventArgs
{
    public IReadOnlyList<string> Nicks { get; } = nicks;

    public bool Online { get; } = online;
}

public sealed class IrcConnectionEventArgs(string networkName, string? message, Exception? error = null) : EventArgs
{
    public string NetworkName { get; } = networkName;

    public string? Message { get; } = message;

    public Exception? Error { get; } = error;
}

public sealed class IrcInviteEventArgs : EventArgs
{
    public required string ChannelName { get; init; }

    public required string InviterNick { get; init; }

    public required string TargetNick { get; init; }

    public bool IsForMe { get; init; }
}

public sealed class ChannelListEntryEventArgs : EventArgs
{
    public required string Channel { get; init; }

    public required int UserCount { get; init; }

    public string? Topic { get; init; }
}

public enum TypingState
{
    Active,
    Paused,
    Done,
}

public sealed class IrcTypingEventArgs : EventArgs
{
    public required string Nick { get; init; }

    public string? Channel { get; init; }

    public required TypingState State { get; init; }
}

public sealed class IrcAwayEventArgs : EventArgs
{
    public required string Nick { get; init; }

    public string? Channel { get; init; }

    public required bool IsAway { get; init; }

    public string? AwayMessage { get; init; }
}
