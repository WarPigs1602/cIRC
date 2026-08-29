# cIRC Lua Scripting Reference

This document is the complete reference for writing scripts for cIRC. It assumes
familiarity with Lua; if you are new to the language, the
[MoonSharp documentation](https://www.moonsharp.org/) and any Lua 5.2 tutorial
are good companions.

- [Overview](#overview)
- [The script editor](#the-script-editor)
- [Multiple scripts](#multiple-scripts)
- [The host object `irc`](#the-host-object-irc)
- [Event hooks](#event-hooks)
- [Cancel and rewrite](#cancel-and-rewrite)
- [Commands](#commands)
- [Timers](#timers)
- [Persistent settings](#persistent-settings)
- [Text formatting](#text-formatting)
- [Security model](#security-model)
- [Error handling](#error-handling)
- [Worked example](#worked-example)

---

## Overview

A script is a Lua 5.2 source file. When loaded it is executed once in its own
isolated `Script` instance (MoonSharp). Nothing is shared between scripts except
the host API exposed through the global `irc` table. Loading the same file twice
reloads it; the old hooks, commands and timers are discarded first.

Every script exposes optional metadata at the top level:

```lua
_NAME = "greeter"
_VERSION = "1.0.0"
_AUTHOR = "you"
_DESCRIPTION = "Greets people when they join."
```

The metadata is shown by `/script` and in the script editor. `Load` records the
first error in `LoadedScript.LastError` and the hub logs it; the script is not
added to the loaded list on failure.

---

## The script editor

cIRC ships with a dedicated script editor (open it from the main window, or via
the scripting settings). It is a full editor for Lua scripts with a menu bar:

- **File** – New, Open, Save, Save As, *Load into Client* (Ctrl+R) and Exit.
- **Edit** – Undo, Redo, Cut, Copy, Paste, Select All.
- **Insert** – paste ready-made snippets: event hooks (`irc.On`), commands
  (`irc.RegisterCommand`), timers (`irc.SetTimer`), `sendMessage`, `print`/`log`,
  colour/bold wrappers, and a complete script template.
- **Scripts** – refresh the loaded-scripts list and open the script folder.
- **Help** – open this documentation, or show the about box.

The editor talks directly to the running client: *Load into Client* saves the file
and loads (or reloads) it through the scripting engine, so you can edit, load and
test a script without leaving the editor. A side panel lists every loaded script
with **Edit**, **Reload** and **Unload** buttons, and the status bar shows the
current file, the caret position (`Ln x, Col y`) and whether scripting is enabled.

The `Tab` key inserts a tab character, so you can indent Lua code naturally.

The editor has a second tab, **Aliases**, where you manage command aliases
(`Name` → `Command`, with `$1..$9`, `$*`, `$channel`, `$nick` and `$network`
expansion). Add, edit and remove entries, then press **Save aliases**; changes are
written to the configuration and take effect immediately on the next input line.

## Multiple scripts

cIRC can run any number of scripts simultaneously. Each script:

- has its own Lua state, globals and up-values;
- can register its own event hooks, commands and timers;
- is unloaded independently, which removes only *its* hooks, commands and timers.

When an event fires, the hub dispatches it to every engine, and each engine calls
**all** hooks registered for that event name. If any hook sets
`event.cancelled = true`, the event is cancelled for the UI (for chat/input
events) — but other hooks still run. This means two scripts can both observe a
`message`, and one can rewrite the text while another logs it.

Command names *must* be unique across all scripts. Registering a command whose
name already exists overwrites the previous registration (last writer wins). The
`/help` listing shows all script and module commands.

---

## The host object `irc`

`irc` is a table. Functions that act on a network take the network name as their
first argument. Use `nil` or `""` to mean "the active network" (the registered
client, or the first client if none is active).

### Output

```lua
irc.print(network, target, text)        -- write a line into a window
irc.log(text)                          -- write to the diagnostic log
irc.send(network, rawLine)             -- send a raw line (needs allowRawSend)
irc.sendMessage(network, target, text) -- PRIVMSG
irc.sendNotice(network, target, text)  -- NOTICE
irc.sendAction(network, target, text)  -- CTCP ACTION (/me)
irc.ctcp(network, target, cmd, args?)  -- CTCP request
```

### Channel and user operations

```lua
irc.join(network, channel, key?)
irc.part(network, channel, reason?)
irc.nick(network, newNick)
irc.topic(network, channel, text?)      -- no text => request current topic
irc.kick(network, channel, nick, reason?)
irc.invite(network, nick, channel)
irc.mode(network, target, modes, ...args)
irc.away(network, message?)             -- empty message => back
irc.whois(network, nick)
```

### Connection lifecycle

```lua
irc.quit(network, message?)
irc.disconnect(network, message?)
irc.reconnect(network, message?)
```

### Introspection

```lua
irc.clients()                  -- table of network names
irc.channels(network)          -- table of joined channel names
irc.mynick(network)            -- current nickname
irc.isConnected(network)       -- boolean
irc.version                   -- cIRC version string
irc.getSetting(key)            -- string or nil
irc.setSetting(key, value)     -- omit value to delete
irc.strip(text)               -- remove colour/style codes
```

### Text formatting

```lua
irc.bold(text)
irc.italic(text)
irc.underline(text)
irc.color(text, fg, bg?)      -- fg/bg are palette indices 0-98
```

---

## Event hooks

```lua
irc.On("message", function(e)
    if e.text == "ping" then
        irc.sendMessage(e.network, e.target, "pong")
    end
end)
```

The event table always contains `name` and any fields documented in the event
table in the README. For chat events (`message`, `notice`, `action`, `input`) you
may also mutate:

- `e.cancelled` — set to `true` to suppress the line.
- `e.text` — assign a new string to rewrite it for every window.

Example – highlight every mention of your nick and hide bot spam:

```lua
irc.On("message", function(e)
    if e.nick == "annoyingbot" then
        e.cancelled = true
        return
    end
    local me = irc.mynick(e.network)
    if e.text:lower():find(me:lower(), 1, true) then
        irc.print(e.network, e.target, irc.bold("Highlight: ") .. e.nick .. ": " .. e.text)
    end
end)
```

The full event list (with fields) is in the README's *Events* table.

---

## Cancel and rewrite

The `input` event is special: it fires for a line typed into the input box *before*
it is sent. Cancelling it prevents the message from being sent; assigning
`e.text` rewrites what is sent:

```lua
irc.On("input", function(e)
    if e.text == "brb" then
        irc.away(e.network, "Be right back")
        e.cancelled = true   -- don't actually send "brb" as a message
    elseif e.text:sub(1,1) == "!" then
        e.text = e.text:sub(2)  -- strip a leading "!" escape
    end
end)
```

---

## Commands

```lua
irc.RegisterCommand("hello", "Greet someone: /hello <name>", function(c)
    local who = c.arguments ~= "" and c.arguments or "world"
    irc.sendMessage(c.network, c.target, "Hello, " .. who .. "!")
end)
```

The handler table `c` has:

- `c.command` – the command name as typed.
- `c.arguments` – everything after the command name.
- `c.network` – the active network for the window.
- `c.target` – the channel or nick of the active window (may be `nil`).

Commands are unregistered automatically when the owning script is unloaded.

---

## Timers

```lua
-- run once, on the next tick
irc.SetTimer(0, function()
    irc.log("loaded at " .. os.date("%H:%M:%S"))
end)

-- run every 10 minutes
irc.SetTimer(600, function()
    for _, net in ipairs(irc.clients()) do
        if irc.isConnected(net) then
            irc.send(net, "PING :" .. os.time())
        end
    end
end)
```

Timers are checked on the host tick (about every 500 ms). A timer with interval
`0` fires once and is then removed; a positive interval reschedules itself.

---

## Persistent settings

`irc.getSetting` / `irc.setSetting` read and write the `extensions` map in the
configuration file, so values survive restarts.

```lua
local count = tonumber(irc.getSetting("mycounter") or "0") + 1
irc.setSetting("mycounter", tostring(count))
```

`irc.getSetting` returns `nil` when the key is absent; use `or "default"` in Lua.

---

## Text formatting

`irc.color(text, fg, bg)` wraps text in mIRC colour codes. Indices follow the
standard 98-colour mIRC palette (0–98; 99 resets). Combine with the style
helpers for emphasis:

```lua
irc.print(nil, nil, irc.color("Error:", 4) .. " " .. irc.bold("permission denied"))
irc.print(nil, nil, irc.color("OK", 3) .. " connected")
```

`irc.strip(text)` removes all control characters, which is handy before matching
or logging.

---

## Security model

Scripts run in a MoonSharp sandbox:

- File and OS access (`io`, `os` beyond `date`/`time`, `require`, `dofile`,
  `loadfile`) is disabled.
- Each script is isolated; one script cannot read another's globals.
- `irc.send` (raw lines) is gated behind the `allowRawSend` configuration flag.
- Scripts only communicate with the client through the `irc` table.

Treat scripts from untrusted sources with the same care as any plugin.

---

## Error handling

If a hook throws, the error is recorded in `LoadedScript.LastError`, logged to the
diagnostic window, and the other scripts/hooks continue running. A script that
fails to *load* is not added to the loaded list.

You can inspect failures with `/script` (which lists scripts and their last
error) or by watching the diagnostic log.

---

## Worked example

A small "welcome bot" that greets newcomers, responds to a command, and logs
channel activity every minute:

```lua
_NAME = "welcomebot"
_VERSION = "1.0"
_AUTHOR = "you"
_DESCRIPTION = "Greets joins and answers /welcome."

irc.On("join", function(e)
    if e.self then return end
    irc.sendMessage(e.network, e.channel,
        "Hi " .. e.nick .. "! Welcome to " .. e.channel .. ".")
end)

irc.RegisterCommand("welcome", "Toggle the welcome bot: /welcome", function(c)
    local on = irc.getSetting("welcomebot.on") ~= "false"
    irc.setSetting("welcomebot.on", on and "false" or "true")
    irc.print(c.network, c.target, "Welcome bot " .. (on and "disabled" or "enabled"))
end)

irc.SetTimer(60, function()
    irc.log("welcomebot alive on " .. #irc.clients() .. " network(s)")
end)
```

Load it with `/script load welcomebot.lua` (after saving it into the script
directory) and try `/welcome` in any window.
