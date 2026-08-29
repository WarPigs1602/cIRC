-- cIRC Lua scripting -- connection utilities.
-- Demonstrates the connection lifecycle functions, notices and CTCP.
-- Load with: /script load connutils.lua

_NAME = "connutils"
_VERSION = "1.0"
_AUTHOR = "cIRC"
_DESCRIPTION = "Connection helpers: notice, ctcp, quit, reconnect, disconnect."

irc.RegisterCommand("note", "Send a notice: /note <target> <text>", function(c)
    local target, text = c.arguments:match("^(%S+)%s+(.*)")
    if target and text then
        irc.sendNotice(c.network, target, text)
    end
end)

irc.RegisterCommand("ctcptime", "Send a CTCP TIME: /ctcptime <nick>", function(c)
    if c.arguments ~= "" then
        irc.ctcp(c.network, c.arguments, "TIME")
    end
end)

irc.RegisterCommand("reconnect", "Reconnect the current network: /reconnect [message]", function(c)
    irc.reconnect(c.network, c.arguments ~= "" and c.arguments or nil)
end)

irc.RegisterCommand("disconnect", "Disconnect the current network: /disconnect [message]", function(c)
    irc.disconnect(c.network, c.arguments ~= "" and c.arguments or nil)
end)

irc.RegisterCommand("quitnet", "Quit the current network: /quitnet [message]", function(c)
    irc.quit(c.network, c.arguments ~= "" and c.arguments or nil)
end)

irc.RegisterCommand("raw", "Send a raw line: /raw <line>", function(c)
    if c.arguments ~= "" then
        irc.send(c.network, c.arguments)
    end
end)

-- When we receive a CTCP PING, echo a friendly log line (the client answers
-- automatically; this just observes the traffic).
irc.On("ctcp", function(e)
    if e.command == "PING" and not e.reply then
        irc.log(e.network .. ": " .. e.sender .. " pinged us via CTCP")
    end
end)

irc.On("connect", function(e)
    irc.print(e.network, nil, irc.bold("Connected to " .. e.network))
end)
