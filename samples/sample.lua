-- cIRC Lua scripting -- "kitchen sink" demonstration.
-- The host exposes a global `irc` table. A script may register event hooks,
-- slash commands and timers. Multiple scripts can be loaded at the same time;
-- each one gets its own isolated Lua state.
--
-- Load this file with:  /script load sample.lua
-- Or list it under scripting.autoLoad in the configuration.

_NAME = "sample"
_VERSION = "2.0"
_AUTHOR = "cIRC"
_DESCRIPTION = "Demonstrates the full cIRC Lua API surface."

-- ---------------------------------------------------------------------------
-- Event hooks. The first argument is a table describing the event. Setting
-- e.cancelled = true hides the event from the user; setting e.text (on chat
-- events) rewrites the message for every window.
-- ---------------------------------------------------------------------------

irc.On("message", function(e)
    if e.text == "ping" then
        -- Send a reply to the same target on the same network.
        irc.sendMessage(e.network, e.target, "pong")
    end
end)

irc.On("notice", function(e)
    irc.log(e.network .. ": NOTICE from " .. e.nick .. ": " .. e.text)
end)

irc.On("action", function(e)
    irc.log(e.network .. " * " .. e.nick .. " " .. e.text)
end)

irc.On("join", function(e)
    -- Greet people as they enter a channel we are in.
    if not e.self then
        irc.sendMessage(e.network, e.channel, "Welcome to " .. e.channel .. ", " .. e.nick .. "!")
    end
end)

irc.On("part", function(e)
    irc.log(e.network .. ": " .. e.nick .. " left " .. e.channel .. (e.reason and (" (" .. e.reason .. ")") or ""))
end)

irc.On("kick", function(e)
    irc.log(e.network .. ": " .. e.nick .. " was kicked from " .. e.channel .. " by " .. (e.actor or "?"))
end)

irc.On("nick", function(e)
    irc.log(e.network .. ": " .. e.old .. " is now known as " .. e.new)
end)

irc.On("topic", function(e)
    irc.log(e.network .. " " .. e.channel .. " topic set by " .. (e.nick or "?") .. ": " .. e.topic)
end)

irc.On("ctcp", function(e)
    irc.log(e.network .. ": CTCP " .. e.command .. " from " .. e.sender .. (e.reply and " (reply)" or ""))
end)

irc.On("connect", function(e)
    irc.log(e.network .. ": connected (" .. e.message .. ")")
end)

irc.On("registered", function(e)
    irc.log(e.network .. ": registered as " .. e.nick)
end)

irc.On("disconnect", function(e)
    irc.log(e.network .. ": disconnected (" .. e.message .. ")")
end)

irc.On("tick", function()
    -- Fired roughly twice per second by the host. Keep it cheap.
end)

-- ---------------------------------------------------------------------------
-- Slash commands. The handler receives a table with command/arguments/
-- network/target. Registered commands appear in /help and can be unloaded
-- together with the script.
-- ---------------------------------------------------------------------------

irc.RegisterCommand("hello", "Greet someone: /hello <name>", function(c)
    local who = c.arguments ~= "" and c.arguments or "world"
    irc.sendMessage(c.network, c.target, "Hello, " .. who .. "!")
end)

irc.RegisterCommand("me2", "Send an ACTION: /me2 <text>", function(c)
    irc.sendAction(c.network, c.target, c.arguments)
end)

irc.RegisterCommand("netinfo", "Show connection state: /netinfo", function(c)
    irc.print(c.network, c.target, "Connected: " .. tostring(irc.isConnected(c.network)))
    irc.print(c.network, c.target, "Your nick: " .. irc.mynick(c.network))
    local chans = irc.channels(c.network)
    local list = ""
    for _, name in ipairs(chans) do list = list .. name .. " " end
    irc.print(c.network, c.target, "Channels: " .. (list ~= "" and list or "(none)"))
end)

irc.RegisterCommand("awayon", "Mark yourself away: /awayon <message>", function(c)
    irc.away(c.network, c.arguments)
    irc.print(c.network, c.target, "Now away: " .. c.arguments)
end)

irc.RegisterCommand("awayoff", "Return from away: /awayoff", function(c)
    irc.away(c.network, "")
    irc.print(c.network, c.target, "Back from away.")
end)

irc.RegisterCommand("whois2", "Whois a nick: /whois2 <nick>", function(c)
    if c.arguments ~= "" then
        irc.whois(c.network, c.arguments)
    end
end)

-- ---------------------------------------------------------------------------
-- Timers. The first argument is the interval in seconds. A 0 interval fires
-- once on the next tick.
-- ---------------------------------------------------------------------------

irc.SetTimer(3600, function()
    irc.log("Sample script heartbeat -- " .. os.date("%H:%M"))
end)

-- ---------------------------------------------------------------------------
-- Persistent settings (shared with the configuration file under "extensions").
-- ---------------------------------------------------------------------------

local seen = irc.getSetting("sample.seen") or "0"
irc.log("Sample script has been loaded " .. (tonumber(seen) + 1) .. " time(s).")
irc.setSetting("sample.seen", tostring(tonumber(seen) + 1))

irc.log("Sample script loaded. Try /hello, /netinfo or /help.")
