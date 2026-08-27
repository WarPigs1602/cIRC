-- cIRC Lua scripting example
-- The host exposes a global `irc` table. Scripts may register event hooks,
-- slash commands and timers. Metadata fields are optional.

_NAME = "sample"
_VERSION = "1.0"
_AUTHOR = "cIRC"
_DESCRIPTION = "Demonstrates the cIRC Lua API."

-- React to incoming messages. Set e.cancelled = true to hide a message,
-- or e.text = "..." to rewrite it for every window.
irc.On("message", function(e)
    if e.text == "ping" then
        irc.print(e.network, e.target, "pong")
    end
end)

-- React to channel joins.
irc.On("join", function(e)
    irc.log(e.network .. ": " .. e.nick .. " joined " .. e.channel)
end)

-- Register a new slash command: /hello <name>
irc.RegisterCommand("hello", "Greet someone", function(c)
    irc.sendMessage(c.network, c.target, "Hello, " .. (c.arguments ~= "" and c.arguments or "world") .. "!")
end)

-- Run a timer every 60 seconds.
irc.SetTimer(60, function()
    irc.log("The time is " .. os.date("%H:%M"))
end)
