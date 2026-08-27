using System.Text;
using CIrc.Core.Capabilities;
using CIrc.Core.Formatting;
using CIrc.Core.Irc;
using CIrc.Core.Net;
using CIrc.Core.Text;

namespace CIrc.Core.Client;

public sealed partial class IrcClient
{
    /// <summary>Sends a raw protocol line.</summary>
    public async Task SendRawAsync(string line, SendPriority priority = SendPriority.Normal)
    {
        var connection = _connection;
        if (connection is null || !connection.IsConnected)
        {
            Log($"Not connected, dropping: {line}");
            return;
        }

        await connection.SendRawAsync(line, priority).ConfigureAwait(false);
    }

    public Task SendAsync(IrcMessage message, SendPriority priority = SendPriority.Normal) =>
        SendRawAsync(message.ToRawString(), priority);

    /// <summary>
    /// Maximum number of payload bytes that fit into a single PRIVMSG to the given target.
    /// </summary>
    public int GetMaxMessageLength(string target, string command = IrcCommands.PrivMsg)
    {
        var lineLimit = State.Isupport.LineLength;
        var prefixLength = 1 + State.Nickname.Length + 1 +
                           (State.UserName?.Length ?? 10) + 1 +
                           (State.Host?.Length ?? 63) + 1;
        var overhead = prefixLength + command.Length + 1 + target.Length + 2 + 2;
        return Math.Max(80, lineLimit - overhead);
    }

    private string PrepareOutgoingText(string text)
    {
        if (_options.ExpandEmojiShortcodes)
        {
            text = EmojiShortcodes.Expand(text);
        }

        if (_options.NormaliseOutgoingEmoji)
        {
            text = EmojiSupport.EnsureEmojiPresentation(text);
        }

        return text;
    }

    /// <summary>
    /// Sends a message, splitting it on grapheme boundaries when it exceeds the line limit so
    /// emoji sequences stay intact.
    /// </summary>
    public async Task SendMessageAsync(string target, string text, bool notice = false, SendPriority priority = SendPriority.Normal)
    {
        if (string.IsNullOrEmpty(target) || string.IsNullOrEmpty(text))
        {
            return;
        }

        text = PrepareOutgoingText(text);
        var command = notice ? IrcCommands.Notice : IrcCommands.PrivMsg;
        var limit = GetMaxMessageLength(target, command);

        foreach (var line in text.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n'))
        {
            if (line.Length == 0)
            {
                continue;
            }

            foreach (var chunk in EmojiSupport.SplitByUtf8Length(line, limit))
            {
                await SendRawAsync($"{command} {target} :{chunk}", priority).ConfigureAwait(false);
                RaiseLocalEcho(target, chunk, notice, isAction: false);
            }
        }
    }

    public async Task SendActionAsync(string target, string text, SendPriority priority = SendPriority.Normal)
    {
        if (string.IsNullOrEmpty(target) || string.IsNullOrEmpty(text))
        {
            return;
        }

        text = PrepareOutgoingText(text);
        var limit = GetMaxMessageLength(target) - 10;

        foreach (var chunk in EmojiSupport.SplitByUtf8Length(text, limit))
        {
            await SendRawAsync($"{IrcCommands.PrivMsg} {target} :{Ctcp.BuildAction(chunk)}", priority).ConfigureAwait(false);
            RaiseLocalEcho(target, chunk, notice: false, isAction: true);
        }
    }

    public Task SendNoticeAsync(string target, string text) => SendMessageAsync(target, text, notice: true);

    public Task SendCtcpAsync(string target, string command, string? arguments = null) =>
        SendRawAsync($"{IrcCommands.PrivMsg} {target} :{Ctcp.Build(command, arguments)}");

    public Task SendCtcpReplyAsync(string target, string command, string? arguments = null) =>
        SendRawAsync($"{IrcCommands.Notice} {target} :{Ctcp.Build(command, arguments)}");

    /// <summary>
    /// Raises a local ChatMessage event for our own message when the server does not echo it back
    /// through the echo-message capability.
    /// </summary>
    private void RaiseLocalEcho(string target, string text, bool notice, bool isAction)
    {
        if (State.Capabilities.IsEnabled(CapabilityNames.EchoMessage))
        {
            return;
        }

        var cleanTarget = State.Isupport.StripStatusPrefix(target, out var statusPrefix);
        var channel = State.Isupport.IsChannel(cleanTarget) ? State.FindChannel(cleanTarget) : null;
        var raw = new IrcMessage(
            notice ? IrcCommands.Notice : IrcCommands.PrivMsg,
            [target, text],
            null,
            new IrcPrefix(State.Nickname, State.UserName, State.Host));

        ChatMessage?.Invoke(this, new IrcNoticeOrMessageEventArgs
        {
            Raw = raw,
            Target = cleanTarget,
            SenderNick = State.Nickname,
            Sender = State.FindUser(State.Nickname),
            Channel = channel,
            Text = text,
            IsNotice = notice,
            IsAction = isAction,
            IsPrivate = channel is null,
            IsSelfMessage = true,
            StatusPrefix = string.IsNullOrEmpty(statusPrefix) ? null : statusPrefix,
        });
    }

    public Task JoinAsync(string channel, string? key = null) =>
        SendRawAsync(string.IsNullOrEmpty(key) ? $"JOIN {channel}" : $"JOIN {channel} {key}");

    public Task JoinAsync(IEnumerable<string> channels) =>
        SendRawAsync($"JOIN {string.Join(',', channels)}");

    public Task PartAsync(string channel, string? reason = null) =>
        SendRawAsync(string.IsNullOrEmpty(reason) ? $"PART {channel}" : $"PART {channel} :{reason}");

    public Task SetNickAsync(string nick) => SendRawAsync($"NICK {nick}", SendPriority.High);

    public Task SetTopicAsync(string channel, string topic) => SendRawAsync($"TOPIC {channel} :{topic}");

    public Task RequestTopicAsync(string channel) => SendRawAsync($"TOPIC {channel}");

    public Task KickAsync(string channel, string nick, string? reason = null) =>
        SendRawAsync(string.IsNullOrEmpty(reason) ? $"KICK {channel} {nick}" : $"KICK {channel} {nick} :{reason}");

    public Task InviteAsync(string nick, string channel) => SendRawAsync($"INVITE {nick} {channel}");

    public Task SetModeAsync(string target, string modes, params string[] arguments)
    {
        var suffix = arguments.Length > 0 ? " " + string.Join(' ', arguments) : string.Empty;
        var modePart = modes.Length > 0 ? " " + modes : string.Empty;
        return SendRawAsync($"MODE {target}{modePart}{suffix}");
    }

    /// <summary>
    /// Applies a membership mode to several nicks, respecting the MODES limit from ISUPPORT.
    /// </summary>
    public async Task SetMemberModesAsync(string channel, bool add, char mode, IEnumerable<string> nicks)
    {
        var perCommand = Math.Max(1, State.Isupport.MaxModesPerCommand);
        var batch = new List<string>(perCommand);

        foreach (var nick in nicks)
        {
            batch.Add(nick);
            if (batch.Count < perCommand)
            {
                continue;
            }

            await SendModeBatchAsync(channel, add, mode, batch).ConfigureAwait(false);
            batch.Clear();
        }

        if (batch.Count > 0)
        {
            await SendModeBatchAsync(channel, add, mode, batch).ConfigureAwait(false);
        }
    }

    private Task SendModeBatchAsync(string channel, bool add, char mode, List<string> nicks)
    {
        var modes = (add ? "+" : "-") + new string(mode, nicks.Count);
        return SendRawAsync($"MODE {channel} {modes} {string.Join(' ', nicks)}");
    }

    public Task SetAwayAsync(string? message = null) =>
        SendRawAsync(string.IsNullOrEmpty(message) ? "AWAY" : $"AWAY :{message}");

    public Task WhoisAsync(string nick, bool includeServer = false, string? target = null)
    {
        _whoisTarget = target;
        return SendRawAsync(includeServer ? $"WHOIS {nick} {nick}" : $"WHOIS {nick}");
    }

    public Task WhowasAsync(string nick, int count = 5) => SendRawAsync($"WHOWAS {nick} {count}");

    /// <summary>Sends a typing notification via TAGMSG if the server supports it.</summary>
    public Task SendTypingAsync(string target, TypingState state)
    {
        if (!State.Capabilities.IsEnabled(CapabilityNames.MessageTags))
        {
            return Task.CompletedTask;
        }

        var value = state switch
        {
            TypingState.Active => "active",
            TypingState.Paused => "paused",
            _ => "done",
        };

        return SendRawAsync($"@+typing={value} TAGMSG {target}");
    }

    /// <summary>Sends WHO, using WHOX when the server supports it.</summary>
    public Task SendWhoAsync(string target)
    {
        if (_options.UseWhoX && State.Isupport.SupportsWhoX)
        {
            // Fields: token, channel, user, host, server, nick, flags, account, realname.
            return SendRawAsync($"WHO {target} %tcuhsnfar,616");
        }

        return SendRawAsync($"WHO {target}");
    }

    public Task ListChannelsAsync(string? mask = null) =>
        SendRawAsync(string.IsNullOrEmpty(mask) ? "LIST" : $"LIST {mask}");

    public Task RequestBanListAsync(string channel) => SendRawAsync($"MODE {channel} +b");

    public Task RequestNamesAsync(string channel) => SendRawAsync($"NAMES {channel}");

    public Task RequestMotdAsync() => SendRawAsync("MOTD");

    public Task OperAsync(string name, string password) => SendRawAsync($"OPER {name} {password}");

    public Task KnockAsync(string channel, string? reason = null) =>
        SendRawAsync(string.IsNullOrEmpty(reason) ? $"KNOCK {channel}" : $"KNOCK {channel} :{reason}");

    public Task SetRealNameAsync(string realName) => SendRawAsync($"SETNAME :{realName}");

    /// <summary>Adds nicks to the MONITOR list (IRCv3 online notification).</summary>
    public async Task MonitorAddAsync(IEnumerable<string> nicks)
    {
        if (!State.Isupport.SupportsMonitor)
        {
            return;
        }

        var list = nicks.Where(static n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var nick in list)
        {
            State.MonitoredNicks.Add(nick);
        }

        var builder = new StringBuilder();
        foreach (var nick in list)
        {
            if (builder.Length + nick.Length + 1 > 400)
            {
                await SendRawAsync($"MONITOR + {builder}").ConfigureAwait(false);
                builder.Clear();
            }

            if (builder.Length > 0)
            {
                builder.Append(',');
            }

            builder.Append(nick);
        }

        if (builder.Length > 0)
        {
            await SendRawAsync($"MONITOR + {builder}").ConfigureAwait(false);
        }
    }

    public Task MonitorRemoveAsync(IEnumerable<string> nicks)
    {
        var list = nicks.ToList();
        foreach (var nick in list)
        {
            State.MonitoredNicks.Remove(nick);
        }

        return list.Count == 0 ? Task.CompletedTask : SendRawAsync($"MONITOR - {string.Join(',', list)}");
    }

    public Task MonitorListAsync() => SendRawAsync("MONITOR L");

    public Task MonitorClearAsync()
    {
        State.MonitoredNicks.Clear();
        return SendRawAsync("MONITOR C");
    }

    /// <summary>Sends a typing indicator via TAGMSG (client-only tags).</summary>
    public Task SendTypingAsync(string target, string state = "active")
    {
        if (!State.Capabilities.IsEnabled(CapabilityNames.MessageTags))
        {
            return Task.CompletedTask;
        }

        return SendRawAsync($"@+typing={state} TAGMSG {target}");
    }

    /// <summary>Sends a reaction to a message using client-only tags.</summary>
    public Task SendReactionAsync(string target, string messageId, string reaction)
    {
        if (!State.Capabilities.IsEnabled(CapabilityNames.MessageTags))
        {
            return Task.CompletedTask;
        }

        var escaped = IrcTagCodec.Escape(reaction);
        return SendRawAsync($"@+draft/reply={messageId};+draft/react={escaped} TAGMSG {target}");
    }

    /// <summary>
    /// Sends a command with a label and waits for the labelled response
    /// (IRCv3 labeled-response). Falls back to fire and forget when the capability is missing.
    /// </summary>
    public async Task<IReadOnlyList<IrcMessage>> SendLabeledAsync(string line, TimeSpan? timeout = null)
    {
        if (!State.Capabilities.IsEnabled(CapabilityNames.LabeledResponse))
        {
            await SendRawAsync(line).ConfigureAwait(false);
            return [];
        }

        var label = State.Labels.CreateLabel();
        var completion = State.Labels.RegisterAsync(label, timeout ?? TimeSpan.FromSeconds(15));
        await SendRawAsync($"@label={label} {line}").ConfigureAwait(false);
        return await completion.ConfigureAwait(false);
    }

    /// <summary>Requests history for a target using the chathistory capability.</summary>
    public Task RequestChatHistoryAsync(string target, int limit = 50, string subCommand = "LATEST")
    {
        if (!State.Capabilities.IsEnabled(CapabilityNames.ChatHistory))
        {
            return Task.CompletedTask;
        }

        return SendRawAsync($"CHATHISTORY {subCommand} {target} * {limit}");
    }

    public Task QuitAsync(string? message = null) => DisconnectAsync(message ?? _options.QuitMessage);

    /// <summary>Sends a PING with the current timestamp, used for lag measurement.</summary>
    public Task PingAsync() =>
        SendRawAsync($"PING :{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}", SendPriority.Immediate);
}
