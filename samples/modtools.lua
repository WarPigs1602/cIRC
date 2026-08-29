-- cIRC Lua scripting -- moderation helper.
-- Shows how to build slash commands that drive channel moderation and how to
-- react to channel events. Load with: /script load modtools.lua

_NAME = "modtools"
_VERSION = "1.0"
_AUTHOR = "cIRC"
_DESCRIPTION = "Moderation commands: kick, ban, invite, mode and topic."

irc.RegisterCommand("kick", "Kick a user: /kick <nick> [reason]", function(c)
    if c.target == nil or c.target == "" then
        irc.print(c.network, c.target, "This command needs a channel window.")
        return
    end
    irc.kick(c.network, c.target, c.arguments:match("^(%S+)"), c.arguments:match("^%S+%s+(.*)"))
end)

irc.RegisterCommand("ban", "Ban a mask: /ban <nick|mask>", function(c)
    if c.target == nil or c.target == "" then return end
    irc.mode(c.network, c.target, "+b", c.arguments)
end)

irc.RegisterCommand("unban", "Unban a mask: /unban <mask>", function(c)
    if c.target == nil or c.target == "" then return end
    irc.mode(c.network, c.target, "-b", c.arguments)
end)

irc.RegisterCommand("invite", "Invite a nick: /invite <nick> [channel]", function(c)
    local nick = c.arguments:match("^(%S+)")
    local chan = c.arguments:match("^%S+%s+(%S+)") or c.target
    if nick and chan then
        irc.invite(c.network, nick, chan)
    end
end)

irc.RegisterCommand("topic", "Set the topic: /topic <text>", function(c)
    if c.target == nil or c.target == "" then return end
    irc.topic(c.network, c.target, c.arguments)
end)

irc.RegisterCommand("op", "Give ops: /op <nick>", function(c)
    if c.target == nil or c.target == "" then return end
    irc.mode(c.network, c.target, "+o", c.arguments)
end)

-- Announce joins/parts of operators in coloured text.
irc.On("join", function(e)
    if e.self then return end
    local line = irc.color("--> " .. e.nick .. " joined " .. e.channel, 3)
    irc.print(e.network, e.channel, line)
end)

irc.On("part", function(e)
    if e.self then return end
    local line = irc.color("<-- " .. e.nick .. " left " .. e.channel, 6)
    irc.print(e.network, e.channel, line)
end)
