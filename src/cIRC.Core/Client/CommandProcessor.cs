using System.Text;
using CIrc.Core.Capabilities;
using CIrc.Core.Configuration;
using CIrc.Core.Formatting;
using CIrc.Core.Scripting;
using CIrc.Core.Text;

namespace CIrc.Core.Client;

public sealed class CommandContext
{
    public IrcClient? Client { get; init; }

    /// <summary>Channel or nickname of the active window, null for a server window.</summary>
    public string? Target { get; init; }

    public bool IsChannel => Client is not null && Target is not null && Client.State.Isupport.IsChannel(Target);
}

public sealed class CommandFeedbackEventArgs(IrcClient? client, string? target, string text, bool isError) : EventArgs
{
    public IrcClient? Client { get; } = client;

    public string? Target { get; } = target;

    public string Text { get; } = text;

    public bool IsError { get; } = isError;
}

public sealed class CommandInvocation
{
    public required IrcHub Hub { get; init; }

    public required CommandContext Context { get; init; }

    public required string Command { get; init; }

    public required string Arguments { get; init; }

    public IrcClient? Client => Context.Client;

    public string? Target => Context.Target;

    public string[] Words => string.IsNullOrWhiteSpace(Arguments)
        ? []
        : Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    public string Word(int index)
    {
        var words = Words;
        return index < words.Length ? words[index] : string.Empty;
    }

    /// <summary>Everything from the given word index onwards.</summary>
    public string Rest(int index)
    {
        var remaining = Arguments.TrimStart();
        for (var i = 0; i < index; i++)
        {
            var space = remaining.IndexOf(' ');
            if (space < 0)
            {
                return string.Empty;
            }

            remaining = remaining[(space + 1)..].TrimStart();
        }

        return remaining;
    }
}

public sealed class CommandDefinition
{
    public required string Name { get; init; }

    public string[] Aliases { get; init; } = [];

    public string? HelpKey { get; init; }

    public bool RequiresClient { get; init; } = true;

    public bool RequiresTarget { get; init; }

    public required Func<CommandInvocation, Task> Handler { get; init; }
}

/// <summary>
/// Parses user input, expands aliases and executes built-in, script and module commands.
/// </summary>
public sealed class CommandProcessor
{
    private readonly IrcHub _hub;
    private readonly Dictionary<string, CommandDefinition> _commands = new(StringComparer.OrdinalIgnoreCase);

    public CommandProcessor(IrcHub hub)
    {
        _hub = hub;
        RegisterBuiltInCommands();
    }

    public IReadOnlyCollection<CommandDefinition> Commands => [.. _commands.Values.DistinctBy(static c => c.Name)];

    public event EventHandler<CommandFeedbackEventArgs>? Feedback;

    public event EventHandler<(IrcClient Client, string Nick)>? OpenQueryRequested;

    public event EventHandler<CommandContext>? CloseWindowRequested;

    public event EventHandler<CommandContext>? ClearWindowRequested;

    public event EventHandler<string?>? QuitRequested;

    public event EventHandler<string>? LanguageChangeRequested;

    private void Reply(CommandInvocation invocation, string text, bool isError = false) =>
        Feedback?.Invoke(this, new CommandFeedbackEventArgs(invocation.Client, invocation.Target, text, isError));

    private void Register(CommandDefinition definition)
    {
        _commands[definition.Name] = definition;
        foreach (var alias in definition.Aliases)
        {
            _commands[alias] = definition;
        }
    }

    /// <summary>
    /// Executes a line of user input. Text without a leading command character is sent as a
    /// message to the current target.
    /// </summary>
    public async Task<bool> ExecuteAsync(string input, CommandContext context)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var commandCharacter = _hub.Configuration.Behaviour.CommandCharacter;
        var prefix = string.IsNullOrEmpty(commandCharacter) ? "/" : commandCharacter;

        if (!input.StartsWith(prefix, StringComparison.Ordinal))
        {
            return await SendPlainTextAsync(input, context).ConfigureAwait(false);
        }

        // A doubled command character escapes it: "//text" sends "/text".
        if (input.StartsWith(prefix + prefix, StringComparison.Ordinal))
        {
            return await SendPlainTextAsync(input[prefix.Length..], context).ConfigureAwait(false);
        }

        var body = input[prefix.Length..];
        var space = body.IndexOf(' ');
        var command = (space < 0 ? body : body[..space]).Trim();
        var arguments = space < 0 ? string.Empty : body[(space + 1)..];

        if (command.Length == 0)
        {
            return false;
        }

        // Aliases from the configuration.
        if (_hub.Configuration.Aliases.FirstOrDefault(a =>
                a.Name.Equals(command, StringComparison.OrdinalIgnoreCase)) is { } alias)
        {
            var expanded = ExpandAlias(alias, arguments, context);
            if (!string.IsNullOrWhiteSpace(expanded) &&
                !expanded.Equals(input, StringComparison.OrdinalIgnoreCase))
            {
                var handledAlias = false;
                foreach (var line in expanded.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    handledAlias |= await ExecuteAsync(line.Trim(), context).ConfigureAwait(false);
                }

                return handledAlias;
            }
        }

        var invocation = new CommandInvocation
        {
            Hub = _hub,
            Context = context,
            Command = command,
            Arguments = arguments,
        };

        if (_commands.TryGetValue(command, out var definition))
        {
            if (definition.RequiresClient && context.Client is null)
            {
                Reply(invocation, _hub.Localizer.Get("error.notConnected"), isError: true);
                return true;
            }

            if (definition.RequiresTarget && string.IsNullOrEmpty(context.Target))
            {
                Reply(invocation, _hub.Localizer.Get("command.notInChannel"), isError: true);
                return true;
            }

            try
            {
                await definition.Handler(invocation).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Reply(invocation, _hub.Localizer.Format("error.generic", ex.Message), isError: true);
            }

            return true;
        }

        // Script and module provided commands.
        var scriptContext = new ScriptCommandContext
        {
            Command = command,
            Arguments = arguments,
            NetworkName = context.Client?.NetworkName,
            Target = context.Target,
            Client = context.Client,
        };

        if (_hub.TryExecuteRegisteredCommand(scriptContext))
        {
            return true;
        }

        // Unknown commands are forwarded to the server, which matches classic client behaviour.
        if (context.Client is not null)
        {
            await context.Client.SendRawAsync($"{command.ToUpperInvariant()} {arguments}".TrimEnd()).ConfigureAwait(false);
            return true;
        }

        Reply(invocation, _hub.Localizer.Format("error.unknownCommand", command), isError: true);
        return true;
    }

    private async Task<bool> SendPlainTextAsync(string text, CommandContext context)
    {
        if (context.Client is null || string.IsNullOrEmpty(context.Target))
        {
            Feedback?.Invoke(this, new CommandFeedbackEventArgs(context.Client, context.Target,
                _hub.Localizer.Get("error.notConnected"), true));
            return false;
        }

        var scriptEvent = new ScriptEvent(ScriptEvents.Input)
            .With("network", context.Client.NetworkName)
            .With("target", context.Target)
            .With("text", text);

        if (_hub.Dispatch(scriptEvent))
        {
            return true;
        }

        await context.Client.SendMessageAsync(context.Target, scriptEvent.ReplacementText ?? text).ConfigureAwait(false);
        return true;
    }

    private string ExpandAlias(AliasDefinition alias, string arguments, CommandContext context)
    {
        var words = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new StringBuilder(alias.Command);

        result.Replace("$*", arguments);
        result.Replace("$channel", context.Target ?? string.Empty);
        result.Replace("$target", context.Target ?? string.Empty);
        result.Replace("$nick", context.Client?.Nickname ?? string.Empty);
        result.Replace("$network", context.Client?.NetworkName ?? string.Empty);

        for (var i = 9; i >= 1; i--)
        {
            result.Replace($"${i}", i <= words.Length ? words[i - 1] : string.Empty);
        }

        return result.ToString().Trim();
    }

    private void RegisterBuiltInCommands()
    {
        Register(new CommandDefinition
        {
            Name = "join",
            Aliases = ["j"],
            HelpKey = "command.helpJoin",
            Handler = async invocation =>
            {
                var channel = invocation.Word(0);
                if (string.IsNullOrEmpty(channel))
                {
                    Reply(invocation, _hub.Localizer.Format("command.needsArgument", "/join"), true);
                    return;
                }

                if (!invocation.Client!.State.Isupport.IsChannel(channel))
                {
                    channel = "#" + channel;
                }

                await invocation.Client!.JoinAsync(channel, invocation.Word(1) is { Length: > 0 } key ? key : null)
                    .ConfigureAwait(false);
            },
        });

        Register(new CommandDefinition
        {
            Name = "part",
            Aliases = ["leave"],
            HelpKey = "command.helpPart",
            Handler = async invocation =>
            {
                var first = invocation.Word(0);
                var isChannel = first.Length > 0 && invocation.Client!.State.Isupport.IsChannel(first);
                var channel = isChannel ? first : invocation.Target;
                var reason = isChannel ? invocation.Rest(1) : invocation.Arguments;

                if (string.IsNullOrEmpty(channel))
                {
                    Reply(invocation, _hub.Localizer.Get("command.notInChannel"), true);
                    return;
                }

                await invocation.Client!.PartAsync(channel,
                    string.IsNullOrWhiteSpace(reason) ? _hub.Configuration.Identity.PartMessage : reason)
                    .ConfigureAwait(false);
            },
        });

        Register(new CommandDefinition
        {
            Name = "cycle",
            Aliases = ["hop"],
            RequiresTarget = true,
            Handler = async invocation =>
            {
                var channel = invocation.Target!;
                var key = invocation.Client!.State.FindChannel(channel)?.Key;
                await invocation.Client.PartAsync(channel, _hub.Localizer.Get("command.cycling")).ConfigureAwait(false);
                await invocation.Client.JoinAsync(channel, key).ConfigureAwait(false);
            },
        });

        Register(new CommandDefinition
        {
            Name = "query",
            Aliases = ["q"],
            HelpKey = "command.helpQuery",
            Handler = async invocation =>
            {
                var nick = invocation.Word(0);
                if (string.IsNullOrEmpty(nick))
                {
                    Reply(invocation, _hub.Localizer.Format("command.needsArgument", "/query"), true);
                    return;
                }

                OpenQueryRequested?.Invoke(this, (invocation.Client!, nick));
                var message = invocation.Rest(1);
                if (!string.IsNullOrWhiteSpace(message))
                {
                    await invocation.Client!.SendMessageAsync(nick, message).ConfigureAwait(false);
                }
            },
        });

        Register(new CommandDefinition
        {
            Name = "msg",
            Aliases = ["m", "privmsg"],
            HelpKey = "command.helpMsg",
            Handler = async invocation =>
            {
                var target = invocation.Word(0);
                var message = invocation.Rest(1);
                if (string.IsNullOrEmpty(target) || string.IsNullOrWhiteSpace(message))
                {
                    Reply(invocation, _hub.Localizer.Format("error.usage", "/msg <target> <message>"), true);
                    return;
                }

                await invocation.Client!.SendMessageAsync(target, message).ConfigureAwait(false);
            },
        });

        Register(new CommandDefinition
        {
            Name = "notice",
            HelpKey = "command.helpNotice",
            Handler = async invocation =>
            {
                var target = invocation.Word(0);
                var message = invocation.Rest(1);
                if (string.IsNullOrEmpty(target) || string.IsNullOrWhiteSpace(message))
                {
                    Reply(invocation, _hub.Localizer.Format("error.usage", "/notice <target> <message>"), true);
                    return;
                }

                await invocation.Client!.SendNoticeAsync(target, message).ConfigureAwait(false);
            },
        });

        Register(new CommandDefinition
        {
            Name = "me",
            Aliases = ["action"],
            HelpKey = "command.helpMe",
            RequiresTarget = true,
            Handler = invocation => invocation.Client!.SendActionAsync(invocation.Target!, invocation.Arguments),
        });

        Register(new CommandDefinition
        {
            Name = "amsg",
            Handler = async invocation =>
            {
                foreach (var channel in invocation.Client!.State.JoinedChannels.ToList())
                {
                    await invocation.Client.SendMessageAsync(channel.Name, invocation.Arguments).ConfigureAwait(false);
                }
            },
        });

        Register(new CommandDefinition
        {
            Name = "nick",
            HelpKey = "command.helpNick",
            Handler = invocation => invocation.Client!.SetNickAsync(invocation.Word(0)),
        });

        Register(new CommandDefinition
        {
            Name = "topic",
            HelpKey = "command.helpTopic",
            RequiresTarget = true,
            Handler = invocation => string.IsNullOrWhiteSpace(invocation.Arguments)
                ? invocation.Client!.RequestTopicAsync(invocation.Target!)
                : invocation.Client!.SetTopicAsync(invocation.Target!, invocation.Arguments),
        });

        Register(new CommandDefinition
        {
            Name = "mode",
            HelpKey = "command.helpMode",
            Handler = invocation =>
            {
                var words = invocation.Words;
                if (words.Length == 0)
                {
                    return invocation.Client!.SetModeAsync(invocation.Target ?? invocation.Client.Nickname, string.Empty);
                }

                var target = invocation.Client!.State.Isupport.IsChannel(words[0]) || !words[0].StartsWith('+') && !words[0].StartsWith('-')
                    ? words[0]
                    : invocation.Target ?? invocation.Client.Nickname;

                var offset = target == words[0] ? 1 : 0;
                var modes = offset < words.Length ? words[offset] : string.Empty;
                var extra = words.Skip(offset + 1).ToArray();
                return invocation.Client.SetModeAsync(target, modes, extra);
            },
        });

        Register(new CommandDefinition
        {
            Name = "umode",
            Handler = invocation => invocation.Client!.SetModeAsync(invocation.Client.Nickname, invocation.Arguments),
        });

        foreach (var (name, mode, add) in new[]
                 {
                     ("op", 'o', true), ("deop", 'o', false),
                     ("voice", 'v', true), ("devoice", 'v', false),
                     ("halfop", 'h', true), ("dehalfop", 'h', false),
                     ("admin", 'a', true), ("deadmin", 'a', false),
                     ("owner", 'q', true), ("deowner", 'q', false),
                 })
        {
            var modeChar = mode;
            var adding = add;
            Register(new CommandDefinition
            {
                Name = name,
                RequiresTarget = true,
                Handler = invocation =>
                {
                    var nicks = invocation.Words.Length > 0 ? invocation.Words : [invocation.Client!.Nickname];
                    return invocation.Client!.SetMemberModesAsync(invocation.Target!, adding, modeChar, nicks);
                },
            });
        }

        Register(new CommandDefinition
        {
            Name = "kick",
            Aliases = ["k"],
            HelpKey = "command.helpKick",
            RequiresTarget = true,
            Handler = invocation => invocation.Client!.KickAsync(invocation.Target!, invocation.Word(0), invocation.Rest(1)),
        });

        Register(new CommandDefinition
        {
            Name = "ban",
            HelpKey = "command.helpBan",
            RequiresTarget = true,
            Handler = invocation =>
            {
                var mask = BuildBanMask(invocation);
                return string.IsNullOrEmpty(mask)
                    ? Task.CompletedTask
                    : invocation.Client!.SetModeAsync(invocation.Target!, "+b", mask);
            },
        });

        Register(new CommandDefinition
        {
            Name = "unban",
            RequiresTarget = true,
            Handler = invocation => invocation.Client!.SetModeAsync(invocation.Target!, "-b", invocation.Word(0)),
        });

        Register(new CommandDefinition
        {
            Name = "kickban",
            Aliases = ["kb"],
            RequiresTarget = true,
            Handler = async invocation =>
            {
                var mask = BuildBanMask(invocation);
                if (!string.IsNullOrEmpty(mask))
                {
                    await invocation.Client!.SetModeAsync(invocation.Target!, "+b", mask).ConfigureAwait(false);
                }

                await invocation.Client!.KickAsync(invocation.Target!, invocation.Word(0), invocation.Rest(1)).ConfigureAwait(false);
            },
        });

        Register(new CommandDefinition
        {
            Name = "invite",
            HelpKey = "command.helpInvite",
            Handler = invocation =>
            {
                var nick = invocation.Word(0);
                var channel = invocation.Word(1) is { Length: > 0 } explicitChannel ? explicitChannel : invocation.Target;
                return string.IsNullOrEmpty(nick) || string.IsNullOrEmpty(channel)
                    ? Task.CompletedTask
                    : invocation.Client!.InviteAsync(nick, channel);
            },
        });

        Register(new CommandDefinition
        {
            Name = "whois",
            Aliases = ["wi"],
            HelpKey = "command.helpWhois",
            Handler = invocation => invocation.Client!.WhoisAsync(
                invocation.Word(0) is { Length: > 0 } nick ? nick : invocation.Client.Nickname,
                target: invocation.Target),
        });

        Register(new CommandDefinition
        {
            Name = "whowas",
            Handler = invocation => invocation.Client!.WhowasAsync(invocation.Word(0)),
        });

        Register(new CommandDefinition
        {
            Name = "who",
            Handler = invocation => invocation.Client!.SendWhoAsync(
                invocation.Word(0) is { Length: > 0 } target ? target : invocation.Target ?? "*"),
        });

        Register(new CommandDefinition
        {
            Name = "away",
            HelpKey = "command.helpAway",
            Handler = invocation => invocation.Client!.SetAwayAsync(
                string.IsNullOrWhiteSpace(invocation.Arguments) ? null : invocation.Arguments),
        });

        Register(new CommandDefinition
        {
            Name = "back",
            Handler = invocation => invocation.Client!.SetAwayAsync(null),
        });

        Register(new CommandDefinition
        {
            Name = "list",
            HelpKey = "command.helpList",
            Handler = invocation => invocation.Client!.ListChannelsAsync(
                string.IsNullOrWhiteSpace(invocation.Arguments) ? null : invocation.Arguments),
        });

        Register(new CommandDefinition
        {
            Name = "names",
            HelpKey = "command.helpNames",
            Handler = invocation => invocation.Client!.RequestNamesAsync(
                invocation.Word(0) is { Length: > 0 } channel ? channel : invocation.Target ?? string.Empty),
        });

        Register(new CommandDefinition
        {
            Name = "motd",
            Handler = invocation => invocation.Client!.RequestMotdAsync(),
        });

        Register(new CommandDefinition
        {
            Name = "oper",
            Handler = invocation => invocation.Client!.OperAsync(invocation.Word(0), invocation.Word(1)),
        });

        Register(new CommandDefinition
        {
            Name = "knock",
            Handler = invocation => invocation.Client!.KnockAsync(invocation.Word(0), invocation.Rest(1)),
        });

        Register(new CommandDefinition
        {
            Name = "setname",
            Handler = invocation => invocation.Client!.SetRealNameAsync(invocation.Arguments),
        });

        Register(new CommandDefinition
        {
            Name = "ctcp",
            Handler = invocation => invocation.Client!.SendCtcpAsync(
                invocation.Word(0),
                invocation.Word(1).ToUpperInvariant() is { Length: > 0 } command ? command : Ctcp.Version,
                invocation.Rest(2)),
        });

        // Convenience commands that send a CTCP request to a nick (or the current window target).
        foreach (var (name, command) in new[]
                 {
                     ("version", Ctcp.Version), ("time", Ctcp.Time), ("finger", Ctcp.Finger),
                     ("userinfo", Ctcp.UserInfo), ("source", Ctcp.Source), ("clientinfo", Ctcp.ClientInfo),
                 })
        {
            var ctcpCommand = command;
            Register(new CommandDefinition
            {
                Name = name,
                Handler = invocation => SendCtcpTargeted(invocation, ctcpCommand),
            });
        }

        Register(new CommandDefinition
        {
            Name = "ping",
            Handler = invocation => string.IsNullOrEmpty(invocation.Word(0))
                ? invocation.Client!.PingAsync()
                : invocation.Client!.SendCtcpAsync(invocation.Word(0), Ctcp.Ping,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString()),
        });

        Register(new CommandDefinition
        {
            Name = "raw",
            Aliases = ["quote"],
            HelpKey = "command.helpRaw",
            Handler = invocation => invocation.Client!.SendRawAsync(invocation.Arguments),
        });

        Register(new CommandDefinition
        {
            Name = "connect",
            Aliases = ["server"],
            HelpKey = "command.helpConnect",
            RequiresClient = false,
            Handler = async invocation =>
            {
                var name = invocation.Word(0);
                if (string.IsNullOrEmpty(name))
                {
                    if (invocation.Client is not null)
                    {
                        await invocation.Client.ConnectAsync().ConfigureAwait(false);
                    }

                    return;
                }

                var client = _hub.FindClient(name);
                if (client is null)
                {
                    var network = _hub.Configuration.FindNetwork(name);
                    if (network is null)
                    {
                        // Treat the argument as host[:port].
                        var parts = name.Split(':');
                        var port = parts.Length > 1 && int.TryParse(parts[1].TrimStart('+'), out var parsed) ? parsed : 6697;
                        network = new NetworkConfiguration
                        {
                            Name = parts[0],
                            Servers = [new ServerConfiguration { Host = parts[0], Port = port, UseTls = port != 6667 }],
                        };
                        _hub.Configuration.Networks.Add(network);
                    }

                    client = _hub.AddNetwork(network);
                }

                await client.ConnectAsync().ConfigureAwait(false);
            },
        });

        Register(new CommandDefinition
        {
            Name = "disconnect",
            HelpKey = "command.helpDisconnect",
            Handler = invocation => invocation.Client!.DisconnectAsync(
                string.IsNullOrWhiteSpace(invocation.Arguments) ? null : invocation.Arguments),
        });

        Register(new CommandDefinition
        {
            Name = "reconnect",
            Handler = invocation => invocation.Client!.ReconnectAsync(
                string.IsNullOrWhiteSpace(invocation.Arguments) ? null : invocation.Arguments),
        });

        Register(new CommandDefinition
        {
            Name = "quit",
            Aliases = ["exit"],
            HelpKey = "command.helpQuit",
            RequiresClient = false,
            Handler = invocation =>
            {
                QuitRequested?.Invoke(this, string.IsNullOrWhiteSpace(invocation.Arguments) ? null : invocation.Arguments);
                return Task.CompletedTask;
            },
        });

        Register(new CommandDefinition
        {
            Name = "close",
            RequiresClient = false,
            Handler = invocation =>
            {
                CloseWindowRequested?.Invoke(this, invocation.Context);
                return Task.CompletedTask;
            },
        });

        Register(new CommandDefinition
        {
            Name = "clear",
            RequiresClient = false,
            Handler = invocation =>
            {
                ClearWindowRequested?.Invoke(this, invocation.Context);
                return Task.CompletedTask;
            },
        });

        Register(new CommandDefinition
        {
            Name = "cap",
            HelpKey = "command.helpCap",
            Handler = invocation =>
            {
                var capabilities = invocation.Client!.State.Capabilities;
                Reply(invocation, _hub.Localizer.Format("connection.capabilitiesEnabled",
                    string.Join(", ", capabilities.Enabled.OrderBy(static c => c, StringComparer.Ordinal))));
                Reply(invocation, _hub.Localizer.Format("connection.capabilitiesAvailable",
                    string.Join(", ", capabilities.Available.Select(static kv =>
                        kv.Value is null ? kv.Key : $"{kv.Key}={kv.Value}").OrderBy(static c => c, StringComparer.Ordinal))));

                var mechanisms = capabilities.GetSaslMechanisms();
                if (mechanisms.Count > 0)
                {
                    Reply(invocation, _hub.Localizer.Format("connection.saslMechanisms", string.Join(", ", mechanisms)));
                }

                return Task.CompletedTask;
            },
        });

        Register(new CommandDefinition
        {
            Name = "monitor",
            HelpKey = "command.helpMonitor",
            Handler = invocation =>
            {
                var action = invocation.Word(0).ToLowerInvariant();
                var nicks = invocation.Words.Skip(1).ToList();

                return action switch
                {
                    "+" or "add" => invocation.Client!.MonitorAddAsync(nicks),
                    "-" or "del" or "remove" => invocation.Client!.MonitorRemoveAsync(nicks),
                    "c" or "clear" => invocation.Client!.MonitorClearAsync(),
                    _ => invocation.Client!.MonitorListAsync(),
                };
            },
        });

        Register(new CommandDefinition
        {
            Name = "ignore",
            HelpKey = "command.helpIgnore",
            RequiresClient = false,
            Handler = invocation =>
            {
                var mask = invocation.Word(0);
                if (string.IsNullOrEmpty(mask))
                {
                    Reply(invocation, string.Join(", ", _hub.Ignores.Rules.Select(static r => r.Mask)));
                    return Task.CompletedTask;
                }

                if (!mask.Contains('!') && !mask.Contains('@'))
                {
                    mask += "!*@*";
                }

                _hub.Ignores.Add(mask, IgnoreFlags.All, invocation.Client?.NetworkName);
                _hub.Configuration.Ignores = _hub.Ignores.Rules;
                _hub.ConfigManager.Save();
                Reply(invocation, _hub.Localizer.Format("command.ignoreSuccess", mask));
                return Task.CompletedTask;
            },
        });

        Register(new CommandDefinition
        {
            Name = "unignore",
            RequiresClient = false,
            Handler = invocation =>
            {
                var mask = invocation.Word(0);
                if (!mask.Contains('!') && !mask.Contains('@'))
                {
                    mask += "!*@*";
                }

                var removed = _hub.Ignores.Remove(mask);
                _hub.Configuration.Ignores = _hub.Ignores.Rules;
                _hub.ConfigManager.Save();
                Reply(invocation, removed ? _hub.Localizer.Format("command.ignoreRemoved", mask) : _hub.Localizer.Format("command.ignoreNotFound", mask));
                return Task.CompletedTask;
            },
        });

        Register(new CommandDefinition
        {
            Name = "script",
            HelpKey = "command.helpScript",
            RequiresClient = false,
            Handler = invocation =>
            {
                var action = invocation.Word(0).ToLowerInvariant();
                var name = invocation.Rest(1);

                switch (action)
                {
                    case "load":
                        _hub.LoadScript(name);
                        break;
                    case "unload":
                        _hub.UnloadScript(name);
                        break;
                    case "reload":
                        _hub.ReloadScript(name);
                        break;
                    default:
                        var scripts = _hub.LoadedScripts;
                        if (scripts.Count == 0)
                        {
                            Reply(invocation, _hub.Localizer.Format("scripts.noScripts", _hub.ScriptDirectory));
                        }
                        else
                        {
                            foreach (var script in scripts)
                            {
                                Reply(invocation, _hub.Localizer.Format("command.scriptList", new Dictionary<string, object?>
                                {
                                    ["name"] = script.Name,
                                    ["version"] = script.Version,
                                    ["description"] = script.Description ?? script.Path,
                                }));
                            }
                        }

                        break;
                }

                return Task.CompletedTask;
            },
        });

        Register(new CommandDefinition
        {
            Name = "lang",
            HelpKey = "command.helpLang",
            RequiresClient = false,
            Handler = invocation =>
            {
                var code = invocation.Word(0);
                if (string.IsNullOrEmpty(code))
                {
                    Reply(invocation, string.Join(", ", _hub.Localizer.AvailableLanguages.Select(static l => $"{l.Code} ({l.NativeName})")));
                    return Task.CompletedTask;
                }

                _hub.Localizer.SetLanguage(code);
                _hub.Configuration.Language = code;
                _hub.ConfigManager.Save();
                LanguageChangeRequested?.Invoke(this, code);
                return Task.CompletedTask;
            },
        });

        Register(new CommandDefinition
        {
            Name = "emoji",
            HelpKey = "command.helpEmoji",
            RequiresClient = false,
            Handler = invocation =>
            {
                var query = invocation.Arguments.Trim();
                var results = EmojiShortcodes.Search(query, 30);
                if (results.Count == 0)
                {
                    Reply(invocation, _hub.Localizer.Format("command.emojiNotFound", query));
                    return Task.CompletedTask;
                }

                Reply(invocation, string.Join("   ", results.Select(static r => $"{r.Emoji} :{r.Name}:")));
                return Task.CompletedTask;
            },
        });

        Register(new CommandDefinition
        {
            Name = "help",
            RequiresClient = false,
            HelpKey = "command.helpHelp",
            Handler = invocation =>
            {
                var topic = invocation.Word(0);
                if (!string.IsNullOrEmpty(topic))
                {
                    if (_commands.TryGetValue(topic.TrimStart('/'), out var definition) && definition.HelpKey is not null)
                    {
                        Reply(invocation, _hub.Localizer.Get(definition.HelpKey));
                    }
                    else
                    {
                        Reply(invocation, _hub.Localizer.Format("error.unknownCommand", topic), true);
                    }

                    return Task.CompletedTask;
                }

                Reply(invocation, _hub.Localizer.Get("command.helpHeader"));
                var names = Commands.Select(static c => "/" + c.Name).OrderBy(static n => n, StringComparer.Ordinal);
                Reply(invocation, string.Join("  ", names));

                if (_hub.ScriptCommands.Count > 0)
                {
                    Reply(invocation, string.Join("  ", _hub.ScriptCommands.Select(static c => "/" + c.Name)));
                }

                return Task.CompletedTask;
            },
        });
    }

    private static string BuildBanMask(CommandInvocation invocation)
    {
        var argument = invocation.Word(0);
        if (string.IsNullOrEmpty(argument))
        {
            return string.Empty;
        }

        if (argument.Contains('!') || argument.Contains('@') || argument.Contains('$'))
        {
            return argument;
        }

        var user = invocation.Client?.State.FindUser(argument);
        return user?.Host is { Length: > 0 } host ? $"*!*@{host}" : $"{argument}!*@*";
    }

    private static Task SendCtcpTargeted(CommandInvocation invocation, string command, string? defaultArguments = null)
    {
        var target = invocation.Word(0) is { Length: > 0 } explicitTarget
            ? explicitTarget
            : invocation.Target;

        if (string.IsNullOrEmpty(target))
        {
            return Task.CompletedTask;
        }

        var arguments = defaultArguments ?? invocation.Rest(1);
        return invocation.Client!.SendCtcpAsync(target, command, arguments);
    }
}
