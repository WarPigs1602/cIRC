# cIRC

A modern, extensible IRC client written in C# / .NET 10 with Avalonia for the
desktop UI. cIRC implements the IRCv3 feature set (capability negotiation, SASL,
message tags, batch, labeled-response, chathistory, monitor, …) and ships with a
powerful Lua scripting engine that can load **many scripts at once** and drive
almost every feature of the client.

Licensed under the [MIT License](LICENSE).

---

## Table of contents

- [Features](#features)
- [Architecture](#architecture)
- [Building and running](#building-and-running)
- [Configuration](#configuration)
- [Scripting with Lua](#scripting-with-lua)
  - [Loading and unloading scripts](#loading-and-unloading-scripts)
  - [Script metadata](#script-metadata)
  - [Events](#events)
  - [The `irc` API](#the-irc-api)
  - [Commands, timers and persistent settings](#commands-timers-and-persistent-settings)
  - [Sample scripts](#sample-scripts)
- [Documentation index](#documentation-index)

---

## Features

- **IRCv3.2 capable** – CAP LS 302 negotiation, SASL (PLAIN, SCRAM-SHA-256/512,
  EXTERNAL via client certificates), message tags, batch, labeled-response,
  chathistory, monitor, STS, invite-notify, away-notify, account-notify,
  chghost, setname, userhost-in-names, extended-join and more.
- **Multiple networks** – connect to several servers simultaneously, each with its
  own auto-join list, perform commands, monitor list and identity.
- **Secure transport** – TLS with certificate validation, client certificates and
  an optional SOCKS/HTTP proxy.
- **Built-in ident server** – answers ident queries for NAT'd connections.
- **Rich chat** – colours, bold/italic/underline, emoji shortcodes, CTCP
  (VERSION/PING/TIME/…), typing notifications, reactions and message history.
- **Logging** – per-channel, per-network chat logs.
- **Ignore list** – full mask + flag based filtering with network scope.
- **Localisation** – UI strings via JSON localisers; switch at runtime with
  `/lang`.
- **Lua scripting** – a sandboxed MoonSharp engine that exposes the full client
  API: hooks for every protocol event, custom slash commands, repeating timers
  and persistent key/value settings. Any number of scripts can be loaded at the
  same time, each in its own isolated state.

---

## Architecture

```
cIRC.Core            Protocol, state tracking, networking, configuration,
│                    localisation, logging, scripting contracts, modules.
├── Client           IrcClient (transport + IRCv3), IrcHub (coordinator),
│                    CommandProcessor (user input), IgnoreList.
├── Scripting        IScriptHost / IScriptEngine contracts, ScriptEvent,
│                    ScriptCommandContext, LoadedScript metadata.
├── Capabilities     CapabilitySet, BatchTracker, StsPolicy.
├── Sasl             Mechanism selector + PLAIN/SCRAM/EXTERNAL.
├── Net              IrcConnection, IdentServer, ProxyConnector,
│                    IrcTextEncoding, CertificateTools.
├── State            IrcSessionState, IrcChannel, IrcUser.
├── Formatting       IrcFormatting (mIRC control codes), Ctcp.
└── Text             Emoji shortcodes / presentation helpers.

cIRC.Scripting.Lua  MoonSharp backed implementation of IScriptEngine.

cIRC.Desktop        Avalonia UI: windows, view models, controls, the
│                    script editor and the localiser.
└── Views / ViewModels

cIRC.Core.Tests     xUnit tests for formatting, capabilities, SASL, the
                    Lua engine and IRC message parsing.
```

`IrcHub` is the central coordinator. It owns every `IrcClient`, the scripting
engines, the modules, the command processor and the configuration. The UI talks
to the hub instead of individual clients, which keeps the scripting host and the
front-end decoupled.

---

## Building and running

Requirements: the .NET 10 SDK.

```bash
# restore and build everything
dotnet build

# run the desktop client
dotnet run --project src/cIRC.Desktop

# run the test suite
dotnet test
```

A self-contained build for distribution can be produced with `dotnet publish
src/cIRC.Desktop -c Release`. Pre-built bundles for Linux (x64), macOS
(arm64/x64) and Windows are emitted under `src/cIRC.Desktop/bin/Release/`.

---

## Configuration

Settings live in `configuration.json` (created on first start) inside the data
directory. Highlights of the `scripting` section:

```json
{
  "scripting": {
    "enabled": true,
    "allowRawSend": true,
    "scriptDirectory": "",
    "autoLoad": [ "sample.lua", "modtools.lua", "connutils.lua", "antiidle.lua" ]
  }
}
```

- `enabled` – master switch for the scripting subsystem.
- `allowRawSend` – lets scripts issue raw protocol lines through `irc.send`.
- `scriptDirectory` – folder that holds the scripts. When empty, a `scripts`
  subdirectory of the data directory is used.
- `autoLoad` – file names (relative to the script directory) loaded on start-up.

Scripts listed in `autoLoad` are loaded in order; each one gets its own Lua
state, so they never interfere with one another.

---

## Scripting with Lua

cIRC embeds [MoonSharp](https://www.moonsharp.org/), a managed Lua 5.2
interpreter. Scripts run in a sandbox without access to the file system or
`require`, so they can only talk to the host through the global `irc` table.

### Loading and unloading scripts

From the input box:

```
/script load sample.lua      # load (or reload) a script
/script unload sample.lua    # unload a script and remove its commands
/script reload sample.lua    # reload a script
/script                     # list all loaded scripts
```

You can also drop scripts into the script directory listed under
**Settings → Scripting** and add their file name to `autoLoad`.

### Script metadata

At the top of a script you may declare a few optional fields:

```lua
_NAME = "sample"
_VERSION = "2.0"
_AUTHOR = "cIRC"
_DESCRIPTION = "Demonstrates the full cIRC Lua API surface."
```

They are shown by `/script` and in the script editor. If `_NAME` is missing, the
file name (without extension) is used.

### Events

Register a handler with `irc.On(eventName, function(event) … end)`. The handler
receives a table describing the event. For chat events you may set
`event.cancelled = true` to hide the line from the UI, or assign a new string to
`event.text` (message/notice/action/input) to rewrite it.

| Event | Fields | Notes |
| --- | --- | --- |
| `message` | `network, target, nick, mask, text, self, private, account, msgid` | a PRIVMSG |
| `notice` | same as `message` | a NOTICE |
| `action` | same as `message` | a CTCP ACTION (`/me`) |
| `ctcp` | `network, sender, target, channel, command, arguments, reply` | any CTCP request or reply |
| `join` | `network, channel, nick, mask, self` | |
| `part` | `network, channel, nick, reason, self` | |
| `quit` | `network, nick, reason, netsplit` | |
| `kick` | `network, channel, nick, actor, reason, self` | |
| `nick` | `network, old, new, self` | |
| `mode` | `network, target, nick, modes` | `nick` is the actor |
| `topic` | `network, channel, topic, nick` | `nick` set it |
| `invite` | `network, channel, nick, target` | `nick` invited, `target` is the invitee |
| `raw_in` / `raw_out` | `network, line` | every raw protocol line |
| `connect` | `network, message` | |
| `registered` | `network, nick` | after the welcome burst |
| `disconnect` | `network, message` | |
| `capabilities` | `network, action, capabilities` | CAP LS/LIST/ACK/NEW/DEL |
| `sasl` | `network, mechanism, success, message` | |
| `monitor` | `network, nicks, online` | MONITOR online/offline |
| `input` | `network, target, text` | typed line before it is sent |
| `tick` | – | fired ~twice per second |
| `unload` | – | the script is being removed |

### The `irc` API

All functions take `network` as their first argument. A `nil` or empty network
selects the active/registered connection.

**Output**
| Function | Description |
| --- | --- |
| `irc.print(network, target, text)` | write a line into a window |
| `irc.log(text)` | write to the diagnostic log |
| `irc.send(network, rawLine)` | send a raw protocol line (needs `allowRawSend`) |
| `irc.sendMessage(network, target, text)` | send a PRIVMSG |
| `irc.sendNotice(network, target, text)` | send a NOTICE |
| `irc.sendAction(network, target, text)` | send a CTCP ACTION (`/me`) |
| `irc.ctcp(network, target, command, args?)` | send a CTCP request |

**Channel and user operations**
| Function | Description |
| --- | --- |
| `irc.join(network, channel, key?)` | join a channel |
| `irc.part(network, channel, reason?)` | leave a channel |
| `irc.nick(network, newNick)` | change your nickname |
| `irc.topic(network, channel, text?)` | set (or, with no text, request) the topic |
| `irc.kick(network, channel, nick, reason?)` | kick a user |
| `irc.invite(network, nick, channel)` | invite a user |
| `irc.mode(network, target, modes, ...args)` | set a channel or user mode |
| `irc.away(network, message?)` | mark yourself away (empty message = back) |
| `irc.whois(network, nick)` | issue a WHOIS |

**Connection lifecycle**
| Function | Description |
| --- | --- |
| `irc.quit(network, message?)` | quit the network |
| `irc.disconnect(network, message?)` | disconnect without quitting |
| `irc.reconnect(network, message?)` | drop and reconnect, keeping channels |

**Introspection**
| Function | Returns |
| --- | --- |
| `irc.clients()` | a table of network names |
| `irc.channels(network)` | a table of channel names you are in |
| `irc.mynick(network)` | your current nickname |
| `irc.isConnected(network)` | `true` when connected |
| `irc.version` | the cIRC version string |
| `irc.getSetting(key)` | a persistent string or `nil` |
| `irc.setSetting(key, value)` | store a string (omit value to delete) |
| `irc.strip(text)` | remove IRC colour/style control codes |

**Text formatting** (mIRC control codes)
| Function | Description |
| --- | --- |
| `irc.bold(text)` | wrap text in bold codes |
| `irc.italic(text)` | wrap text in italic codes |
| `irc.underline(text)` | wrap text in underline codes |
| `irc.color(text, fg, bg?)` | wrap text in colour codes (0–98) |

**Registration**
| Function | Description |
| --- | --- |
| `irc.On(eventName, handler)` | register an event hook |
| `irc.RegisterCommand(name, description, handler)` | add a `/name` slash command |
| `irc.SetTimer(seconds, handler)` | run `handler` every `seconds` (0 = once) |

### Commands, timers and persistent settings

A custom command registered with `irc.RegisterCommand` is invoked with a table
that has `command`, `arguments`, `network` and `target`. Registered commands are
listed by `/help` and are automatically removed when the script is unloaded.

Timers call their handler on the host tick (roughly every 500 ms the host checks
whether a timer is due). A timer with an interval of `0` fires once on the next
tick and is then discarded.

`irc.getSetting` / `irc.setSetting` read and write the `extensions` block of the
configuration file, so values survive restarts.

### Sample scripts

The `samples/` directory contains ready-to-load examples that together exercise
the whole API:

- `sample.lua` – the "kitchen sink": every event hook, several commands, a timer
  and persistent settings.
- `modtools.lua` – moderation: `/kick`, `/ban`, `/unban`, `/invite`, `/topic`,
  `/op` plus coloured join/part banners.
- `connutils.lua` – connection helpers: `/note` (notice), `/ctcptime`,
  `/reconnect`, `/disconnect`, `/quitnet`, `/raw`.
- `antiidle.lua` – a repeating timer that keeps the connection alive with CTCP
  PINGs; configurable interval via a setting.

---

## Documentation index

- English: [`docs/SCRIPTING.md`](docs/SCRIPTING.md)
- Deutsch: [`docs/SCRIPTING.de.md`](docs/SCRIPTING.de.md)
