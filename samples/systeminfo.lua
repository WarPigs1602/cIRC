-- cIRC Lua scripting -- compact system information reporter.
-- Registers /systeminfo which posts the essentials (client, OS/runtime, CPU, RAM, GPU, uptime)
-- to the current window. Uses the irc.systemInfo() host API.
--
-- Load:  /script load systeminfo.lua   (or list under scripting.autoLoad)

_NAME = "systeminfo"
_VERSION = "1.1"
_AUTHOR = "cIRC"
_DESCRIPTION = "Posts a compact system summary to the channel via /systeminfo."

local function field(label, value)
    return ("%-9s %s"):format(label .. ":", tostring(value or "n/a"))
end

irc.RegisterCommand("systeminfo", "Post a system summary to the channel", function(c)
    local i = irc.systemInfo()

    local lines = {
        field("Client", "cIRC " .. i.clientVersion),
        field("Runtime", i.framework .. " (" .. i.arch .. ")"),
        field("OS", i.os),
        field("CPU", i.cpuName .. ", " .. i.processors .. " cores"),
        field("RAM", (i.totalRamMB and (i.totalRamMB .. " MB") or "n/a") .. " total, " .. i.workingSetMB .. " MB used"),
        field("Uptime", "client " .. i.uptime .. ", system " .. i.systemUptime),
    }

    for _, gpu in ipairs(i.gpus or {}) do
        lines[#lines + 1] = field("GPU", gpu)
    end

    irc.sendMessage(c.network, c.target, table.concat(lines, "\n"))
end)
