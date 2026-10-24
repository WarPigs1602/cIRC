using System.Globalization;
using System.Runtime.InteropServices;
using CIrc.Core.Capabilities;
using CIrc.Core.Formatting;
using CIrc.Core.Irc;
using CIrc.Core.Net;
using CIrc.Core.State;

namespace CIrc.Core.Client;

public sealed partial class IrcClient
{
    private IrcWhoisEventArgs? _pendingWhois;
    private string? _whoisTarget;
    private readonly List<string> _motdBuffer = [];

    /// <summary>Raised for inbound CTCP requests and their replies, after auto-answering.</summary>
    public event EventHandler<CtcpEventArgs>? CtcpReceived;

    private void HandleMessage(IrcMessage message)
    {
        // Feed labelled responses and batches first so consumers see the correct context.
        State.Labels.TryHandle(message);
        State.Batches.TryCollect(message, out var batch);

        if (message.IsNumeric)
        {
            HandleNumeric(message, batch);
            NumericReceived?.Invoke(this, new IrcNumericEventArgs(message));
            return;
        }

        switch (message.Command)
        {
            case IrcCommands.Ping:
                _ = SendRawAsync($"PONG :{message.Trailing}", SendPriority.Immediate);
                break;

            case IrcCommands.Pong:
                break;

            case IrcCommands.Error:
                Log($"Server error: {message.Trailing}");
                break;

            case IrcCommands.Cap:
                HandleCapability(message);
                break;

            case IrcCommands.Authenticate:
                _ = HandleAuthenticateAsync(message);
                break;

            case IrcCommands.Join:
                HandleJoin(message, batch);
                break;

            case IrcCommands.Part:
                HandlePart(message, batch);
                break;

            case IrcCommands.Quit:
                HandleQuit(message, batch);
                break;

            case IrcCommands.Nick:
                HandleNick(message);
                break;

            case IrcCommands.Kick:
                HandleKick(message);
                break;

            case IrcCommands.Mode:
                HandleMode(message);
                break;

            case IrcCommands.Topic:
                HandleTopic(message);
                break;

            case IrcCommands.Invite:
                HandleInvite(message);
                break;

            case IrcCommands.PrivMsg:
            case IrcCommands.Notice:
                HandleChatMessage(message, batch, isNotice: message.Command == IrcCommands.Notice);
                break;

            case IrcCommands.TagMsg:
                HandleTagMessage(message, batch);
                break;

            case IrcCommands.Away:
                HandleAway(message);
                break;

            case IrcCommands.Account:
                HandleAccount(message);
                break;

            case IrcCommands.ChgHost:
                HandleChgHost(message);
                break;

            case IrcCommands.SetName:
                HandleSetName(message);
                break;

            case IrcCommands.Batch:
                HandleBatch(message);
                break;

            case IrcCommands.Fail:
            case IrcCommands.Warn:
            case IrcCommands.Note:
                HandleStandardReply(message);
                break;

            case IrcCommands.Metadata:
                HandleMetadata(message);
                break;
        }
    }

    private void HandleBatch(IrcMessage message)
    {
        var closed = State.Batches.HandleBatchCommand(message);
        if (closed is not null)
        {
            State.Labels.TryHandle(message, isBatchEnd: true);
        }
    }

    private void HandleJoin(IrcMessage message, IrcBatch? batch)
    {
        var nick = message.SourceNick;
        if (nick is null)
        {
            return;
        }

        // Replayed chat history must not mutate the live nick list or emit live join events.
        if (batch is { IsChatHistory: true })
        {
            return;
        }

        var channelName = message.GetParameter(0);
        var channel = State.GetOrCreateChannel(channelName);
        var user = State.GetOrCreateUser(nick);
        user.ApplyPrefix(message.Prefix);

        // extended-join: JOIN <channel> <account> :<realname>
        if (State.Capabilities.IsEnabled(CapabilityNames.ExtendedJoin) && message.Parameters.Count >= 3)
        {
            var account = message.GetParameter(1);
            user.Account = account == "*" ? null : account;
            user.RealName = message.GetParameter(2);
        }

        var member = channel.AddMember(user);
        var isSelf = State.IsMe(nick);

        if (isSelf)
        {
            channel.IsJoined = true;
            channel.IsSynchronised = false;
            State.UserName ??= message.Prefix?.User;
            State.Host ??= message.Prefix?.Host;
            ChannelJoined?.Invoke(this, new IrcChannelUserEventArgs
            {
                Channel = channel,
                User = user,
                Member = member,
                IsSelf = true,
                Batch = batch,
            });

            _ = OnSelfJoinedAsync(channel);
        }

        UserJoined?.Invoke(this, new IrcChannelUserEventArgs
        {
            Channel = channel,
            User = user,
            Member = member,
            IsSelf = isSelf,
            Timestamp = message.Timestamp,
            Batch = batch,
        });
    }

    private async Task OnSelfJoinedAsync(IrcChannel channel)
    {
        await SendRawAsync($"MODE {channel.Name}").ConfigureAwait(false);

        if (_options.RequestWhoOnJoin)
        {
            await SendWhoAsync(channel.Name).ConfigureAwait(false);
        }

        if (_options.ChatHistoryLimit > 0 && State.Capabilities.IsEnabled(CapabilityNames.ChatHistory))
        {
            await SendRawAsync($"CHATHISTORY LATEST {channel.Name} * {_options.ChatHistoryLimit}").ConfigureAwait(false);
        }
    }

    private void HandlePart(IrcMessage message, IrcBatch? batch)
    {
        var nick = message.SourceNick;
        if (nick is null)
        {
            return;
        }

        var channelName = message.GetParameter(0);
        var channel = State.FindChannel(channelName);
        if (channel is null)
        {
            return;
        }

        // Replayed chat history must not mutate the live nick list or emit live part events.
        if (batch is { IsChatHistory: true })
        {
            return;
        }

        var user = State.FindUser(nick) ?? State.GetOrCreateUser(nick);
        var member = channel.RemoveMember(nick);
        var isSelf = State.IsMe(nick);
        var reason = message.Parameters.Count > 1 ? message.Trailing : null;

        var args = new IrcChannelUserEventArgs
        {
            Channel = channel,
            User = user,
            Member = member,
            Reason = reason,
            IsSelf = isSelf,
            Timestamp = message.Timestamp,
            Batch = batch,
        };

        if (isSelf)
        {
            channel.IsJoined = false;
            channel.ClearMembers();
            ChannelLeft?.Invoke(this, args);
        }

        UserParted?.Invoke(this, args);

        if (!isSelf)
        {
            State.PruneUsers();
        }
    }

    private void HandleQuit(IrcMessage message, IrcBatch? batch)
    {
        var nick = message.SourceNick;
        if (nick is null)
        {
            return;
        }

        // Replayed chat history must not mutate the live nick list or emit live quit events.
        if (batch is { IsChatHistory: true })
        {
            return;
        }

        var user = State.FindUser(nick) ?? State.GetOrCreateUser(nick);
        var channels = State.GetChannelsWith(nick).ToList();

        foreach (var channel in channels)
        {
            channel.RemoveMember(nick);
        }

        State.RemoveUser(nick);

        UserQuit?.Invoke(this, new IrcQuitEventArgs
        {
            User = user,
            Reason = message.Trailing,
            Channels = channels,
            IsNetSplit = batch?.IsNetSplit == true,
            Timestamp = message.Timestamp,
        });
    }

    private void HandleNick(IrcMessage message)
    {
        var oldNick = message.SourceNick;
        var newNick = message.GetParameter(0);
        if (oldNick is null || string.IsNullOrEmpty(newNick))
        {
            return;
        }

        // Replayed chat history must not rename live users.
        if (State.Batches.Find(message.Batch) is { IsChatHistory: true })
        {
            return;
        }

        var channels = State.GetChannelsWith(oldNick).ToList();
        var user = State.FindUser(oldNick) ?? State.GetOrCreateUser(oldNick);
        var isSelf = State.IsMe(oldNick);

        State.RenameUser(oldNick, newNick);
        if (isSelf)
        {
            State.Nickname = newNick;
        }

        NickChanged?.Invoke(this, new IrcNickChangedEventArgs
        {
            User = user,
            OldNick = oldNick,
            NewNick = newNick,
            IsSelf = isSelf,
            Channels = channels,
            Timestamp = message.Timestamp,
        });
    }

    private void HandleKick(IrcMessage message)
    {
        var channelName = message.GetParameter(0);
        var targetNick = message.GetParameter(1);
        var reason = message.Parameters.Count > 2 ? message.Trailing : null;
        var channel = State.FindChannel(channelName);
        if (channel is null)
        {
            return;
        }

        // Replayed chat history must not mutate the live nick list or emit live kick events.
        if (State.Batches.Find(message.Batch) is { IsChatHistory: true })
        {
            return;
        }

        var user = State.FindUser(targetNick) ?? State.GetOrCreateUser(targetNick);
        var member = channel.RemoveMember(targetNick);
        var isSelf = State.IsMe(targetNick);

        var args = new IrcChannelUserEventArgs
        {
            Channel = channel,
            User = user,
            Member = member,
            Reason = reason,
            ActorNick = message.SourceNick,
            IsSelf = isSelf,
            Timestamp = message.Timestamp,
        };

        UserKicked?.Invoke(this, args);

        if (isSelf)
        {
            channel.IsJoined = false;
            channel.ClearMembers();
            ChannelLeft?.Invoke(this, args);

            if (_options.AutoRejoinOnKick)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(_options.AutoRejoinDelay).ConfigureAwait(false);
                    await JoinAsync(channel.Name, channel.Key).ConfigureAwait(false);
                });
            }
        }
    }

    private void HandleMode(IrcMessage message)
    {
        var target = message.GetParameter(0);
        var modeString = message.GetParameter(1);
        if (string.IsNullOrEmpty(modeString))
        {
            return;
        }

        var isChannel = State.Isupport.IsChannel(target);
        var changes = IrcModeParser.Parse(State.Isupport, modeString, message.Parameters, 2, isChannel);
        IrcChannel? channel = null;

        if (isChannel)
        {
            channel = State.FindChannel(target);
            if (channel is not null)
            {
                ApplyChannelModes(channel, changes);
            }
        }
        else
        {
            ApplyUserModes(changes);
        }

        ModeChanged?.Invoke(this, new IrcModeChangedEventArgs
        {
            Channel = channel,
            Target = target,
            ActorNick = message.SourceNick ?? message.Prefix?.Name ?? "server",
            Changes = changes,
            RawModes = string.Join(' ', message.Parameters.Skip(1)),
            Timestamp = message.Timestamp,
        });
    }

    private void ApplyChannelModes(IrcChannel channel, IReadOnlyList<IrcModeChange> changes)
    {
        foreach (var change in changes)
        {
            switch (change.Type)
            {
                case IrcModeType.Membership when change.Parameter is not null:
                {
                    var member = channel.GetMember(change.Parameter);
                    if (member is null)
                    {
                        var user = State.GetOrCreateUser(change.Parameter);
                        member = channel.AddMember(user);
                    }

                    if (change.Added)
                    {
                        member.AddMode(change.Mode, State.Isupport);
                    }
                    else
                    {
                        member.RemoveMode(change.Mode, State.Isupport);
                    }

                    break;
                }

                case IrcModeType.List when change.Parameter is not null:
                {
                    var list = change.Mode == 'b' ? channel.BanList
                        : change.Mode == State.Isupport.ExceptsMode ? channel.ExceptList
                        : change.Mode == State.Isupport.InvexMode ? channel.InviteList
                        : null;

                    if (list is null)
                    {
                        break;
                    }

                    if (change.Added)
                    {
                        if (!list.Contains(change.Parameter, StringComparer.OrdinalIgnoreCase))
                        {
                            list.Add(change.Parameter);
                        }
                    }
                    else
                    {
                        list.RemoveAll(entry => string.Equals(entry, change.Parameter, StringComparison.OrdinalIgnoreCase));
                    }

                    break;
                }

                default:
                    if (change.Added)
                    {
                        channel.Modes[change.Mode] = change.Parameter;
                    }
                    else
                    {
                        channel.Modes.Remove(change.Mode);
                    }

                    break;
            }
        }
    }

    private void ApplyUserModes(IReadOnlyList<IrcModeChange> changes)
    {
        var modes = new HashSet<char>(State.UserModes);
        foreach (var change in changes)
        {
            if (change.Added)
            {
                modes.Add(change.Mode);
            }
            else
            {
                modes.Remove(change.Mode);
            }
        }

        State.UserModes = string.Concat(modes.OrderBy(static c => c));
    }

    private void HandleTopic(IrcMessage message)
    {
        var channel = State.FindChannel(message.GetParameter(0));
        if (channel is null)
        {
            return;
        }

        channel.Topic = message.Trailing;
        channel.TopicSetBy = message.SourceNick;
        channel.TopicSetAt = message.Timestamp;

        TopicChanged?.Invoke(this, new IrcTopicEventArgs
        {
            Channel = channel,
            Topic = channel.Topic,
            SetBy = message.SourceNick,
            IsInitial = false,
            Timestamp = message.Timestamp,
        });
    }

    private void HandleInvite(IrcMessage message)
    {
        var targetNick = message.GetParameter(0);
        var channelName = message.Parameters.Count > 1 ? message.GetParameter(1) : message.Trailing;

        InviteReceived?.Invoke(this, new IrcInviteEventArgs
        {
            ChannelName = channelName,
            InviterNick = message.SourceNick ?? "server",
            TargetNick = targetNick,
            IsForMe = State.IsMe(targetNick),
        });
    }

    private void HandleChatMessage(IrcMessage message, IrcBatch? batch, bool isNotice)
    {
        var rawTarget = message.GetParameter(0);
        var text = message.Trailing;
        var senderNick = message.SourceNick ?? message.Prefix?.Name ?? string.Empty;

        var target = State.Isupport.StripStatusPrefix(rawTarget, out var statusPrefix);
        var isChannel = State.Isupport.IsChannel(target);
        var channel = isChannel ? State.FindChannel(target) : null;

        IrcUser? sender = null;
        if (!string.IsNullOrEmpty(senderNick) && message.Prefix?.IsServer != true)
        {
            sender = State.GetOrCreateUser(senderNick);
            sender.ApplyPrefix(message.Prefix);
            sender.LastSeen = message.Timestamp;

            if (message.Account is { Length: > 0 } account && account != "*")
            {
                sender.Account = account;
            }

            if (message.HasTag(IrcTagNames.Bot))
            {
                sender.IsBot = true;
            }

            if (channel?.GetMember(senderNick) is { } member)
            {
                member.LastActivity = message.Timestamp;
            }
        }

        CtcpMessage? ctcp = null;
        var isAction = false;
        if (Ctcp.TryParse(text, out var parsed))
        {
            ctcp = parsed;
            isAction = parsed.IsAction;
            if (isAction)
            {
                text = parsed.Arguments;
            }
            else if (!isNotice)
            {
                _ = HandleCtcpRequestAsync(senderNick, parsed);
            }
        }

        var isSelf = State.IsMe(senderNick);

        // CTCP requests and replies are surfaced as status lines rather than raw control text.
        if (ctcp is not null && !isAction)
        {
            if (!isSelf)
            {
                CtcpReceived?.Invoke(this, new CtcpEventArgs
                {
                    SenderNick = senderNick,
                    Target = target,
                    Command = ctcp.Command,
                    Arguments = ctcp.Arguments,
                    IsReply = isNotice,
                    Channel = channel,
                });
            }

            return;
        }

        var args = new IrcNoticeOrMessageEventArgs
        {
            Raw = message,
            Target = target,
            SenderNick = senderNick,
            Sender = sender,
            Channel = channel,
            Text = text,
            IsNotice = isNotice,
            IsAction = isAction,
            IsPrivate = !isChannel,
            IsSelfMessage = isSelf,
            StatusPrefix = string.IsNullOrEmpty(statusPrefix) ? null : statusPrefix,
            Ctcp = ctcp,
            Timestamp = message.Timestamp,
            MessageId = message.MessageId,
            Account = message.Account,
            Batch = batch,
            IsHistorical = batch?.IsChatHistory == true || message.ServerTime is not null && batch?.IsChatHistory == true,
        };

        ChatMessage?.Invoke(this, args);
    }

    private void HandleTagMessage(IrcMessage message, IrcBatch? batch)
    {
        var rawTarget = message.GetParameter(0);
        var target = State.Isupport.StripStatusPrefix(rawTarget, out var statusPrefix);
        var senderNick = message.SourceNick ?? string.Empty;
        var channel = State.Isupport.IsChannel(target) ? State.FindChannel(target) : null;

        if (message.HasTag(IrcTagNames.Typing))
        {
            var typingValue = message.GetTag(IrcTagNames.Typing);
            var state = typingValue switch
            {
                "active" => TypingState.Active,
                "paused" => TypingState.Paused,
                _ => TypingState.Done,
            };

            TypingNotification?.Invoke(this, new IrcTypingEventArgs
            {
                Nick = senderNick,
                Channel = channel?.Name,
                State = state,
            });

            return;
        }
    }

    private string ResolveCtcpVersionReply()
    {
        var version = typeof(IrcClient).Assembly.GetName().Version?.ToString() ?? "1.0.0";
        var platform = $"{RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}";
        var template = _options.Ctcp.VersionReply;
        if (template.Contains("{0}", StringComparison.Ordinal))
        {
            var reply = string.Format(CultureInfo.InvariantCulture, template, version, platform);
            return template.Contains("{1}", StringComparison.Ordinal) ? reply : $"{reply} ({platform})";
        }

        return $"cIRC {version} - IRCv3.2 client ({platform})";
    }

    private async Task HandleCtcpRequestAsync(string senderNick, CtcpMessage ctcp)
    {
        if (string.IsNullOrEmpty(senderNick) || State.IsMe(senderNick))
        {
            return;
        }

        string? reply = ctcp.Command switch
        {
            Ctcp.Version when _options.Ctcp.AnswerVersion => Ctcp.Build(Ctcp.Version, ResolveCtcpVersionReply()),
            Ctcp.Ping when _options.Ctcp.AnswerPing => Ctcp.Build(Ctcp.Ping, ctcp.Arguments),
            Ctcp.Time when _options.Ctcp.AnswerTime => Ctcp.Build(Ctcp.Time, DateTimeOffset.Now.ToString("ddd MMM dd HH:mm:ss yyyy zzz", CultureInfo.InvariantCulture)),
            Ctcp.ClientInfo when _options.Ctcp.AnswerClientInfo => Ctcp.Build(Ctcp.ClientInfo, Ctcp.SupportedCommands),
            Ctcp.Source when _options.Ctcp.AnswerSource => Ctcp.Build(Ctcp.Source, _options.Ctcp.SourceReply),
            Ctcp.UserInfo when _options.Ctcp.AnswerUserInfo => Ctcp.Build(Ctcp.UserInfo, _options.Ctcp.UserInfoReply),
            _ => null,
        };

        if (reply is not null)
        {
            await SendRawAsync($"NOTICE {senderNick} :{reply}").ConfigureAwait(false);
        }
    }

    private void HandleAway(IrcMessage message)
    {
        var nick = message.SourceNick;
        if (nick is null)
        {
            return;
        }

        var user = State.GetOrCreateUser(nick);
        var away = message.Parameters.Count > 0 && !string.IsNullOrEmpty(message.Trailing);
        user.IsAway = away;
        user.AwayMessage = away ? message.Trailing : null;

        if (State.IsMe(nick))
        {
            State.IsAway = away;
            State.AwayMessage = user.AwayMessage;
        }

        AwayChanged?.Invoke(this, new IrcAwayEventArgs
        {
            Nick = nick,
            IsAway = away,
            AwayMessage = user.AwayMessage,
        });
    }

    private void HandleAccount(IrcMessage message)
    {
        var nick = message.SourceNick;
        if (nick is null)
        {
            return;
        }

        var account = message.GetParameter(0);
        var user = State.GetOrCreateUser(nick);
        user.Account = account is "*" or "" ? null : account;

        if (State.IsMe(nick))
        {
            State.Account = user.Account;
        }
    }

    private void HandleChgHost(IrcMessage message)
    {
        var nick = message.SourceNick;
        if (nick is null)
        {
            return;
        }

        var user = State.GetOrCreateUser(nick);
        user.UserName = message.GetParameter(0);
        user.Host = message.GetParameter(1);

        if (State.IsMe(nick))
        {
            State.UserName = user.UserName;
            State.Host = user.Host;
        }
    }

    private void HandleSetName(IrcMessage message)
    {
        var nick = message.SourceNick;
        if (nick is null)
        {
            return;
        }

        var user = State.GetOrCreateUser(nick);
        user.RealName = message.Trailing;

        if (State.IsMe(nick))
        {
            State.RealName = user.RealName;
        }
    }

    private void HandleStandardReply(IrcMessage message)
    {
        var parameters = message.Parameters;
        StandardReply?.Invoke(this, new StandardReplyEventArgs
        {
            Severity = message.Command,
            Command = parameters.Count > 0 ? parameters[0] : string.Empty,
            Code = parameters.Count > 1 ? parameters[1] : string.Empty,
            Context = parameters.Count > 3 ? [.. parameters.Skip(2).Take(parameters.Count - 3)] : [],
            Description = message.Trailing,
        });
    }

    private void HandleMetadata(IrcMessage message)
    {
        var targetNick = message.GetParameter(0);
        var key = message.GetParameter(1);
        var value = message.Parameters.Count > 3 ? message.Trailing : null;

        if (string.IsNullOrEmpty(targetNick) || string.IsNullOrEmpty(key))
        {
            return;
        }

        var user = State.GetOrCreateUser(targetNick);
        if (value is null)
        {
            user.Metadata.Remove(key);
        }
        else
        {
            user.Metadata[key] = value;
        }
    }

    // ---------------------------------------------------------------------------------------
    // Numerics
    // ---------------------------------------------------------------------------------------

    private void HandleNumeric(IrcMessage message, IrcBatch? batch)
    {
        switch (message.Numeric)
        {
            case IrcNumerics.RPL_WELCOME:
                _ = CompleteRegistrationAsync(message);
                break;

            case IrcNumerics.RPL_MYINFO:
                State.ServerName = message.GetParameter(1);
                State.ServerVersion = message.GetParameter(2);
                State.Isupport.AvailableUserModes = message.GetParameterOrNull(3);
                State.Isupport.AvailableChannelModes = message.GetParameterOrNull(4);
                break;

            case IrcNumerics.RPL_ISUPPORT:
                State.Isupport.Apply(message);
                State.RebuildIndexes();
                break;

            case IrcNumerics.RPL_UMODEIS:
                State.UserModes = message.GetParameter(1).TrimStart('+');
                break;

            case IrcNumerics.RPL_NAMREPLY:
                HandleNamesReply(message);
                break;

            case IrcNumerics.RPL_ENDOFNAMES:
                HandleEndOfNames(message);
                break;

            case IrcNumerics.RPL_TOPIC:
                HandleTopicReply(message);
                break;

            case IrcNumerics.RPL_NOTOPIC:
                if (State.FindChannel(message.GetParameter(1)) is { } noTopicChannel)
                {
                    noTopicChannel.Topic = null;
                }

                break;

            case IrcNumerics.RPL_TOPICWHOTIME:
                HandleTopicWhoTime(message);
                break;

            case IrcNumerics.RPL_CHANNELMODEIS:
                HandleChannelModeIs(message);
                break;

            case IrcNumerics.RPL_CREATIONTIME:
                if (State.FindChannel(message.GetParameter(1)) is { } createdChannel &&
                    long.TryParse(message.GetParameter(2), CultureInfo.InvariantCulture, out var created))
                {
                    createdChannel.CreatedAt = DateTimeOffset.FromUnixTimeSeconds(created);
                }

                break;

            case IrcNumerics.RPL_WHOREPLY:
                HandleWhoReply(message);
                break;

            case IrcNumerics.RPL_WHOSPCRPL:
                HandleWhoXReply(message);
                break;

            case IrcNumerics.RPL_ENDOFWHO:
                if (State.FindChannel(message.GetParameter(1)) is { } whoChannel)
                {
                    whoChannel.HasWhoData = true;
                }

                break;

            case IrcNumerics.RPL_BANLIST:
                AddListEntry(message, static c => c.BanList);
                break;

            case IrcNumerics.RPL_EXCEPTLIST:
                AddListEntry(message, static c => c.ExceptList);
                break;

            case IrcNumerics.RPL_INVITELIST:
                AddListEntry(message, static c => c.InviteList);
                break;

            case IrcNumerics.RPL_AWAY:
                if (State.FindUser(message.GetParameter(1)) is { } awayUser)
                {
                    awayUser.IsAway = true;
                    awayUser.AwayMessage = message.Trailing;
                }

                break;

            case IrcNumerics.RPL_NOWAWAY:
                State.IsAway = true;
                break;

            case IrcNumerics.RPL_UNAWAY:
                State.IsAway = false;
                State.AwayMessage = null;
                break;

            case IrcNumerics.RPL_WHOISUSER:
                StartWhois(message);
                break;

            case IrcNumerics.RPL_WHOISCHANNELS:
                _pendingWhois?.Channels.AddRange(message.Trailing.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                break;

            case IrcNumerics.RPL_WHOISSERVER:
                if (_pendingWhois is not null)
                {
                    _pendingWhois.User.Server = message.GetParameter(2);
                    _pendingWhois.ExtraLines.Add($"{message.GetParameter(2)} :{message.Trailing}");
                }

                break;

            case IrcNumerics.RPL_WHOISACCOUNT:
                if (_pendingWhois is not null)
                {
                    _pendingWhois.User.Account = message.GetParameter(2);
                }

                break;

            case IrcNumerics.RPL_WHOISIDLE:
                if (_pendingWhois is not null &&
                    long.TryParse(message.GetParameter(2), CultureInfo.InvariantCulture, out var idle))
                {
                    _pendingWhois.User.IdleTime = TimeSpan.FromSeconds(idle);
                    if (long.TryParse(message.GetParameter(3), CultureInfo.InvariantCulture, out var signon))
                    {
                        _pendingWhois.User.SignOnTime = DateTimeOffset.FromUnixTimeSeconds(signon);
                    }
                }

                break;

            case IrcNumerics.RPL_WHOISOPERATOR:
                if (_pendingWhois is not null)
                {
                    _pendingWhois.User.IsOperator = true;
                    _pendingWhois.ExtraLines.Add(message.Trailing);
                }

                break;

            case IrcNumerics.RPL_WHOISCERTFP:
                if (_pendingWhois is not null)
                {
                    _pendingWhois.User.CertificateFingerprint = message.Trailing;
                    _pendingWhois.ExtraLines.Add(message.Trailing);
                }

                break;

            case IrcNumerics.RPL_WHOISMODES:
            case IrcNumerics.RPL_WHOISHOST:
            case IrcNumerics.RPL_WHOISACTUALLY:
            case IrcNumerics.RPL_WHOISSPECIAL:
            case IrcNumerics.RPL_WHOISREGNICK:
                _pendingWhois?.ExtraLines.Add(message.Trailing);
                break;

            case IrcNumerics.RPL_ENDOFWHOIS:
                if (_pendingWhois is not null)
                {
                    WhoisReceived?.Invoke(this, _pendingWhois);
                    _pendingWhois = null;
                }

                break;

            case IrcNumerics.RPL_LIST:
                ChannelListEntry?.Invoke(this, new ChannelListEntryEventArgs
                {
                    Channel = message.GetParameter(1),
                    UserCount = int.TryParse(message.GetParameter(2), CultureInfo.InvariantCulture, out var count) ? count : 0,
                    Topic = message.Trailing,
                });
                break;

            case IrcNumerics.RPL_MOTDSTART:
                _motdBuffer.Clear();
                _motdBuffer.Add(message.Trailing);
                break;

            case IrcNumerics.RPL_MOTD:
                _motdBuffer.Add(message.Trailing);
                break;

            case IrcNumerics.RPL_ENDOFMOTD:
            case IrcNumerics.ERR_NOMOTD:
                State.Motd.Clear();
                State.Motd.AddRange(_motdBuffer);
                MotdCompleted?.Invoke(this, string.Join(Environment.NewLine, _motdBuffer));
                _motdBuffer.Clear();
                break;

            case IrcNumerics.ERR_NICKNAMEINUSE:
            case IrcNumerics.ERR_ERRONEUSNICKNAME:
            case IrcNumerics.ERR_UNAVAILRESOURCE:
                _ = HandleNicknameInUseAsync(message);
                break;

            case IrcNumerics.RPL_MONONLINE:
            case IrcNumerics.RPL_MONOFFLINE:
                HandleMonitorNumeric(message);
                break;

            case IrcNumerics.RPL_MONLIST:
                foreach (var nick in message.Trailing.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    State.MonitoredNicks.Add(nick.Split('!')[0]);
                }

                break;

            case >= IrcNumerics.RPL_LOGGEDIN and <= IrcNumerics.RPL_SASLMECHS:
                _ = HandleSaslNumericAsync(message);
                break;

            default:
                // Any WHOIS reply the client doesn't special-case (e.g. RPL_WHOISSECURE 671,
                // bot 335) is folded into the pending WHOIS output so it isn't lost or printed
                // raw elsewhere. Numerics that arrive outside of a WHOIS are unaffected.
                if (_pendingWhois is not null
                    && message.Numeric != IrcNumerics.RPL_AWAY)
                {
                    _pendingWhois.ExtraLines.Add($"{_pendingWhois.User.Nick} {message.Trailing}");
                }

                break;
        }
    }

    private void StartWhois(IrcMessage message)
    {
        var nick = message.GetParameter(1);
        var user = State.GetOrCreateUser(nick);
        user.UserName = message.GetParameter(2);
        user.Host = message.GetParameter(3);
        user.RealName = message.Trailing;
        _pendingWhois = new IrcWhoisEventArgs { User = user, Target = _whoisTarget };
        _whoisTarget = null;
    }

    private void AddListEntry(IrcMessage message, Func<IrcChannel, List<string>> selector)
    {
        var channel = State.FindChannel(message.GetParameter(1));
        if (channel is null)
        {
            return;
        }

        var mask = message.GetParameter(2);
        var list = selector(channel);
        if (!string.IsNullOrEmpty(mask) && !list.Contains(mask, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(mask);
        }
    }

    private void HandleNamesReply(IrcMessage message)
    {
        // RPL_NAMREPLY: <me> <symbol> <channel> :<names>
        var channelName = message.GetParameter(2);
        var channel = State.GetOrCreateChannel(channelName);

        foreach (var entry in message.Trailing.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var withoutPrefixes = State.Isupport.SplitMemberPrefixes(entry, out var prefixes);
            if (withoutPrefixes.Length == 0)
            {
                continue;
            }

            string nick = withoutPrefixes;
            string? userName = null;
            string? host = null;

            // userhost-in-names: nick!user@host
            var bang = withoutPrefixes.IndexOf('!');
            var at = withoutPrefixes.IndexOf('@');
            if (bang > 0 && at > bang)
            {
                nick = withoutPrefixes[..bang];
                userName = withoutPrefixes[(bang + 1)..at];
                host = withoutPrefixes[(at + 1)..];
            }

            var user = State.GetOrCreateUser(nick);
            if (userName is not null)
            {
                user.UserName = userName;
                user.Host = host;
            }

            var member = channel.AddMember(user);
            var modes = prefixes.Select(symbol => State.Isupport.ModeForSymbol(symbol))
                .Where(static mode => mode.HasValue)
                .Select(static mode => mode!.Value)
                .ToList();

            if (modes.Count > 0)
            {
                member.SetModes(modes, State.Isupport);
            }
        }
    }

    private void HandleEndOfNames(IrcMessage message)
    {
        var channel = State.FindChannel(message.GetParameter(1));
        if (channel is null)
        {
            return;
        }

        channel.IsSynchronised = true;
        NamesSynchronised?.Invoke(this, channel);
    }

    private void HandleTopicReply(IrcMessage message)
    {
        var channel = State.GetOrCreateChannel(message.GetParameter(1));
        channel.Topic = message.Trailing;

        TopicChanged?.Invoke(this, new IrcTopicEventArgs
        {
            Channel = channel,
            Topic = channel.Topic,
            IsInitial = true,
        });
    }

    private void HandleTopicWhoTime(IrcMessage message)
    {
        var channel = State.FindChannel(message.GetParameter(1));
        if (channel is null)
        {
            return;
        }

        channel.TopicSetBy = message.GetParameter(2);
        if (long.TryParse(message.GetParameter(3), CultureInfo.InvariantCulture, out var seconds))
        {
            channel.TopicSetAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
    }

    private void HandleChannelModeIs(IrcMessage message)
    {
        var channel = State.FindChannel(message.GetParameter(1));
        if (channel is null)
        {
            return;
        }

        channel.Modes.Clear();
        var changes = IrcModeParser.Parse(State.Isupport, message.GetParameter(2), message.Parameters, 3);
        ApplyChannelModes(channel, changes);

        ModeChanged?.Invoke(this, new IrcModeChangedEventArgs
        {
            Channel = channel,
            Target = channel.Name,
            ActorNick = message.Prefix?.Name ?? "server",
            Changes = changes,
            RawModes = string.Join(' ', message.Parameters.Skip(2)),
        });
    }

    private void HandleWhoReply(IrcMessage message)
    {
        // RPL_WHOREPLY: <me> <channel> <user> <host> <server> <nick> <flags> :<hops> <realname>
        var channelName = message.GetParameter(1);
        var nick = message.GetParameter(5);
        if (string.IsNullOrEmpty(nick))
        {
            return;
        }

        var user = State.GetOrCreateUser(nick);
        user.UserName = message.GetParameter(2);
        user.Host = message.GetParameter(3);
        user.Server = message.GetParameter(4);

        var flags = message.GetParameter(6);
        var oldAway = user.IsAway;
        ApplyWhoFlags(user, flags, channelName);

        if (oldAway != user.IsAway)
        {
            AwayChanged?.Invoke(this, new IrcAwayEventArgs
            {
                Nick = nick,
                Channel = channelName,
                IsAway = user.IsAway,
                AwayMessage = user.AwayMessage,
            });
        }

        var trailing = message.Trailing;
        var space = trailing.IndexOf(' ');
        user.RealName = space > 0 ? trailing[(space + 1)..] : trailing;
    }

    private void HandleWhoXReply(IrcMessage message)
    {
        // Requested as %tcuhsnfar: <me> <token> <channel> <user> <host> <server> <nick> <flags> <account> :<realname>
        if (message.Parameters.Count < 9)
        {
            return;
        }

        var channelName = message.GetParameter(2);
        var nick = message.GetParameter(6);
        if (string.IsNullOrEmpty(nick))
        {
            return;
        }

        var user = State.GetOrCreateUser(nick);
        user.UserName = message.GetParameter(3);
        user.Host = message.GetParameter(4);
        user.Server = message.GetParameter(5);

        var flags = message.GetParameter(7);
        var oldAway = user.IsAway;
        ApplyWhoFlags(user, flags, channelName);

        var account = message.GetParameter(8);
        user.Account = account is "0" or "*" or "" ? null : account;
        user.RealName = message.Trailing;

        if (oldAway != user.IsAway)
        {
            AwayChanged?.Invoke(this, new IrcAwayEventArgs
            {
                Nick = nick,
                Channel = channelName,
                IsAway = user.IsAway,
                AwayMessage = user.AwayMessage,
            });
        }
    }

    private void ApplyWhoFlags(IrcUser user, string flags, string? channelName)
    {
        user.IsAway = flags.Contains('G');
        user.IsOperator = flags.Contains('*');
        user.IsBot = flags.Contains('B');
        user.IsSecure = flags.Contains('s') || flags.Contains('S');

        if (string.IsNullOrEmpty(channelName) || channelName == "*")
        {
            return;
        }

        var channel = State.FindChannel(channelName);
        var member = channel?.GetMember(user.Nick);
        if (channel is null || member is null)
        {
            return;
        }

        var modes = flags.Where(State.Isupport.IsPrefixSymbol)
            .Select(symbol => State.Isupport.ModeForSymbol(symbol))
            .Where(static mode => mode.HasValue)
            .Select(static mode => mode!.Value)
            .ToList();

        if (modes.Count > 0)
        {
            member.SetModes(modes, State.Isupport);
        }
    }

    private void HandleMonitorNumeric(IrcMessage message)
    {
        var online = message.Numeric == IrcNumerics.RPL_MONONLINE;
        var nicks = new List<string>();

        foreach (var entry in message.Trailing.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var nick = entry.Split('!')[0];
            nicks.Add(nick);

            var user = State.GetOrCreateUser(nick);
            user.IsMonitored = true;
            user.IsOnline = online;

            if (IrcPrefix.Parse(entry) is { } prefix)
            {
                user.ApplyPrefix(prefix);
            }
        }

        if (nicks.Count > 0)
        {
            MonitorChanged?.Invoke(this, new IrcMonitorEventArgs(nicks, online));
        }
    }
}
