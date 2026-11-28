using System.Collections.Generic;
using System.Net.Sockets;
using System.Text.Json;
using CIrc.Core.Capabilities;
using CIrc.Core.Configuration;
using CIrc.Core.Irc;
using CIrc.Core.Localization;
using CIrc.Core.Logging;
using CIrc.Core.Net;
using CIrc.Core.Plugins;
using CIrc.Core.Scripting;

namespace CIrc.Core.Client;

/// <summary>
/// A chat message after ignore filtering, script processing and logging.
/// </summary>
public sealed class ProcessedMessageEventArgs : EventArgs
{
    public required IrcClient Client { get; init; }

    public required IrcNoticeOrMessageEventArgs Message { get; init; }

    /// <summary>Text after scripts had a chance to rewrite it.</summary>
    public required string Text { get; init; }

    public bool IsHighlight { get; init; }
}

public sealed class ScriptCommandRegistration
{
    public required string Name { get; init; }

    public string? Description { get; init; }

    public required string OwnerId { get; init; }

    public required Func<ScriptCommandContext, bool> Handler { get; init; }
}

/// <summary>
/// Central coordinator: owns all network clients, the configuration, localisation, logging,
/// scripting engines and modules. Front-ends talk to the hub instead of individual clients.
/// </summary>
public sealed class IrcHub : IScriptHost, IModuleContext, IAsyncDisposable
{
    private readonly List<IrcClient> _clients = [];
    private readonly Dictionary<Guid, IrcClient> _networkClients = new();
    private readonly Dictionary<Guid, string> _networkConfigurationSnapshots = new();
    private readonly HashSet<Guid> _temporarilyRemovedNetworks = [];
    private readonly HashSet<Guid> _startupNetworkIds = [];
    private readonly List<IScriptEngine> _engines = [];
    private readonly Dictionary<string, ScriptCommandRegistration> _scriptCommands = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Action<IrcClient>> _clientSubscribers = [];
    private readonly Timer _tickTimer;
    private IdentServer? _identServer;

    public IrcHub(ConfigurationManager configurationManager, ILocalizer localizer)
    {
        ConfigManager = configurationManager;
        Localizer = localizer;
        StsPolicies = new StsPolicyStore(ConfigurationManager.GetStsPolicyPath());
        Logger = new ChatLogger(Configuration.Logging);
        Ignores = new IgnoreList { Rules = Configuration.Ignores };
        Modules = new ModuleLoader(this);
        Commands = new CommandProcessor(this);

        Modules.Diagnostic += (_, message) => Log(message);
        Logger.Error += (_, message) => Log($"Logging error: {message}");

        _tickTimer = new Timer(_ => TickEngines(), null, TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(500));
        StartIdentServer();
    }

    public ConfigurationManager ConfigManager { get; }

    public ClientConfiguration Configuration => ConfigManager.Configuration;

    public ILocalizer Localizer { get; }

    public StsPolicyStore StsPolicies { get; }

    public ChatLogger Logger { get; }

    public IgnoreList Ignores { get; }

    public ModuleLoader Modules { get; }

    public CommandProcessor Commands { get; }

    public IReadOnlyList<IrcClient> Clients => _clients;

    public IReadOnlyList<IScriptEngine> ScriptEngines => _engines;

    public IReadOnlyList<ScriptCommandRegistration> ScriptCommands => [.. _scriptCommands.Values];

    public string DataDirectory => ConfigurationManager.GetDataDirectory();

    public string ScriptDirectory => string.IsNullOrWhiteSpace(Configuration.Scripting.ScriptDirectory)
        ? ConfigurationManager.GetScriptDirectory()
        : Configuration.Scripting.ScriptDirectory;

    public event EventHandler<IrcClient>? ClientAdded;

    public event EventHandler<IrcClient>? ClientRemoved;

    public event EventHandler<ProcessedMessageEventArgs>? ChatMessageProcessed;

    /// <summary>Raised when a script or module wants to print into a window.</summary>
    public event EventHandler<(string? Network, string? Target, string Text)>? PrintRequested;

    public event EventHandler<(IrcClient Client, string? Target, string Text)>? ClientPrintRequested;

    /// <summary>Raised when a /LIST session begins for a network.</summary>
    public event EventHandler<(string Network, string? Target)>? ChannelListStarted;

    /// <summary>Raised for each channel returned by an active /LIST session.</summary>
    public event EventHandler<(string Network, ChannelListEntryEventArgs Entry)>? ChannelListEntryReceived;

    /// <summary>Raised when a /LIST session ends for a network.</summary>
    public event EventHandler<string>? ChannelListEnded;

    public event EventHandler<string>? Diagnostic;

    public event EventHandler<IrcTypingEventArgs>? TypingNotification;

    // -----------------------------------------------------------------------------------
    // Networks
    // -----------------------------------------------------------------------------------

    /// <summary>Creates a client for the given network configuration.</summary>
    public IrcClient AddNetwork(NetworkConfiguration network)
    {
        if (_networkClients.TryGetValue(network.Id, out var existing))
        {
            return existing;
        }

        var options = network.ToClientOptions(Configuration);
        var client = new IrcClient(options, StsPolicies);
        _clients.Add(client);
        _networkClients[network.Id] = client;
        _networkConfigurationSnapshots[network.Id] = CreateNetworkConfigurationSnapshot(network);

        AttachHubPipeline(client, network);
        ClientAdded?.Invoke(this, client);

        foreach (var subscriber in _clientSubscribers)
        {
            subscriber(client);
        }

        return client;
    }

    public IrcClient? FindClient(string? networkName)
    {
        if (string.IsNullOrWhiteSpace(networkName))
        {
            return _clients.FirstOrDefault(static c => c.IsRegistered) ?? _clients.FirstOrDefault();
        }

        var matches = _clients.Where(c =>
            c.Options.NetworkName.Equals(networkName, StringComparison.OrdinalIgnoreCase) ||
            c.NetworkName.Equals(networkName, StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public async Task RemoveNetworkTemporarilyAsync(Guid networkId, string? quitMessage = null)
    {
        _temporarilyRemovedNetworks.Add(networkId);
        if (_networkClients.TryGetValue(networkId, out var client))
        {
            await RemoveClientAsync(client, quitMessage).ConfigureAwait(false);
        }
    }

    public async Task RemoveClientAsync(IrcClient client, string? quitMessage = null)
    {
        _clients.Remove(client);
        foreach (var networkId in _networkClients.Where(pair => pair.Value == client).Select(static pair => pair.Key).ToArray())
        {
            _networkClients.Remove(networkId);
            _networkConfigurationSnapshots.Remove(networkId);
        }
        await client.DisconnectAsync(quitMessage).ConfigureAwait(false);
        await client.DisposeAsync().ConfigureAwait(false);
        ClientRemoved?.Invoke(this, client);
    }

    public async Task RemoveNetworkTemporarilyAsync(IrcClient client, string? quitMessage = null)
    {
        foreach (var networkId in _networkClients.Where(pair => pair.Value == client).Select(static pair => pair.Key))
        {
            _temporarilyRemovedNetworks.Add(networkId);
        }

        await RemoveClientAsync(client, quitMessage).ConfigureAwait(false);
    }

    /// <summary>Creates clients for all enabled networks in the configuration.</summary>
    public void LoadNetworksFromConfiguration()
    {
        LoadNetworksFromConfiguration(static _ => true);
    }

    /// <summary>Loads only enabled favorite networks, for application startup.</summary>
    public void LoadFavoriteNetworksFromConfiguration()
    {
        _startupNetworkIds.UnionWith(Configuration.Networks.Select(static network => network.Id));
        LoadNetworksFromConfiguration(static network => network.IsFavorite);
    }

    /// <summary>Applies settings, adding favorites and networks newly created this session.</summary>
    public void ApplyNetworkConfiguration()
    {
        _ = ApplyNetworkConfigurationAsync();
    }

    private string CreateNetworkConfigurationSnapshot(NetworkConfiguration network)
    {
        return JsonSerializer.Serialize(new
        {
            Network = network,
            Configuration.Identity,
            Configuration.Proxy,
            Configuration.Behaviour,
            Configuration.Appearance,
        }, ConfigurationManager.JsonOptions);
    }

    public Task ApplyNetworkConfigurationAsync()
    {
        Logger.ApplyConfiguration(Configuration.Logging);
        Ignores.Rules = Configuration.Ignores;
        var removalTasks = new List<Task>();

        foreach (var pair in _networkClients.ToArray())
        {
            var network = Configuration.Networks.FirstOrDefault(candidate =>
                candidate.Id == pair.Key);

            var optionsChanged = network is not null &&
                (!_networkConfigurationSnapshots.TryGetValue(pair.Key, out var snapshot) ||
                 !string.Equals(snapshot, CreateNetworkConfigurationSnapshot(network), StringComparison.Ordinal));

            if (network is null || !network.Enabled || optionsChanged)
            {
                removalTasks.Add(RemoveClientAsync(pair.Value, Configuration.Identity.QuitMessage));
            }
        }

        LoadNetworksFromConfiguration(network =>
            network.IsFavorite || !_startupNetworkIds.Contains(network.Id));
        StartIdentServer();
        return Task.WhenAll(removalTasks);
    }

    private void LoadNetworksFromConfiguration(Func<NetworkConfiguration, bool> shouldLoad)
    {
        foreach (var network in Configuration.Networks.Where(network => network.Enabled && shouldLoad(network)))
        {
            if (!_temporarilyRemovedNetworks.Contains(network.Id) && !_networkClients.ContainsKey(network.Id))
            {
                AddNetwork(network);
            }
        }

        StartIdentServer();
    }

    // -----------------------------------------------------------------------------------
    // Ident server
    // -----------------------------------------------------------------------------------

    /// <summary>
    /// Starts (or restarts) the built in ident server according to the current configuration.
    /// Calling this after a settings change makes the new configuration take effect immediately.
    /// </summary>
    public void StartIdentServer()
    {
        // Restart so changes to the enabled flag or port are applied.
        _identServer?.Stop();
        _identServer = null;

        var settings = Configuration.Identd;
        if (!settings.Enabled)
        {
            return;
        }

        _identServer = new IdentServer(settings.Port, ResolveIdentUsername);
        try
        {
            _identServer.Start();
        }
        catch (SocketException ex)
        {
            Diagnostic?.Invoke(this, $"Ident server could not bind to port {settings.Port}: {ex.Message}");
            _identServer = null;
        }
        catch (Exception ex)
        {
            Diagnostic?.Invoke(this, $"Ident server failed to start: {ex.Message}");
            _identServer = null;
        }
    }

    private string? ResolveIdentUsername(int localPort)
    {
        var client = _clients.FirstOrDefault(c => c.IsConnected && c.LocalPort == localPort);
        if (client is not null)
        {
            return client.Options.UserName;
        }

        var settings = Configuration.Identd;
        return string.IsNullOrEmpty(settings.Username) ? Configuration.Identity.UserName : settings.Username;
    }

    /// <summary>
    /// Connects exactly one network, creating its client on demand. This is the only way to
    /// establish a connection: there is deliberately no "connect all" counterpart, so callers
    /// always have to name the network they want.
    /// </summary>
    public async Task<IrcClient?> ConnectNetworkAsync(NetworkConfiguration network)
    {
        if (!network.Enabled)
        {
            Log(Localizer.Format("connection.networkDisabled", network.Name));
            return null;
        }

        _temporarilyRemovedNetworks.Remove(network.Id);
        var client = _networkClients.TryGetValue(network.Id, out var existing) ? existing : AddNetwork(network);
        if (!client.IsConnected)
        {
            await client.ConnectAsync().ConfigureAwait(false);
        }

        return client;
    }

    /// <summary>Connects the configured network with the given name, if it exists.</summary>
    public async Task<IrcClient?> ConnectNetworkAsync(string networkName)
    {
        if (Configuration.FindNetwork(networkName) is { } network)
        {
            return await ConnectNetworkAsync(network).ConfigureAwait(false);
        }

        // No configured network: an already running client (e.g. created by /server host) still counts.
        var client = FindClient(networkName);
        if (client is null)
        {
            Log(Localizer.Format("connection.networkUnknown", networkName));
            return null;
        }

        if (!client.IsConnected)
        {
            await client.ConnectAsync().ConfigureAwait(false);
        }

        return client;
    }

    /// <summary>
    /// Connects only the networks that are explicitly configured for it: the global
    /// "connect on start" behaviour must be enabled and the network itself must have
    /// auto-connect switched on. Every other network stays offline until the user
    /// connects it individually.
    /// </summary>
    public async Task ConnectAutoNetworksAsync()
    {
        if (!Configuration.Behaviour.AutoConnectOnStart)
        {
            return;
        }

        foreach (var network in Configuration.Networks.Where(static n => n is { Enabled: true, IsFavorite: true, AutoConnect: true }).ToList())
        {
            await ConnectNetworkAsync(network).ConfigureAwait(false);
        }
    }

    /// <summary>Disconnects a single network without touching the other connections.</summary>
    public async Task DisconnectNetworkAsync(string networkName, string? quitMessage = null)
    {
        if (FindClient(networkName) is { IsConnected: true } client)
        {
            await client.DisconnectAsync(quitMessage ?? Configuration.Identity.QuitMessage).ConfigureAwait(false);
        }
    }

    /// <summary>Disconnects every client. Reserved for shutting the application down.</summary>
    public async Task DisconnectAllAsync(string? quitMessage = null)
    {
        foreach (var client in _clients.ToList())
        {
            if (client.IsConnected)
            {
                await client.DisconnectAsync(quitMessage ?? Configuration.Identity.QuitMessage).ConfigureAwait(false);
            }
        }
    }

    private void AttachHubPipeline(IrcClient client, NetworkConfiguration network)
    {
        client.ChatMessage += (_, args) => ProcessChatMessage(client, args);
        client.CtcpReceived += (_, args) => OnCtcpReceived(client, args);

        client.WhoisReceived += (_, whois) => PrintWhois(client, whois);
        client.ChannelListEntry += (_, entry) =>
            ChannelListEntryReceived?.Invoke(this, (client.NetworkName, entry));

        client.RawLine += (_, args) =>
        {
            Logger.LogRaw(client.NetworkName, args.Line, args.Outgoing);
            Dispatch(new ScriptEvent(args.Outgoing ? ScriptEvents.RawOut : ScriptEvents.RawIn)
                .With("network", client.NetworkName)
                .With("line", args.Line));
        };

        client.UserJoined += (_, args) =>
        {
            if (Configuration.Logging.LogJoinsAndParts)
            {
                Logger.Log(client.NetworkName, args.Channel.Name, $"--> {args.User.Nick} ({args.User.Mask}) joined");
            }

            Dispatch(new ScriptEvent(ScriptEvents.Join)
                .With("network", client.NetworkName)
                .With("channel", args.Channel.Name)
                .With("nick", args.User.Nick)
                .With("mask", args.User.Mask)
                .With("self", args.IsSelf));
        };

        client.UserParted += (_, args) =>
        {
            if (Configuration.Logging.LogJoinsAndParts)
            {
                Logger.Log(client.NetworkName, args.Channel.Name, $"<-- {args.User.Nick} left ({args.Reason})");
            }

            Dispatch(new ScriptEvent(ScriptEvents.Part)
                .With("network", client.NetworkName)
                .With("channel", args.Channel.Name)
                .With("nick", args.User.Nick)
                .With("reason", args.Reason)
                .With("self", args.IsSelf));
        };

        client.UserQuit += (_, args) => Dispatch(new ScriptEvent(ScriptEvents.Quit)
            .With("network", client.NetworkName)
            .With("nick", args.User.Nick)
            .With("reason", args.Reason)
            .With("netsplit", args.IsNetSplit));

        client.UserKicked += (_, args) => Dispatch(new ScriptEvent(ScriptEvents.Kick)
            .With("network", client.NetworkName)
            .With("channel", args.Channel.Name)
            .With("nick", args.User.Nick)
            .With("actor", args.ActorNick)
            .With("reason", args.Reason)
            .With("self", args.IsSelf));

        client.NickChanged += (_, args) => Dispatch(new ScriptEvent(ScriptEvents.Nick)
            .With("network", client.NetworkName)
            .With("old", args.OldNick)
            .With("new", args.NewNick)
            .With("self", args.IsSelf));

        client.ModeChanged += (_, args) => Dispatch(new ScriptEvent(ScriptEvents.Mode)
            .With("network", client.NetworkName)
            .With("target", args.Target)
            .With("nick", args.ActorNick)
            .With("modes", args.RawModes));

        client.TopicChanged += (_, args) => Dispatch(new ScriptEvent(ScriptEvents.Topic)
            .With("network", client.NetworkName)
            .With("channel", args.Channel.Name)
            .With("topic", args.Topic)
            .With("nick", args.SetBy));

        client.InviteReceived += (_, args) => Dispatch(new ScriptEvent(ScriptEvents.Invite)
            .With("network", client.NetworkName)
            .With("channel", args.ChannelName)
            .With("nick", args.InviterNick)
            .With("target", args.TargetNick));

        client.TypingNotification += (_, args) => TypingNotification?.Invoke(this, args);


        client.Connected += (_, args) =>
        {
            Print(client, null, args.Message!);
            Dispatch(new ScriptEvent(ScriptEvents.Connect)
                .With("network", client.NetworkName)
                .With("message", args.Message));
        };

        client.Registered += (_, args) =>
        {
            network.AdvanceServer();
            Print(client, null, args.Message!);
            Dispatch(new ScriptEvent(ScriptEvents.Registered)
                .With("network", client.NetworkName)
                .With("nick", client.Nickname));
        };

        client.Disconnected += (_, args) =>
        {
            Print(client, null, args.Message!);
            Dispatch(new ScriptEvent(ScriptEvents.Disconnect)
                .With("network", client.NetworkName)
                .With("message", args.Message));
        };

        client.MotdCompleted += (_, motd) =>
        {
            foreach (var line in motd.Split(Environment.NewLine))
            {
                Print(client, null, line);
            }
        };

        client.NumericReceived += (_, args) =>
        {
            var msg = args.Message;
            switch (msg.Numeric)
            {
                case IrcNumerics.RPL_ISUPPORT:
                    var isupportTokens = new List<string>();
                    for (var i = 1; i < msg.Parameters.Count - 1; i++)
                    {
                        isupportTokens.Add(msg.Parameters[i]);
                    }
                    Print(client, null, string.Join(" ", isupportTokens));
                    break;

                case IrcNumerics.RPL_MOTDSTART:
                case IrcNumerics.RPL_MOTD:
                case IrcNumerics.RPL_ENDOFMOTD:
                case IrcNumerics.RPL_WHOREPLY:
                case IrcNumerics.RPL_WHOSPCRPL:
                case IrcNumerics.RPL_ENDOFWHO:
                case IrcNumerics.RPL_NAMREPLY:
                case IrcNumerics.RPL_ENDOFNAMES:
                case IrcNumerics.RPL_LIST:
                case IrcNumerics.RPL_CHANNELMODEIS:
                case IrcNumerics.RPL_CREATIONTIME:
                case IrcNumerics.RPL_TOPICWHOTIME:
                case IrcNumerics.RPL_WHOISUSER:
                case IrcNumerics.RPL_WHOISSERVER:
                case IrcNumerics.RPL_WHOISOPERATOR:
                case IrcNumerics.RPL_WHOISIDLE:
                case IrcNumerics.RPL_ENDOFWHOIS:
                case IrcNumerics.RPL_WHOISCHANNELS:
                case IrcNumerics.RPL_WHOISACCOUNT:
                case IrcNumerics.RPL_WHOISCERTFP:
                case IrcNumerics.RPL_WHOISREGNICK:
                case IrcNumerics.RPL_WHOISSPECIAL:
                case IrcNumerics.RPL_WHOISACTUALLY:
                case IrcNumerics.RPL_WHOISHOST:
                case IrcNumerics.RPL_WHOISMODES:
                case IrcNumerics.RPL_WHOISBOT:
                case IrcNumerics.RPL_WHOISSECURE:
                case IrcNumerics.RPL_WHOISSSL:
                case IrcNumerics.RPL_INVITING:
                case IrcNumerics.RPL_INVITELIST:
                case IrcNumerics.RPL_ENDOFINVITELIST:
                case IrcNumerics.RPL_EXCEPTLIST:
                case IrcNumerics.RPL_ENDOFEXCEPTLIST:
                case IrcNumerics.RPL_VERSION:
                case IrcNumerics.RPL_BANLIST:
                case IrcNumerics.RPL_ENDOFBANLIST:
                case IrcNumerics.RPL_LUSERCLIENT:
                case IrcNumerics.RPL_LUSEROP:
                case IrcNumerics.RPL_LUSERUNKNOWN:
                case IrcNumerics.RPL_LUSERCHANNELS:
                case IrcNumerics.RPL_LUSERME:
                case IrcNumerics.RPL_LOCALUSERS:
                case IrcNumerics.RPL_GLOBALUSERS:
                case IrcNumerics.RPL_STATSCONN:
                case IrcNumerics.RPL_NOTOPIC:
                case IrcNumerics.RPL_TOPIC:
                case >= IrcNumerics.RPL_LOGGEDIN and <= IrcNumerics.RPL_SASLMECHS:
                    break;

                case IrcNumerics.RPL_LISTSTART:
                    ChannelListStarted?.Invoke(this, (client.NetworkName, null));
                    break;

                case IrcNumerics.RPL_LISTEND:
                    ChannelListEnded?.Invoke(this, client.NetworkName);
                    break;

                // RPL_WELCOME is already surfaced through the Registered event, and
                // RPL_MYINFO is captured in the connection state. Printing their raw
                // trailing here would duplicate the welcome line and dump a bare
                // mode-token string (e.g. "BKLOV"), so skip both.
                case IrcNumerics.RPL_WELCOME:
                case IrcNumerics.RPL_MYINFO:
                    break;

                default:
                    var text = msg.Trailing;
                    if (!string.IsNullOrEmpty(text))
                    {
                        Print(client, null, text);
                    }
                    break;
            }
        };

        client.CapabilitiesChanged += (_, args) =>
        {
            var caps = string.Join(' ', args.Affected);
            var text = args.Action switch
            {
                "LS" or "LIST" or "NEW" => Localizer.Format("connection.capabilitiesAvailable",
                    string.Join(' ', args.Capabilities.Available.Keys.OrderBy(static k => k, StringComparer.OrdinalIgnoreCase))),
                "ACK" => Localizer.Format("connection.capabilitiesEnabled",
                    string.Join(' ', args.Capabilities.Enabled.OrderBy(static k => k, StringComparer.OrdinalIgnoreCase))),
                "NAK" => Localizer.Format("connection.capabilitiesRefused", caps),
                _ => $"CAP {args.Action}: {caps}",
            };

            Print(client, null, text);
            Dispatch(new ScriptEvent(ScriptEvents.CapabilityChange)
                .With("network", client.NetworkName)
                .With("action", args.Action)
                .With("capabilities", caps));
        };

        client.SaslProgress += (_, args) =>
        {
            var status = args.Success ? "success" : "in progress";
            Print(client, null, $"SASL {args.Mechanism} {status}: {args.Message}");
            Dispatch(new ScriptEvent(ScriptEvents.Sasl)
                .With("network", client.NetworkName)
                .With("mechanism", args.Mechanism)
                .With("success", args.Success)
                .With("message", args.Message));
        };

        client.MonitorChanged += (_, args) =>
        {
            var nicks = string.Join(',', args.Nicks);
            var status = args.Online ? "online" : "offline";
            Print(client, null, $"MONITOR {status}: {nicks}");
            Dispatch(new ScriptEvent(ScriptEvents.Monitor)
                .With("network", client.NetworkName)
                .With("nicks", nicks)
                .With("online", args.Online));
        };

        client.Diagnostic += (_, args) =>
        {
            if (args.Message is not null)
            {
                Print(client, null, args.Message);
            }
        };
    }

    private void ProcessChatMessage(IrcClient client, IrcNoticeOrMessageEventArgs args)
    {
        var hostmask = args.Sender?.Mask ?? $"{args.SenderNick}!*@*";
        var flags = args.IsNotice ? IgnoreFlags.Notices : args.Ctcp is not null && !args.IsAction ? IgnoreFlags.Ctcp : IgnoreFlags.Messages;

        if (!args.IsSelfMessage && Ignores.IsIgnored(hostmask, flags, client.NetworkName))
        {
            return;
        }

        var scriptEvent = new ScriptEvent(args.IsNotice ? ScriptEvents.Notice : args.IsAction ? ScriptEvents.Action : ScriptEvents.Message)
            .With("network", client.NetworkName)
            .With("target", args.Target)
            .With("nick", args.SenderNick)
            .With("mask", hostmask)
            .With("text", args.Text)
            .With("self", args.IsSelfMessage)
            .With("private", args.IsPrivate)
            .With("account", args.Account)
            .With("msgid", args.MessageId);

        if (Dispatch(scriptEvent))
        {
            return;
        }

        var text = scriptEvent.ReplacementText ?? args.Text;
        var isHighlight = !args.IsSelfMessage && DetectHighlight(client, args, text);

        if (Configuration.Logging.Enabled)
        {
            var logTarget = args.IsPrivate ? args.SenderNick : args.Target;
            var prefix = args.IsAction ? $"* {args.SenderNick}" : $"<{args.SenderNick}>";
            Logger.Log(client.NetworkName, logTarget, $"{prefix} {text}");
        }

        ChatMessageProcessed?.Invoke(this, new ProcessedMessageEventArgs
        {
            Client = client,
            Message = args,
            Text = text,
            IsHighlight = isHighlight,
        });
    }

    private void OnCtcpReceived(IrcClient client, CtcpEventArgs args)
    {
        Dispatch(new ScriptEvent(ScriptEvents.Ctcp)
            .With("network", client.NetworkName)
            .With("sender", args.SenderNick)
            .With("target", args.Target)
            .With("channel", args.Channel?.Name)
            .With("command", args.Command)
            .With("arguments", args.Arguments)
            .With("reply", args.IsReply));

        // Replies are shown in the window the exchange happened in; requests in the sender's window.
        var windowTarget = args.Channel is not null ? args.Target : args.SenderNick;
        var text = args.IsReply
            ? $"{args.SenderNick} CTCP {args.Command}: {args.Arguments}"
            : $"{args.SenderNick} requested CTCP {args.Command}";
        Print(client, windowTarget, text);
    }

    private bool DetectHighlight(IrcClient client, IrcNoticeOrMessageEventArgs args, string text)
    {
        var notifications = Configuration.Notifications;

        if (notifications.HighlightIgnoreNicks.Contains(args.SenderNick, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        if (args.IsPrivate && notifications.NotifyOnPrivateMessage)
        {
            return true;
        }

        var stripped = Formatting.IrcFormatting.Strip(text);

        if (notifications.HighlightOnNickname && !string.IsNullOrEmpty(client.Nickname) &&
            ContainsWord(stripped, client.Nickname))
        {
            return true;
        }

        foreach (var word in notifications.HighlightWords)
        {
            if (!string.IsNullOrWhiteSpace(word) && ContainsWord(stripped, word))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsWord(string text, string word)
    {
        var index = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        while (index >= 0)
        {
            var beforeOk = index == 0 || !char.IsLetterOrDigit(text[index - 1]);
            var endIndex = index + word.Length;
            var afterOk = endIndex >= text.Length || !char.IsLetterOrDigit(text[endIndex]);
            if (beforeOk && afterOk)
            {
                return true;
            }

            index = text.IndexOf(word, index + 1, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    // -----------------------------------------------------------------------------------
    // Scripting
    // -----------------------------------------------------------------------------------

    public void RegisterScriptEngine(IScriptEngine engine)
    {
        engine.Initialise(this);
        _engines.Add(engine);
        Log($"Script engine registered: {engine.Name}");
    }

    public IReadOnlyList<LoadedScript> LoadedScripts => [.. _engines.SelectMany(static e => e.Scripts)];

    public IScriptEngine? FindEngineForFile(string path)
    {
        var extension = Path.GetExtension(path);
        return _engines.FirstOrDefault(e =>
            e.FileExtensions.Any(ext => ext.Equals(extension, StringComparison.OrdinalIgnoreCase)));
    }

    public LoadedScript? LoadScript(string path)
    {
        if (!Configuration.Scripting.Enabled)
        {
            Log("Scripting is disabled in the configuration.");
            return null;
        }

        if (!Path.IsPathRooted(path))
        {
            path = Path.Combine(ScriptDirectory, path);
        }

        var engine = FindEngineForFile(path);
        if (engine is null)
        {
            Log($"No script engine can handle {Path.GetFileName(path)}.");
            return null;
        }

        try
        {
            var script = engine.Load(path);
            Log(Localizer.Format("scripts.loadedMessage", script.Name));
            return script;
        }
        catch (Exception ex)
        {
            Log(Localizer.Format("scripts.errorMessage", Path.GetFileName(path), ex.Message));
            return null;
        }
    }

    public bool UnloadScript(string idOrName)
    {
        foreach (var engine in _engines)
        {
            if (engine.Unload(idOrName))
            {
                Log(Localizer.Format("scripts.unloadedMessage", idOrName));
                return true;
            }
        }

        return false;
    }

    public LoadedScript? ReloadScript(string idOrName)
    {
        foreach (var engine in _engines)
        {
            var script = engine.Reload(idOrName);
            if (script is not null)
            {
                Log(Localizer.Format("scripts.reloadedMessage", script.Name));
                return script;
            }
        }

        return null;
    }

    /// <summary>Loads all scripts configured for automatic start up.</summary>
    public void LoadAutoScripts()
    {
        if (!Configuration.Scripting.Enabled)
        {
            return;
        }

        Directory.CreateDirectory(ScriptDirectory);

        var names = Configuration.Scripting.AutoLoad;
        if (names.Count == 0)
        {
            return;
        }

        foreach (var name in names)
        {
            LoadScript(name);
        }
    }

    /// <summary>Dispatches an event to all script engines; returns true when it was cancelled.</summary>
    public bool Dispatch(ScriptEvent scriptEvent)
    {
        var cancelled = false;
        foreach (var engine in _engines)
        {
            try
            {
                cancelled |= engine.Dispatch(scriptEvent);
            }
            catch (Exception ex)
            {
                Log($"Script engine {engine.Name} failed while handling {scriptEvent.Name}: {ex.Message}");
            }
        }

        return cancelled || scriptEvent.Cancelled;
    }

    private void TickEngines()
    {
        Dispatch(new ScriptEvent(ScriptEvents.Tick));

        foreach (var engine in _engines)
        {
            try
            {
                engine.Tick();
            }
            catch (Exception ex)
            {
                Log($"Script engine {engine.Name} failed in Tick: {ex.Message}");
            }
        }
    }

    // -----------------------------------------------------------------------------------
    // IScriptHost / IModuleContext
    // -----------------------------------------------------------------------------------

    public void Print(string? networkName, string? target, string text) =>
        PrintRequested?.Invoke(this, (networkName, target, text));

    private void Print(IrcClient client, string? target, string text) =>
        ClientPrintRequested?.Invoke(this, (client, target, text));

    private void PrintWhois(IrcClient client, IrcWhoisEventArgs whois)
    {
        var user = whois.User;
        var lines = new List<string>
        {
            $"{user.Nick} ({user.UserName}@{user.Host}) * {user.RealName}",
        };

        if (user.IdleTime is { } idle)
        {
            var signon = user.SignOnTime is { } s
                ? $" (signon: {s.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC)"
                : string.Empty;
            lines.Add($"idle {idle:g}{signon}");
        }

        if (!string.IsNullOrEmpty(user.Account) && user.Account != "0" && user.Account != "*")
        {
            lines.Add($"account: {user.Account}");
        }

        if (whois.Channels.Count > 0)
        {
            lines.Add($"channels: {string.Join(' ', whois.Channels)}");
        }

        lines.AddRange(whois.ExtraLines);

        foreach (var line in lines)
        {
            Print(client, whois.Target, line);
        }
    }

    public Task SendRawAsync(string? networkName, string line)
    {
        if (!Configuration.Scripting.AllowRawSend)
        {
            Log("Scripts are not allowed to send raw lines.");
            return Task.CompletedTask;
        }

        return FindClient(networkName)?.SendRawAsync(line) ?? Task.CompletedTask;
    }

    public Task SendMessageAsync(string? networkName, string target, string text) =>
        FindClient(networkName)?.SendMessageAsync(target, text) ?? Task.CompletedTask;

    public Task SendActionAsync(string? networkName, string target, string text) =>
        FindClient(networkName)?.SendActionAsync(target, text) ?? Task.CompletedTask;

    public Task JoinAsync(string? networkName, string channel, string? key = null) =>
        FindClient(networkName)?.JoinAsync(channel, key) ?? Task.CompletedTask;

    public Task PartAsync(string? networkName, string channel, string? reason = null) =>
        FindClient(networkName)?.PartAsync(channel, reason) ?? Task.CompletedTask;

    public void RegisterCommand(string scriptId, string name, string? description, ScriptCommandHandler handler) =>
        _scriptCommands[name.TrimStart('/')] = new ScriptCommandRegistration
        {
            Name = name.TrimStart('/'),
            Description = description,
            OwnerId = scriptId,
            Handler = context =>
            {
                handler(context);
                return true;
            },
        };

    public void RegisterCommand(string name, string? description, Func<ScriptCommandContext, bool> handler) =>
        _scriptCommands[name.TrimStart('/')] = new ScriptCommandRegistration
        {
            Name = name.TrimStart('/'),
            Description = description,
            OwnerId = "module",
            Handler = handler,
        };

    public void UnregisterCommands(string scriptId)
    {
        foreach (var key in _scriptCommands.Where(kv => kv.Value.OwnerId == scriptId).Select(static kv => kv.Key).ToList())
        {
            _scriptCommands.Remove(key);
        }
    }

    /// <summary>Executes a command registered by a script or module.</summary>
    public bool TryExecuteRegisteredCommand(ScriptCommandContext context)
    {
        if (_scriptCommands.TryGetValue(context.Command, out var registration))
        {
            return registration.Handler(context);
        }

        foreach (var engine in _engines)
        {
            if (engine.TryExecuteCommand(context))
            {
                return true;
            }
        }

        return false;
    }

    public void SubscribeToClients(Action<IrcClient> subscriber)
    {
        _clientSubscribers.Add(subscriber);
        foreach (var client in _clients)
        {
            subscriber(client);
        }
    }

    public void Log(string message) => Diagnostic?.Invoke(this, message);

    public string? GetSetting(string key) => Configuration.Extensions.GetValueOrDefault(key);

    public void SetSetting(string key, string? value)
    {
        if (value is null)
        {
            Configuration.Extensions.Remove(key);
        }
        else
        {
            Configuration.Extensions[key] = value;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _tickTimer.DisposeAsync().ConfigureAwait(false);

        foreach (var engine in _engines)
        {
            try
            {
                engine.Dispose();
            }
            catch (Exception)
            {
                // Ignored.
            }
        }

        Modules.ShutdownAll();

        foreach (var client in _clients.ToList())
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }

        _identServer?.Stop();
        _identServer = null;
        _clients.Clear();
        Logger.Dispose();
    }
}
