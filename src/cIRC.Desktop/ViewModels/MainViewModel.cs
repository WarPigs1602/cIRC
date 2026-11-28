using System.Collections.ObjectModel;
using Avalonia.Threading;
using CIrc.Core.Client;
using CIrc.Core.Configuration;
using CIrc.Core.Localization;
using CIrc.Core.Formatting;
using CIrc.Core.State;
using CIrc.Desktop.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CIrc.Desktop.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly IrcHub _hub;
    private readonly Dictionary<IrcClient, NetworkViewModel> _networkByClient = new();
    private readonly Dictionary<string, ChannelListViewModel> _channelLists = new();
    private readonly Dictionary<string, TypingInfo> _typingStates = new();
    private readonly Dictionary<string, DispatcherTimer> _typingTimers = new();
    private readonly DispatcherTimer _outgoingTypingTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private TypingState _lastOutgoingTyping;
    private bool _wasEmpty = true;
    private bool _disposed;

    private readonly List<string> _inputHistory = new();
    private int _historyIndex = -1;
    private string _historyDraft = string.Empty;

    public MainViewModel(IrcHub hub)
    {
        _hub = hub;

        WireHub();

        foreach (var client in _hub.Clients)
        {
            AttachClient(client);
        }

        _hub.ClientAdded += (_, client) => AttachClient(client);
        _hub.TypingNotification += (_, args) => OnTypingNotification(args);

        Networks.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasNetworks));
            OnPropertyChanged(nameof(SelectedNetwork));
        };

        _outgoingTypingTimer.Tick += (_, _) =>
        {
            SendOutgoingTyping(TypingState.Done);
            _outgoingTypingTimer.Stop();
        };

        var first = Networks.FirstOrDefault(n => n.Client is not null);
        ActiveChannel = first?.ServerChannel;

        if (ActiveChannel is null)
        {
            var placeholder = new NetworkViewModel(this, null, _hub.Localizer.Get("app.name"));
            ActiveChannel = placeholder.ServerChannel;
        }

        StatusText = _hub.Localizer.Get("status.ready");

        _hub.Localizer.LanguageChanged += (_, _) =>
        {
            StatusText = _hub.Localizer.Get("status.ready");
        };

        // Persistent "About / Welcome" page, reachable from the tree at any time.
        var aboutNetwork = new NetworkViewModel(this, null, _hub.Localizer.Get("app.name"));
        SpecialPages.Add(new ChannelViewModel(this, aboutNetwork, _hub.Localizer.Get("menu.helpAbout"), ChannelKind.About));
    }

    public ObservableCollection<NetworkViewModel> Networks { get; } = new();

    public ObservableCollection<ChannelViewModel> SpecialPages { get; } = new();

    public ILocalizer Localizer => _hub.Localizer;

    [ObservableProperty]
    private ChannelViewModel? _activeChannel;

    [ObservableProperty]
    private string _inputText = string.Empty;

    [ObservableProperty]
    private string _statusText;

    [ObservableProperty]
    private bool _showNickList = true;

    [ObservableProperty]
    private string? _typingIndicator;

    [ObservableProperty]
    private bool _showTopicBar = true;

    [ObservableProperty]
    private bool _showStatusBar = true;

    [ObservableProperty]
    private bool _showColorPalette = true;

    [ObservableProperty]
    private bool _isListPage;

    [ObservableProperty]
    private bool _isChannelPage = true;

    /// <summary>When true, the structured welcome screen is shown instead of the chat surface.</summary>
    [ObservableProperty]
    private bool _isWelcome = true;

    /// <summary>True while the persistent About/Welcome page (selected from the tree) is active.</summary>
    [ObservableProperty]
    private bool _isAbout;

    /// <summary>Shows the welcome surface either as the startup overlay or as the persistent About page.</summary>
    public bool ShowWelcomeView => IsWelcome || IsAbout;

    partial void OnIsWelcomeChanged(bool value) => OnPropertyChanged(nameof(ShowWelcomeView));

    partial void OnIsAboutChanged(bool value) => OnPropertyChanged(nameof(ShowWelcomeView));

    public event EventHandler? ScrollRequested;

    public event EventHandler<string?>? QuitRequested;

    public event EventHandler? ShowSettingsRequested;

    public event EventHandler? ShowScriptEditorRequested;

    public event EventHandler<string>? Diagnostic;

    public IrcHub Hub => _hub;

    /// <summary>
    /// The network the active window belongs to. Menu and toolbar connect/disconnect actions
    /// always target this single network instead of every configured one. When the active window
    /// has no network (for example the About page) it falls back to the only configured network,
    /// and stays empty when several networks exist so the user has to pick one.
    /// </summary>
    public NetworkViewModel? SelectedNetwork
    {
        get
        {
            if (ActiveChannel?.Network is { Client: not null } network)
            {
                return network;
            }

            var candidates = Networks.Where(static n => n.Client is not null).ToList();
            return candidates.Count == 1 ? candidates[0] : null;
        }
    }

    /// <summary>True when at least one configured network can be connected individually.</summary>
    public bool HasNetworks => Networks.Any(static n => n.Client is not null);

    partial void OnActiveChannelChanged(ChannelViewModel? value)
    {
        IsListPage = value?.Kind == ChannelKind.List;
        IsChannelPage = value is { Kind: ChannelKind.Server or ChannelKind.Channel or ChannelKind.Query };
        IsAbout = value?.Kind == ChannelKind.About;
        OnPropertyChanged(nameof(SelectedNetwork));

        foreach (var network in Networks)
        {
            foreach (var channel in network.Channels)
            {
                channel.IsActive = channel == value;
            }
        }

        // Send done when switching channels
        if (_lastOutgoingTyping != TypingState.Done)
        {
            SendOutgoingTyping(TypingState.Done);
        }

        value?.MarkRead();
        RequestScroll();
    }

    partial void OnInputTextChanged(string value)
    {
        var client = ActiveChannel?.Network?.Client;
        if (client is null)
        {
            return;
        }

        var isEmpty = string.IsNullOrEmpty(value);

        if (isEmpty && !_wasEmpty)
        {
            SendOutgoingTyping(TypingState.Done);
            _outgoingTypingTimer.Stop();
        }
        else if (!isEmpty && _wasEmpty)
        {
            SendOutgoingTyping(TypingState.Active);
            _outgoingTypingTimer.Start();
        }
        else if (!isEmpty && _lastOutgoingTyping == TypingState.Active)
        {
            _outgoingTypingTimer.Stop();
            _outgoingTypingTimer.Start();
        }

        _wasEmpty = isEmpty;
    }

    private void SendOutgoingTyping(TypingState state)
    {
        var client = ActiveChannel?.Network?.Client;
        if (client is null)
        {
            return;
        }

        if (state == _lastOutgoingTyping)
        {
            return;
        }

        _lastOutgoingTyping = state;

        var target = ActiveChannel?.Kind == ChannelKind.Channel ? ActiveChannel?.Name : null;
        if (target is null)
        {
            return;
        }

        _ = client.SendTypingAsync(target, state);
    }

    // -----------------------------------------------------------------------------------
    // Hub wiring
    // -----------------------------------------------------------------------------------

    private void WireHub()
    {
        _hub.ClientRemoved += (_, client) => RunOnUiThread(() =>
        {
            if (!_networkByClient.Remove(client, out var network))
            {
                return;
            }

            var wasActive = ActiveChannel?.Network == network;
            Networks.Remove(network);
            if (wasActive)
            {
                ActiveChannel = Networks.FirstOrDefault(static n => n.Client is not null)?.ServerChannel
                    ?? SpecialPages.FirstOrDefault();
            }
        });

        _hub.ChatMessageProcessed += (_, args) => OnChatMessageProcessed(args);
        _hub.PrintRequested += (_, tuple) =>
        {
            var (network, target, text) = tuple;
            RunOnUiThread(() => AppendToTarget(network, target, new MessageLine { Kind = MessageKind.Server, Text = text }));
        };
        _hub.ClientPrintRequested += (_, tuple) =>
        {
            var (client, target, text) = tuple;
            RunOnUiThread(() =>
            {
                if (_networkByClient.TryGetValue(client, out var network))
                {
                    var channel = string.IsNullOrEmpty(target) ? network.ServerChannel : network.GetOrCreateChannel(target);
                    Append(channel, new MessageLine { Kind = MessageKind.Server, Text = text });
                }
            });
        };

        _hub.ChannelListStarted += (_, args) => OnChannelListStarted(args.Network);
        _hub.ChannelListEntryReceived += (_, args) => OnChannelListEntry(args.Network, args.Entry);
        _hub.ChannelListEnded += (_, network) => OnChannelListEnded(network);

        _hub.Diagnostic += (_, message) =>
        {
            Diagnostic?.Invoke(this, message);
            RunOnUiThread(() =>
            {
                var nv = Networks.FirstOrDefault(n => n.Client is not null);
                if (nv is not null)
                {
                    Append(nv.ServerChannel, new MessageLine { Kind = MessageKind.System, Text = message });
                }
            });
        };

        _hub.Commands.Feedback += (_, args) =>
        {
            RunOnUiThread(() =>
            {
                var nv = GetOrCreateNetwork(args.Client);
                var channel = string.IsNullOrEmpty(args.Target)
                    ? nv.ServerChannel
                    : nv.GetOrCreateChannel(args.Target);
                Append(channel, new MessageLine
                {
                    Kind = args.IsError ? MessageKind.Error : MessageKind.Server,
                    Text = args.Text,
                });
            });
        };

        _hub.Commands.OpenQueryRequested += (_, tuple) =>
        {
            var (client, nick) = tuple;
            RunOnUiThread(() => GetOrCreateNetwork(client).GetOrCreateChannel(nick, ChannelKind.Query));
        };

        _hub.Commands.CloseWindowRequested += (_, context) =>
        {
            RunOnUiThread(() =>
            {
                if (context.Client is not null && !string.IsNullOrEmpty(context.Target))
                {
                    var nv = GetOrCreateNetwork(context.Client);
                    var channel = nv.Channels.FirstOrDefault(c => c.Name == context.Target);
                    if (channel is not null)
                    {
                        nv.RemoveChannel(channel);
                    }
                }
            });
        };

        _hub.Commands.ClearWindowRequested += (_, context) =>
        {
            RunOnUiThread(() =>
            {
                var nv = GetOrCreateNetwork(context.Client);
                var channel = string.IsNullOrEmpty(context.Target)
                    ? nv.ServerChannel
                    : nv.GetOrCreateChannel(context.Target);
                channel.Messages.Clear();
            });
        };

        _hub.Commands.QuitRequested += (_, message) => QuitRequested?.Invoke(this, message);
    }

    private void OnChannelListStarted(string network)
    {
        if (!_channelLists.TryGetValue(network, out var vm))
        {
            vm = new ChannelListViewModel(_hub, network);
            _channelLists[network] = vm;
        }

        RunOnUiThread(() =>
        {
            var nv = Networks.FirstOrDefault(n => n.Name == network) ?? Networks.FirstOrDefault();
            if (nv is not null)
            {
                vm.Reset();
                ActiveChannel = nv.GetOrCreateChannelListNode(vm);
            }
        });
    }

    private void OnChannelListEntry(string network, ChannelListEntryEventArgs entry)
    {
        if (_channelLists.TryGetValue(network, out var vm))
        {
            RunOnUiThread(() => vm.AddEntry(new ChannelListEntryItem
            {
                Channel = entry.Channel,
                UserCount = entry.UserCount,
                Topic = entry.Topic,
            }));
        }
    }

    private void OnChannelListEnded(string network)
    {
        if (_channelLists.TryGetValue(network, out var vm))
        {
            RunOnUiThread(vm.Finish);
        }
    }

    [RelayCommand]
    private void CloseListPage()
    {
        var listChannel = ActiveChannel?.Kind == ChannelKind.List ? ActiveChannel : null;
        if (listChannel is not null)
        {
            var network = listChannel.Network;
            network.RemoveChannelListNode();
            ActiveChannel = network.ServerChannel;
        }
    }

    public void CloseChannel(ChannelViewModel channel)
    {
        if (channel is null)
        {
            return;
        }

        var network = channel.Network;

        switch (channel.Kind)
        {
            case ChannelKind.Server:
                return;
            case ChannelKind.Channel:
                if (channel.IsJoined && network.Client is { } client)
                {
                    _ = client.PartAsync(channel.Name, _hub.Configuration.Identity.PartMessage);
                }
                network.RemoveChannel(channel);
                break;
            case ChannelKind.List:
                network.RemoveChannelListNode();
                break;
            default:
                network.RemoveChannel(channel);
                break;
        }

        if (ActiveChannel == channel)
        {
            ActiveChannel = network.ServerChannel;
        }
    }


    private void AttachClient(IrcClient client)
    {
        RunOnUiThread(() =>
        {
            var nv = GetOrCreateNetwork(client);

            client.Connected += (_, args) => RunOnUiThread(() =>
            {
                nv.Status = _hub.Localizer.Get("status.connected");
                nv.IsConnected = true;
            });

            client.Registered += (_, args) => RunOnUiThread(() =>
            {
                nv.Status = _hub.Localizer.Get("status.online");
                nv.Nickname = client.Nickname;
                nv.IsRegistered = true;
                nv.IsConnected = true;
            });

            client.Disconnected += (_, args) => RunOnUiThread(() =>
            {
                nv.Status = _hub.Localizer.Get("status.offline");
                nv.IsRegistered = false;
                nv.IsConnected = false;
            });

            client.ChannelJoined += (_, args) => RunOnUiThread(() =>
            {
                var channel = nv.GetOrCreateChannel(args.Channel.Name);
                channel.IsJoined = true;
                RefreshNicks(nv, client, args.Channel);
                if (ActiveChannel is null)
                {
                    ActiveChannel = channel;
                }
            });

            client.ChannelLeft += (_, args) => RunOnUiThread(() =>
            {
                var channel = nv.GetOrCreateChannel(args.Channel.Name);
                channel.IsJoined = false;
                RefreshNicks(nv, client, args.Channel);
            });

            client.UserJoined += (_, args) => RunOnUiThread(() =>
            {
                RefreshNicks(nv, client, args.Channel);
                Append(nv.GetOrCreateChannel(args.Channel.Name), new MessageLine
                {
                    Timestamp = args.Timestamp,
                    Kind = MessageKind.JoinPart,
                    Text = _hub.Localizer.Format("event.join", new Dictionary<string, object?>
                    {
                        ["nick"] = args.User.Nick,
                        ["mask"] = args.User.Mask,
                        ["channel"] = args.Channel.Name,
                    }),
                });
            });

            client.UserParted += (_, args) => RunOnUiThread(() =>
            {
                RefreshNicks(nv, client, args.Channel);
                Append(nv.GetOrCreateChannel(args.Channel.Name), new MessageLine
                {
                    Timestamp = args.Timestamp,
                    Kind = MessageKind.JoinPart,
                    Text = args.Reason is not null
                        ? _hub.Localizer.Format("event.partReason", new Dictionary<string, object?>
                        {
                            ["nick"] = args.User.Nick,
                            ["channel"] = args.Channel.Name,
                            ["reason"] = args.Reason,
                        })
                        : _hub.Localizer.Format("event.part", new Dictionary<string, object?>
                        {
                            ["nick"] = args.User.Nick,
                            ["channel"] = args.Channel.Name,
                        }),
                });
            });

            client.UserQuit += (_, args) => RunOnUiThread(() =>
            {
                foreach (var ch in args.Channels)
                {
                    RefreshNicks(nv, client, ch);
                    if (nv.FindChannel(ch.Name) is { } vm)
                    {
                        Append(vm, new MessageLine
                        {
                            Timestamp = args.Timestamp,
                            Kind = MessageKind.Quit,
                            Text = args.Reason is not null
                                ? _hub.Localizer.Format("event.quitReason", new Dictionary<string, object?>
                                {
                                    ["nick"] = args.User.Nick,
                                    ["reason"] = args.Reason,
                                })
                                : _hub.Localizer.Format("event.quit", new Dictionary<string, object?>
                                {
                                    ["nick"] = args.User.Nick,
                                }),
                        });
                    }
                }
            });

            client.NickChanged += (_, args) => RunOnUiThread(() =>
            {
                foreach (var ch in args.Channels)
                {
                    if (nv.FindChannel(ch.Name) is { } vm)
                    {
                        var member = vm.Nicks.FirstOrDefault(n => n.Nick == args.OldNick);
                        if (member is not null)
                        {
                            member.Nick = args.NewNick;
                            member.DisplayName = args.NewNick;
                        }
                        Append(vm, new MessageLine
                        {
                            Timestamp = args.Timestamp,
                            Kind = MessageKind.Nick,
                            Text = _hub.Localizer.Format("event.nickChange", new Dictionary<string, object?>
                            {
                                ["old"] = args.OldNick,
                                ["new"] = args.NewNick,
                            }),
                        });
                    }
                }
                if (args.IsSelf)
                {
                    nv.Nickname = args.NewNick;
                }
            });

            client.InviteReceived += (_, args) => RunOnUiThread(() =>
            {
                Append(nv.ServerChannel, new MessageLine
                {
                    Kind = MessageKind.Server,
                    Text = _hub.Localizer.Format("event.inviteYou", new Dictionary<string, object?>
                    {
                        ["nick"] = args.InviterNick,
                        ["channel"] = args.ChannelName,
                    }),
                });
            });

            client.TopicChanged += (_, args) => RunOnUiThread(() =>
            {
                var channel = nv.GetOrCreateChannel(args.Channel.Name);
                channel.Topic = args.Topic;
                channel.TopicSetBy = args.SetBy;

                // The initial topic that arrives on join (or from a /topic query) has no author, so it
                // is only reflected in the topic bar. Real topic changes set by someone are also logged
                // in the chat backlog.
                if (args.IsInitial)
                {
                    return;
                }

                Append(channel, new MessageLine
                {
                    Timestamp = args.Timestamp,
                    Kind = MessageKind.Topic,
                    Text = _hub.Localizer.Format("event.topicChanged", new Dictionary<string, object?>
                    {
                        ["nick"] = args.SetBy,
                        ["topic"] = args.Topic,
                    }),
                });
            });

            client.UserKicked += (_, args) => RunOnUiThread(() =>
            {
                var channel = nv.GetOrCreateChannel(args.Channel.Name);
                RefreshNicks(nv, client, args.Channel);
                Append(channel, new MessageLine
                {
                    Timestamp = args.Timestamp,
                    Kind = MessageKind.Kick,
                    Text = args.Reason is not null
                        ? _hub.Localizer.Format("event.kickReason", new Dictionary<string, object?>
                        {
                            ["nick"] = args.User.Nick,
                            ["actor"] = args.ActorNick,
                            ["channel"] = args.Channel.Name,
                            ["reason"] = args.Reason,
                        })
                        : _hub.Localizer.Format("event.kick", new Dictionary<string, object?>
                        {
                            ["nick"] = args.User.Nick,
                            ["actor"] = args.ActorNick,
                            ["channel"] = args.Channel.Name,
                        }),
                });
            });

            client.ModeChanged += (_, args) => RunOnUiThread(() =>
            {
                if (args.Channel is not null)
                {
                    RefreshNicks(nv, client, args.Channel);
                    Append(nv.GetOrCreateChannel(args.Channel.Name), new MessageLine
                    {
                        Timestamp = args.Timestamp,
                        Kind = MessageKind.Mode,
                        Text = _hub.Localizer.Format("event.modeChange", new Dictionary<string, object?>
                        {
                            ["nick"] = args.ActorNick,
                            ["modes"] = args.RawModes,
                            ["target"] = args.Channel.Name,
                        }),
                    });
                }
                else
                {
                    Append(nv.ServerChannel, new MessageLine
                    {
                        Timestamp = args.Timestamp,
                        Kind = MessageKind.Mode,
                        Text = _hub.Localizer.Format("event.userMode", new Dictionary<string, object?>
                        {
                            ["modes"] = args.RawModes,
                        }),
                    });
                }
            });

            client.AwayChanged += (_, args) => RunOnUiThread(() =>
            {
                foreach (var channel in nv.Channels.Where(c => c.Kind == ChannelKind.Channel))
                {
                    foreach (var nick in channel.Nicks)
                    {
                        if (nick.Nick == args.Nick)
                        {
                            nick.IsAway = args.IsAway;
                            nick.AwayMessage = args.AwayMessage;
                        }
                    }
                }
            });
        });
    }

    private NetworkViewModel GetOrCreateNetwork(IrcClient? client)
    {
        if (client is null)
        {
            return Networks.FirstOrDefault() ?? throw new InvalidOperationException("No networks available");
        }

        if (_networkByClient.TryGetValue(client, out var existing))
        {
            return existing;
        }

        var nv = new NetworkViewModel(this, client, client.NetworkName);
        _networkByClient[client] = nv;
        Networks.Add(nv);
        nv.ChannelCreated += (_, channel) => ActiveChannel = channel;
        return nv;
    }

    private void RefreshNicks(NetworkViewModel network, IrcClient client, IrcChannel? channel)
    {
        if (channel is null)
        {
            return;
        }

        var vm = network.GetOrCreateChannel(channel.Name);
        var isupport = client.State.Isupport;

        // The viewer's own rank in the channel drives which moderation actions are offered.
        var viewer = channel.GetMember(client.Nickname);
        var viewerRank = viewer?.Rank ?? 0;
        var opRank = isupport.RankOfMode('o');
        var hasHalfOp = isupport.Prefixes.Any(static p => p.Mode == 'h');
        var staffRank = hasHalfOp ? isupport.RankOfMode('h') : opRank;
        var viewerCanModerate = viewerRank > 0 && viewerRank >= staffRank;

        vm.Nicks.Clear();
        foreach (var member in channel.GetSortedMembers())
        {
            var isSelf = isupport.Comparer.Equals(member.Nick, client.Nickname);
            var outranks = viewerRank > member.Rank;
            var canModerateTarget = viewerCanModerate && outranks && !isSelf;

            // One capability entry per server-supported prefix mode, highest rank first.
            var modeActions = new List<NickModeAction>();
            foreach (var prefix in isupport.Prefixes)
            {
                var modeRank = isupport.RankOfMode(prefix.Mode);
                // Same rank is enough to set/remove this mode on others (equal status included); the
                // viewer must still hold at least the mode themselves and not target themselves.
                var canModerate = viewerRank >= modeRank && viewerRank >= member.Rank && !isSelf;
                var hasMode = member.HasMode(prefix.Mode);
                modeActions.Add(new NickModeAction
                {
                    Mode = prefix.Mode,
                    Symbol = prefix.Symbol,
                    Label = ModeLabel(prefix.Mode),
                    CanGrant = canModerate && !hasMode,
                    CanRemove = canModerate && hasMode,
                });
            }

            vm.Nicks.Add(new NickViewModel
            {
                Owner = vm,
                Nick = member.Nick,
                DisplayName = member.Nick,
                Hostmask = member.User.Mask,
                Rank = member.Rank,
                IsAway = member.User.IsAway,
                AwayMessage = member.User.AwayMessage,
                IsSelf = isSelf,
                Account = member.User.Account,
                IsOperator = member.IsOperator,
                IsHalfOperator = member.IsHalfOperator,
                IsVoiced = member.IsVoiced,
                PrefixSymbols = member.PrefixSymbols,
                PrefixModeActions = modeActions,
                CanKick = canModerateTarget,
                CanBan = canModerateTarget,
            });
        }

        vm.UserCount = channel.MemberCount;
    }

    // -----------------------------------------------------------------------------------
    // Message routing
    // -----------------------------------------------------------------------------------

    private void OnChatMessageProcessed(ProcessedMessageEventArgs e)
    {
        RunOnUiThread(() =>
        {
            var client = e.Client;
            var nv = GetOrCreateNetwork(client);
            var args = e.Message;

            ChannelViewModel channel;
            MessageKind kind;
            string? sender = args.SenderNick;

            var isChannelTarget = !string.IsNullOrEmpty(args.Target) &&
                                  client.State.Isupport.IsChannel(args.Target);

            if (args.IsNotice)
            {
                // Server notices (e.g. NOTICE AUTH during the handshake, or general server
                // broadcasts) carry no user sender and are status information, so they always
                // belong in the status window regardless of the notice display settings.
                if (args.Sender is null)
                {
                    channel = nv.ServerChannel;
                }
                else if (isChannelTarget)
                {
                    channel = nv.GetOrCreateChannel(args.Target!);
                }
                else if (_hub.Configuration.Behaviour.ShowNoticesInActiveWindow && ActiveChannel is { } activeChannel && activeChannel.Network == nv)
                {
                    channel = activeChannel;
                }
                else if (_hub.Configuration.Behaviour.OpenQueryOnNotice)
                {
                    channel = nv.GetOrCreateChannel(args.SenderNick, ChannelKind.Query);
                }
                else
                {
                    channel = nv.ServerChannel;
                }
                kind = MessageKind.Notice;
            }
            else if (args.IsAction)
            {
                channel = isChannelTarget
                    ? nv.GetOrCreateChannel(args.Target!)
                    : nv.GetOrCreateChannel(args.IsPrivate ? args.SenderNick : (args.Target ?? "Server"),
                        args.IsPrivate ? ChannelKind.Query : ChannelKind.Server);
                kind = MessageKind.Action;
            }
            else if (args.IsPrivate)
            {
                if (_hub.Configuration.Behaviour.ShowPrivateMessagesInActiveWindow && ActiveChannel is { } activeChannel && activeChannel.Network == nv)
                {
                    channel = activeChannel;
                }
                else if (_hub.Configuration.Behaviour.OpenQueryOnPrivateMessage)
                {
                    channel = nv.GetOrCreateChannel(args.SenderNick, ChannelKind.Query);
                }
                else
                {
                    channel = nv.ServerChannel;
                }
                kind = MessageKind.Normal;
            }
            else if (isChannelTarget)
            {
                channel = nv.GetOrCreateChannel(args.Target!);
                kind = MessageKind.Normal;
            }
            else
            {
                channel = nv.ServerChannel;
                kind = MessageKind.Server;
            }

            Append(channel, new MessageLine
            {
                Timestamp = args.Timestamp,
                Sender = sender,
                Text = e.Text,
                Kind = kind,
                IsHighlight = e.IsHighlight,
            });
        });
    }

    private void AppendToTarget(string? networkName, string? target, MessageLine line)
    {
        var candidates = string.IsNullOrEmpty(networkName)
            ? Networks.Take(1).ToArray()
            : Networks.Where(n => string.Equals(n.Name, networkName, StringComparison.OrdinalIgnoreCase))
                .Take(2)
                .ToArray();
        var nv = candidates.Length == 1 ? candidates[0] : null;

        if (nv is null)
        {
            return;
        }

        var channel = string.IsNullOrEmpty(target) ? nv.ServerChannel : nv.GetOrCreateChannel(target);
        Append(channel, line);
    }

    private void Append(ChannelViewModel channel, MessageLine line)
    {
        channel.Messages.Add(line);

        var limit = _hub.Configuration.Appearance.Scrollback;
        for (var excess = channel.Messages.Count - limit; excess > 0; excess--)
        {
            channel.Messages.RemoveAt(0);
        }

        if (channel != ActiveChannel)
        {
            channel.UnreadCount++;
            channel.Network.UnreadCount = channel.Network.Channels.Sum(static c => c.UnreadCount);
        }
        else
        {
            RequestScroll();
        }
    }

    private void RequestScroll() => ScrollRequested?.Invoke(this, EventArgs.Empty);

    // -----------------------------------------------------------------------------------
    // Commands
    // -----------------------------------------------------------------------------------

    [RelayCommand]
    private async Task Send()
    {
        var text = InputText;
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        AddInputHistory(text);
        InputText = string.Empty;

        var active = ActiveChannel;
        var network = active?.Network;
        var client = network?.Client;
        var target = active is { Kind: ChannelKind.Server or ChannelKind.Query } && active.Kind == ChannelKind.Server
            ? null
            : active?.Name;

        var context = new CommandContext { Client = client, Target = target };
        await _hub.Commands.ExecuteAsync(text, context).ConfigureAwait(false);
    }

    // -----------------------------------------------------------------------------------
    // Input history
    // -----------------------------------------------------------------------------------

    private void AddInputHistory(string text)
    {
        if (_inputHistory.Count == 0 || _inputHistory[^1] != text)
        {
            _inputHistory.Add(text);
        }

        ResetHistoryNavigation();
    }

    private void ResetHistoryNavigation()
    {
        _historyIndex = _inputHistory.Count;
        _historyDraft = string.Empty;
    }

    /// <summary>Returns the previous (older) entry, capturing the current draft on first use.</summary>
    public string? NavigateHistoryUp(string currentText)
    {
        if (_historyIndex == _inputHistory.Count)
        {
            _historyDraft = currentText;
        }

        if (_inputHistory.Count == 0)
        {
            return null;
        }

        _historyIndex = Math.Max(0, _historyIndex - 1);
        return _inputHistory[_historyIndex];
    }

    /// <summary>Returns the next (newer) entry, or the captured draft once the end is reached.</summary>
    public string? NavigateHistoryDown()
    {
        if (_historyIndex >= _inputHistory.Count)
        {
            return null;
        }

        _historyIndex++;
        return _historyIndex >= _inputHistory.Count ? _historyDraft : _inputHistory[_historyIndex];
    }

    // Concurrent executions stay allowed so a slow handshake on one network never blocks
    // connecting or disconnecting another one.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ConnectNetwork(NetworkViewModel? network) => ConnectNetworkAsync(network ?? SelectedNetwork);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task DisconnectNetwork(NetworkViewModel? network) => DisconnectNetworkAsync(network ?? SelectedNetwork);

    public async Task RemoveNetworkTemporarilyAsync(NetworkViewModel network)
    {
        if (network.Client is { } client)
        {
            await _hub.RemoveNetworkTemporarilyAsync(client).ConfigureAwait(false);
        }
    }

    public async Task StartNetworkTemporarilyAsync(NetworkConfiguration network)
    {
        var client = await _hub.ConnectNetworkAsync(network).ConfigureAwait(false);
        if (client is not null)
        {
            RunOnUiThread(() =>
            {
                IsWelcome = false;
                ActiveChannel = GetOrCreateNetwork(client).ServerChannel;
            });
        }
    }

    /// <summary>
    /// Single connect/disconnect action: connects the network when it is offline and disconnects
    /// it when it is online, so the UI only needs one button or menu entry per network.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ToggleConnection(NetworkViewModel? network)
    {
        var target = network ?? SelectedNetwork;
        return target is { IsConnected: true } ? DisconnectNetworkAsync(target) : ConnectNetworkAsync(target);
    }


    /// <summary>
    /// Connects a single network. Connecting is always network specific: there is no bulk
    /// "connect all", so the caller has to say which network should go online.
    /// </summary>
    public async Task ConnectNetworkAsync(NetworkViewModel? network)
    {
        if (network?.Client is not { } client)
        {
            StatusText = _hub.Localizer.Get("connection.selectNetwork");
            return;
        }

        IsWelcome = false;

        if (!client.IsConnected)
        {
            await client.ConnectAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Disconnects a single network, leaving all other connections untouched.</summary>
    public async Task DisconnectNetworkAsync(NetworkViewModel? network)
    {
        if (network?.Client is not { IsConnected: true } client)
        {
            if (network?.Client is null)
            {
                StatusText = _hub.Localizer.Get("connection.selectNetwork");
            }

            return;
        }

        await client.DisconnectAsync(_hub.Configuration.Identity.QuitMessage).ConfigureAwait(false);
    }

    [RelayCommand]
    private void OpenSettings() => ShowSettingsRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void DismissWelcome() => IsWelcome = false;

    [RelayCommand]
    private void OpenScriptEditor() => ShowScriptEditorRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void LoadScripts() => _hub.LoadAutoScripts();

    [RelayCommand]
    private void Quit() => QuitRequested?.Invoke(this, null);

    [RelayCommand]
    private void ToggleTopicBar() => ShowTopicBar = !ShowTopicBar;

    [RelayCommand]
    private void ToggleStatusBar() => ShowStatusBar = !ShowStatusBar;

    [RelayCommand]
    private void ToggleNickList() => ShowNickList = !ShowNickList;

    // -----------------------------------------------------------------------------------
    // Nick list context menu
    // -----------------------------------------------------------------------------------

    [RelayCommand]
    private void QueryNick(NickViewModel? nick)
    {
        if (nick?.Owner is { } owner)
        {
            ActiveChannel = owner.Network.GetOrCreateChannel(nick.Nick, ChannelKind.Query);
        }
    }

    [RelayCommand]
    private async Task WhoisNick(NickViewModel? nick)
    {
        if (nick?.Owner?.Network?.Client is { } client)
        {
            await client.WhoisAsync(nick.Nick).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private void OpNick(NickViewModel? nick) => SetNickMode(nick, add: true, 'o');

    [RelayCommand]
    private void DeopNick(NickViewModel? nick) => SetNickMode(nick, add: false, 'o');

    [RelayCommand]
    private void VoiceNick(NickViewModel? nick) => SetNickMode(nick, add: true, 'v');

    [RelayCommand]
    private void DevoiceNick(NickViewModel? nick) => SetNickMode(nick, add: false, 'v');

    [RelayCommand]
    private void KickNick(NickViewModel? nick)
    {
        if (nick?.Owner is { Network.Client: { } client } owner)
        {
            _ = client.KickAsync(owner.Name, nick.Nick);
        }
    }

    [RelayCommand]
    private void BanNick(NickViewModel? nick)
    {
        if (nick?.Owner is { Network.Client: { } client } owner)
        {
            var mask = client.State.FindUser(nick.Nick)?.Mask ?? $"{nick.Nick}!*@*";
            _ = client.SetModeAsync(owner.Name, "+b", mask);
        }
    }

    [RelayCommand]
    private void IgnoreNick(NickViewModel? nick)
    {
        if (nick?.Owner is { Network.Client: { } client } owner)
        {
            var mask = client.State.FindUser(nick.Nick)?.Mask ?? $"{nick.Nick}!*@*";
            _hub.Ignores.Add(mask, IgnoreFlags.All, owner.Network.Name);
        }
    }

    [RelayCommand]
    private void InviteNick(NickViewModel? nick)
    {
        if (nick?.Owner is { Network.Client: { } client } owner)
        {
            _ = client.InviteAsync(nick.Nick, owner.Name);
        }
    }

    [RelayCommand]
    private void CtcpVersionNick(NickViewModel? nick)
    {
        if (nick?.Owner?.Network?.Client is { } client)
        {
            _ = client.SendCtcpAsync(nick.Nick, Ctcp.Version);
        }
    }

    [RelayCommand]
    private void CtcpPingNick(NickViewModel? nick)
    {
        if (nick?.Owner?.Network?.Client is { } client)
        {
            _ = client.SendCtcpAsync(nick.Nick, Ctcp.Ping, Environment.TickCount64.ToString());
        }
    }

    [RelayCommand]
    private void CtcpTimeNick(NickViewModel? nick)
    {
        if (nick?.Owner?.Network?.Client is { } client)
        {
            _ = client.SendCtcpAsync(nick.Nick, Ctcp.Time);
        }
    }

    public void SetNickMode(NickViewModel? nick, bool add, char mode)
    {
        if (nick?.Owner is { Network.Client: { } client } owner)
        {
            _ = client.SetMemberModesAsync(owner.Name, add, mode, [nick.Nick]);
        }
    }

    /// <summary>Localized label for a membership mode, falling back to a generic "Mode X" form.</summary>
    private string ModeLabel(char mode) => mode switch
    {
        'q' => _hub.Localizer.Get("nicklist.contextOwner"),
        'a' => _hub.Localizer.Get("nicklist.contextAdmin"),
        'o' => _hub.Localizer.Get("nicklist.contextOp"),
        'h' => _hub.Localizer.Get("nicklist.contextHalfOp"),
        'v' => _hub.Localizer.Get("nicklist.contextVoice"),
        _ => _hub.Localizer.Format("nicklist.contextMode", mode),
    };

    /// <summary>
    /// Connects the networks that are configured for it. The hub only connects a network when the
    /// global "connect on start" behaviour and the network's own auto-connect flag are enabled.
    /// </summary>
    public async Task AutoConnectAsync()
    {
        var hasAutoConnect = _hub.Configuration.Behaviour.AutoConnectOnStart &&
                             _hub.Configuration.Networks.Any(static n => n is { Enabled: true, AutoConnect: true });
        if (hasAutoConnect)
        {
            // Only step aside for the chat surface when something is actually being connected.
            RunOnUiThread(() => IsWelcome = false);
        }

        await _hub.ConnectAutoNetworksAsync().ConfigureAwait(false);
    }

    private static void RunOnUiThread(Action action) =>
        Dispatcher.UIThread.Post(action);

    // -----------------------------------------------------------------------------------
    // Typing notifications
    // -----------------------------------------------------------------------------------

    private void OnTypingNotification(IrcTypingEventArgs args)
    {
        var target = args.Channel ?? args.Nick;
        var key = $"{target}";

        RunOnUiThread(() =>
        {
            if (args.State == TypingState.Done)
            {
                _typingStates.Remove(key);
                if (_typingTimers.TryGetValue(key, out var oldTimer))
                {
                    oldTimer.Stop();
                    _typingTimers.Remove(key);
                }
            }
            else
            {
                _typingStates[key] = new TypingInfo(args.Nick, args.State, DateTimeOffset.Now);

                if (_typingTimers.TryGetValue(key, out var existingTimer))
                {
                    existingTimer.Stop();
                }
                else
                {
                    existingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                    existingTimer.Tick += (_, _) =>
                    {
                        _typingStates.Remove(key);
                        existingTimer.Stop();
                        _typingTimers.Remove(key);
                        UpdateTypingIndicator();
                    };
                    _typingTimers[key] = existingTimer;
                }
                existingTimer.Start();
            }

            UpdateTypingIndicator();
        });
    }

    private void UpdateTypingIndicator()
    {
        var myNick = ActiveChannel?.Network?.Client?.Nickname;
        var active = _typingStates.Values
            .Where(t => t.State == TypingState.Active && (myNick is null || !string.Equals(t.Nick, myNick, StringComparison.OrdinalIgnoreCase)))
            .Select(t => t.Nick).Take(3).ToList();
        var paused = _typingStates.Values
            .Where(t => t.State == TypingState.Paused && (myNick is null || !string.Equals(t.Nick, myNick, StringComparison.OrdinalIgnoreCase)))
            .Select(t => t.Nick).Take(3).ToList();

        if (active.Count == 0 && paused.Count == 0)
        {
            TypingIndicator = null;
            return;
        }

        var sb = new System.Text.StringBuilder();
        if (active.Count > 0)
        {
            var names = string.Join(", ", active);
            sb.Append(active.Count == 1
                ? _hub.Localizer.Format("typing.is", names)
                : _hub.Localizer.Format("typing.are", names));
        }
        else if (paused.Count > 0)
        {
            var names = string.Join(", ", paused);
            sb.Append(_hub.Localizer.Format("typing.stopped", names));
        }

        TypingIndicator = sb.ToString();
    }

    private sealed record TypingInfo(string Nick, TypingState State, DateTimeOffset Since);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        SendOutgoingTyping(TypingState.Done);
        _outgoingTypingTimer.Stop();

        foreach (var timer in _typingTimers.Values)
        {
            timer.Stop();
        }
        _typingTimers.Clear();

        _hub.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
