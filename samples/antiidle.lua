-- cIRC Lua scripting -- anti-idle / keep-alive.
-- Uses a repeating timer to keep the connection alive with a harmless action.
-- Load with: /script load antiidle.lua

_NAME = "antiidle"
_VERSION = "1.0"
_AUTHOR = "cIRC"
_DESCRIPTION = "Sends a periodic CTCP PING to keep the connection alive."

-- Interval in seconds between pings.
local interval = irc.getSetting("antiidle.interval") or "300"
irc.setSetting("antiidle.interval", interval)

irc.SetTimer(tonumber(interval), function()
    for _, network in ipairs(irc.clients()) do
        if irc.isConnected(network) then
            -- Pick the first channel we are in and ping it.
            local chans = irc.channels(network)
            if #chans > 0 then
                irc.ctcp(network, chans[1], "PING", tostring(os.time()))
            end
        end
    end
end)

irc.RegisterCommand("antiidleset", "Set the interval in seconds: /antiidleset <seconds>", function(c)
    if c.arguments ~= "" then
        irc.setSetting("antiidle.interval", c.arguments)
        irc.print(c.network, c.target, "Anti-idle interval set to " .. c.arguments .. "s (applies after reload).")
    end
end)

irc.log("Anti-idle active, pinging every " .. interval .. "s.")
