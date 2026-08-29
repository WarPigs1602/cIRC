using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using MoonSharp.Interpreter;
using CIrc.Core.Client;
using CIrc.Core.Configuration;
using CIrc.Core.Localization;
using CIrc.Core.Scripting;

namespace CIrc.Scripting.Lua;

/// <summary>
/// Scripting backend that runs Lua files through MoonSharp. Every script gets its own isolated
/// Lua state and a global <c>irc</c> table exposing the host API.
/// </summary>
public sealed class LuaEngine : IScriptEngine
{
    private IScriptHost? _host;
    private readonly Lock _gate = new();

    private readonly Dictionary<string, LoadedLuaScript> _scripts = [];

    public string Name => "Lua";

    public IReadOnlyList<string> FileExtensions => [".lua"];

    public IReadOnlyList<LoadedScript> Scripts
    {
        get
        {
            lock (_gate)
            {
                return [.. _scripts.Values.Select(static s => s.Meta)];
            }
        }
    }

    public void Initialise(IScriptHost host) => _host = host;

    public LoadedScript Load(string path)
    {
        if (_host is null)
        {
            throw new InvalidOperationException("The Lua engine has not been initialised.");
        }

        var fileInfo = new FileInfo(path);
        var id = fileInfo.Name;

        LoadedLuaScript owner;
        lock (_gate)
        {
            if (_scripts.TryGetValue(id, out _))
            {
                Unload(id);
            }

            var code = File.ReadAllText(path);
            var script = CreateScript();
            owner = new LoadedLuaScript(id, path, script);
            script.Globals["irc"] = BuildApiTable(script, owner, _host);

            script.DoString(code);
            ReadMetadata(owner, script);

            _scripts[id] = owner;
        }

        return owner.Meta;
    }

    public bool Unload(string idOrName)
    {
        LoadedLuaScript? owner = Resolve(idOrName);
        if (owner is null)
        {
            return false;
        }

        lock (_gate)
        {
            _host?.UnregisterCommands(owner.Meta.Id);
            DispatchUnload(owner);
            _scripts.Remove(owner.Meta.Id);
        }

        return true;
    }

    public LoadedScript? Reload(string idOrName)
    {
        var owner = Resolve(idOrName);
        if (owner is null)
        {
            return null;
        }

        var path = owner.Meta.Path;
        Unload(owner.Meta.Id);
        return Load(path);
    }

    public bool Dispatch(ScriptEvent scriptEvent)
    {
        if (_host is null)
        {
            return false;
        }

        var cancelled = false;
        string? replacement = null;

        lock (_gate)
        {
            foreach (var owner in _scripts.Values)
            {
                foreach (var hook in owner.Hooks.Where(h => h.EventName == scriptEvent.Name).ToList())
                {
                    try
                    {
                        var table = BuildTable(owner.Script, scriptEvent);
                        owner.Script.Call(hook.Function, table);

                        var cancelledValue = table.Get("cancelled");
                        if (cancelledValue.Type == DataType.Boolean && cancelledValue.Boolean)
                        {
                            cancelled = true;
                        }

                        var textValue = table.Get("text");
                        if (textValue.Type == DataType.String && !string.IsNullOrEmpty(textValue.String))
                        {
                            replacement = textValue.String;
                        }
                    }
                    catch (Exception ex)
                    {
                        owner.Meta.LastError = ex.Message;
                        _host.Log($"Lua script {owner.Meta.Name} failed on event {scriptEvent.Name}: {ex.Message}");
                    }
                }
            }
        }

        if (cancelled)
        {
            scriptEvent.Cancelled = true;
        }

        if (replacement is not null)
        {
            scriptEvent.ReplacementText = replacement;
        }

        return cancelled;
    }

    public bool TryExecuteCommand(ScriptCommandContext context)
    {
        if (_host is null)
        {
            return false;
        }

        var executed = false;
        lock (_gate)
        {
            foreach (var owner in _scripts.Values)
            {
                foreach (var command in owner.Commands.Where(c =>
                             c.Name.Equals(context.Command, StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    try
                    {
                        var table = new Table(owner.Script);
                        table["command"] = context.Command;
                        table["arguments"] = context.Arguments;
                        table["network"] = context.NetworkName;
                        table["target"] = context.Target;
                        owner.Script.Call(command.Function, table);
                        executed = true;
                    }
                    catch (Exception ex)
                    {
                        owner.Meta.LastError = ex.Message;
                        _host.Log($"Lua script {owner.Meta.Name} failed on command /{context.Command}: {ex.Message}");
                    }
                }
            }
        }

        return executed;
    }

    public void Tick()
    {
        if (_host is null)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        lock (_gate)
        {
            foreach (var owner in _scripts.Values)
            {
                foreach (var timer in owner.Timers.ToList())
                {
                    if (now < timer.NextRun)
                    {
                        continue;
                    }

                    try
                    {
                        owner.Script.Call(timer.Function);
                    }
                    catch (Exception ex)
                    {
                        owner.Meta.LastError = ex.Message;
                        _host.Log($"Lua script {owner.Meta.Name} failed in timer: {ex.Message}");
                    }

                    if (timer.Interval <= TimeSpan.Zero)
                    {
                        owner.Timers.Remove(timer);
                    }
                    else
                    {
                        timer.NextRun = now + timer.Interval;
                    }
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var owner in _scripts.Values)
            {
                DispatchUnload(owner);
            }

            _scripts.Clear();
        }
    }

    // ---------------------------------------------------------------------------------------
    // Internals
    // ---------------------------------------------------------------------------------------

    private static Table BuildSystemInfoTable(Script script)
    {
#pragma warning disable CA1416 // Detailed system queries use WMI (Windows-only), guarded by try/catch.
        var table = new Table(script);
        var process = Process.GetCurrentProcess();
        var processUptime = DateTimeOffset.Now - process.StartTime;
        var systemUptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var entry = Assembly.GetEntryAssembly();

        table["clientVersion"] = (entry ?? typeof(LuaEngine).Assembly).GetName().Version?.ToString() ?? "0.0.0";
        table["os"] = RuntimeInformation.OSDescription;
        table["osPlatform"] = Environment.OSVersion.Platform.ToString();
        table["osVersion"] = Environment.OSVersion.Version.ToString();
        table["arch"] = RuntimeInformation.OSArchitecture.ToString();
        table["framework"] = RuntimeInformation.FrameworkDescription;
        table["clrVersion"] = Environment.Version.ToString();
        table["processors"] = Environment.ProcessorCount;
        table["cpuName"] = QueryWmi("SELECT Name FROM Win32_Processor",
            o => o["Name"]?.ToString()).FirstOrDefault() ?? "Unknown";
        table["totalRamMB"] = GetTotalRamMB();
        table["workingSetMB"] = Math.Round(process.WorkingSet64 / 1_048_576.0);
        table["uptimeSeconds"] = (int)processUptime.TotalSeconds;
        table["uptime"] = processUptime.ToString(@"d\.hh\:mm\:ss");
        table["systemUptimeSeconds"] = (int)systemUptime.TotalSeconds;
        table["systemUptime"] = systemUptime.ToString(@"d\.hh\:mm\:ss");
        table["installDate"] = GetInstallDate().ToString("yyyy-MM-dd HH:mm:ss");
        table["computerName"] = Environment.MachineName;
        table["userName"] = Environment.UserName;

        var gpus = new Table(script);
        foreach (var line in QueryWmi("SELECT Name, AdapterRAM FROM Win32_VideoController", o =>
                 {
                     var name = o["Name"]?.ToString() ?? "GPU";
                     var ram = o["AdapterRAM"];
                     if (ram is not null && ulong.TryParse(ram.ToString(), out var bytes) && bytes > 0)
                     {
                         name += $" ({bytes / 1_048_576.0 / 1024.0:0.0} GB)";
                     }

                     return name;
                 }))
        {
            gpus.Append(DynValue.NewString(line));
        }

        table["gpus"] = gpus;

        var drives = new Table(script);
        foreach (var line in QueryWmi(
                     "SELECT DeviceID, Size, FreeSpace FROM Win32_LogicalDisk WHERE DriveType = 3", o =>
                     {
                         var id = o["DeviceID"]?.ToString() ?? "?";
                         if (ulong.TryParse(o["Size"]?.ToString(), out var size) && size > 0)
                         {
                             var free = ulong.TryParse(o["FreeSpace"]?.ToString(), out var f) ? f : 0UL;
                             return $"{id} {free / 1.0 / (1 << 30):0.0}/{size / (1 << 30):0.0} GB " +
                                    $"({100.0 * free / size:0.0}% free)";
                         }

                         return $"{id}";
                     }))
        {
            drives.Append(DynValue.NewString(line));
        }

        table["drives"] = drives;

        var adapters = new Table(script);
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()
                     .Where(static n => n.OperationalStatus == OperationalStatus.Up))
        {
            var addresses = string.Join(", ", ni.GetIPProperties().UnicastAddresses
                .Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                .Select(static a => a.Address.ToString()));
            var speed = ni.Speed > 0 ? $"{ni.Speed / 1_000_000.0:0.0} Mbps" : "n/a";
            adapters.Append(DynValue.NewString(
                $"{ni.Name} ({ni.NetworkInterfaceType}) {speed} {ni.GetPhysicalAddress()} {addresses}"));
        }

        table["networkAdapters"] = adapters;

        var audio = new Table(script);
        foreach (var line in QueryWmi("SELECT Name FROM Win32_SoundDevice", o => o["Name"]?.ToString()))
        {
            audio.Append(DynValue.NewString(line));
        }

        table["audioDevices"] = audio;

#pragma warning restore CA1416

        return table;
    }

    private static List<string> QueryWmi(string query, Func<ManagementObject, string?> selector)
    {
        var result = new List<string>();
#pragma warning disable CA1416 // WMI is Windows-only; calls are guarded by a try/catch.
        try
        {
            using var searcher = new ManagementObjectSearcher(query);
            foreach (ManagementObject obj in searcher.Get())
            {
                try
                {
                    var line = selector(obj);
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        result.Add(line);
                    }
                }
                finally
                {
                    obj.Dispose();
                }
            }
        }
        catch
        {
            // WMI is only available on Windows; other platforms return no entries.
        }
#pragma warning restore CA1416

        return result;
    }

    private static double? GetTotalRamMB()
    {
#pragma warning disable CA1416 // WMI is Windows-only; guarded by a try/catch.
        var wmi = QueryWmi("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem", o => o["TotalPhysicalMemory"]?.ToString())
            .FirstOrDefault();
#pragma warning restore CA1416
        if (wmi is not null && ulong.TryParse(wmi, out var bytes))
        {
            return Math.Round(bytes / 1_048_576.0);
        }

        // Fallback for Linux.
        try
        {
            var meminfo = File.ReadAllText("/proc/meminfo");
            var match = System.Text.RegularExpressions.Regex.Match(meminfo, @"MemTotal:\s*(\d+)\s*kB");
            if (match.Success && double.TryParse(match.Groups[1].Value, out var kb))
            {
                return Math.Round(kb / 1024.0);
            }
        }
        catch
        {
            // Ignore — memory information is best effort.
        }

        return null;
    }

    private static DateTime GetInstallDate()
    {
        try
        {
            var location = (Assembly.GetEntryAssembly() ?? typeof(LuaEngine).Assembly).Location;
            if (!string.IsNullOrEmpty(location) && File.Exists(location))
            {
                return File.GetCreationTime(location);
            }
        }
        catch
        {
            // Ignore and fall back to build/version time.
        }

        return DateTime.MinValue;
    }

    private LoadedLuaScript? Resolve(string idOrName)
    {
        lock (_gate)
        {
            if (_scripts.TryGetValue(idOrName, out var owner))
            {
                return owner;
            }

            return _scripts.Values.FirstOrDefault(s =>
                s.Meta.Name.Equals(idOrName, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static Script CreateScript()
    {
        var modules = CoreModules.Preset_Default &
                     ~CoreModules.IO & ~CoreModules.LoadMethods & ~CoreModules.Debug;
        return new Script(modules);
    }

    private static void ReadMetadata(LoadedLuaScript owner, Script script)
    {
        var name = script.Globals.Get("_NAME");
        owner.Meta.Name = name.Type == DataType.String && !string.IsNullOrWhiteSpace(name.String)
            ? name.String
            : Path.GetFileNameWithoutExtension(owner.Meta.Path);

        var version = script.Globals.Get("_VERSION");
        if (version.Type == DataType.String)
        {
            owner.Meta.Version = version.String;
        }

        var author = script.Globals.Get("_AUTHOR");
        if (author.Type == DataType.String)
        {
            owner.Meta.Author = author.String;
        }

        var description = script.Globals.Get("_DESCRIPTION");
        if (description.Type == DataType.String)
        {
            owner.Meta.Description = description.String;
        }
    }

    private static Table BuildTable(Script script, ScriptEvent scriptEvent)
    {
        var table = new Table(script);
        table["name"] = scriptEvent.Name;

        foreach (var (key, value) in scriptEvent.Data)
        {
            table[key] = value switch
            {
                null => DynValue.Nil,
                string s => DynValue.NewString(s),
                bool b => DynValue.NewBoolean(b),
                int or long or double => DynValue.NewNumber(Convert.ToDouble(value)),
                _ => DynValue.NewString(value.ToString() ?? string.Empty),
            };
        }

        return table;
    }

    private void DispatchUnload(LoadedLuaScript owner)
    {
        if (_host is null)
        {
            return;
        }

        foreach (var hook in owner.Hooks.Where(h => h.EventName == ScriptEvents.Unload).ToList())
        {
            try
            {
                owner.Script.Call(hook.Function);
            }
            catch (Exception ex)
            {
                owner.Meta.LastError = ex.Message;
                _host.Log($"Lua script {owner.Meta.Name} failed on unload: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Builds the <c>irc</c> global table exposed to a script. Each entry is a MoonSharp callback
    /// that forwards to the host and the owning script.
    /// </summary>
    private static Table BuildApiTable(Script script, LoadedLuaScript owner, IScriptHost host)
    {
        var irc = new Table(script);
        var hostRef = host;

        irc["version"] = typeof(LuaEngine).Assembly.GetName().Version?.ToString() ?? "0.0.0";

        irc["print"] = Callback(args =>
        {
            hostRef.Print(ArgString(args, 0), ArgString(args, 1), ArgString(args, 2));
            return DynValue.Nil;
        });

        irc["log"] = Callback(args =>
        {
            hostRef.Log(ArgString(args, 0));
            return DynValue.Nil;
        });

        irc["send"] = Callback(args =>
        {
            _ = hostRef.SendRawAsync(ArgString(args, 0), ArgString(args, 1));
            return DynValue.Nil;
        });

        irc["sendMessage"] = Callback(args =>
        {
            _ = hostRef.SendMessageAsync(ArgString(args, 0), ArgString(args, 1), ArgString(args, 2));
            return DynValue.Nil;
        });

        irc["sendAction"] = Callback(args =>
        {
            _ = hostRef.SendActionAsync(ArgString(args, 0), ArgString(args, 1), ArgString(args, 2));
            return DynValue.Nil;
        });

        irc["join"] = Callback(args =>
        {
            _ = hostRef.JoinAsync(ArgString(args, 0), ArgString(args, 1), ArgString(args, 2));
            return DynValue.Nil;
        });

        irc["part"] = Callback(args =>
        {
            _ = hostRef.PartAsync(ArgString(args, 0), ArgString(args, 1), ArgString(args, 2));
            return DynValue.Nil;
        });

        irc["getSetting"] = Callback(args =>
        {
            var value = hostRef.GetSetting(ArgString(args, 0));
            return value is null ? DynValue.Nil : DynValue.NewString(value);
        });

        irc["setSetting"] = Callback(args =>
        {
            hostRef.SetSetting(ArgString(args, 0), ArgString(args, 1));
            return DynValue.Nil;
        });

        irc["strip"] = Callback(args =>
            DynValue.NewString(CIrc.Core.Formatting.IrcFormatting.Strip(ArgString(args, 0))));

        irc["clients"] = Callback(_ =>
        {
            var table = new Table(script);
            foreach (var client in hostRef.Clients)
            {
                table.Append(DynValue.NewString(client.NetworkName));
            }

            return DynValue.NewTable(table);
        });

        irc["On"] = Callback(args =>
        {
            var eventName = ArgString(args, 0);
            var handler = args[1];
            if (!string.IsNullOrEmpty(eventName) && handler.Type == DataType.Function)
            {
                owner.Hooks.Add(new ScriptHook { EventName = eventName, Function = handler });
                if (!owner.Meta.HookedEvents.Contains(eventName))
                {
                    owner.Meta.HookedEvents.Add(eventName);
                }
            }

            return DynValue.Nil;
        });

        irc["RegisterCommand"] = Callback(args =>
        {
            var name = ArgString(args, 0);
            var handler = args[args.Count - 1];
            if (string.IsNullOrEmpty(name) || handler.Type != DataType.Function)
            {
                return DynValue.Nil;
            }

            var description = args.Count > 2 && args[1].Type == DataType.String ? args[1].String : null;
            var normalised = name.TrimStart('/');
            owner.Commands.Add(new ScriptCommand { Name = normalised, Function = handler });
            if (!owner.Meta.RegisteredCommands.Contains(normalised))
            {
                owner.Meta.RegisteredCommands.Add(normalised);
            }

            hostRef.RegisterCommand(owner.Meta.Id, normalised, description, context =>
            {
                var table = new Table(script);
                table["command"] = context.Command;
                table["arguments"] = context.Arguments;
                table["network"] = context.NetworkName;
                table["target"] = context.Target;
                owner.Script.Call(handler, table);
            });

            return DynValue.Nil;
        });

        irc["SetTimer"] = Callback(args =>
        {
            var handler = args[1];
            if (handler.Type != DataType.Function)
            {
                return DynValue.Nil;
            }

            owner.Timers.Add(new ScriptTimer
            {
                Function = handler,
                Interval = TimeSpan.FromSeconds(args[0].Number),
                NextRun = DateTimeOffset.Now + TimeSpan.FromSeconds(args[0].Number),
            });

            return DynValue.Nil;
        });

        // ------------------------------------------------------------------
        // Channel / user operations. Each resolves the client for the given
        // network and forwards to the matching IrcClient command.
        // ------------------------------------------------------------------

        irc["sendNotice"] = Callback(args =>
        {
            if (hostRef.FindClient(ArgString(args, 0)) is { } client)
            {
                _ = client.SendNoticeAsync(ArgString(args, 1), ArgString(args, 2));
            }

            return DynValue.Nil;
        });

        irc["nick"] = Callback(args =>
        {
            if (hostRef.FindClient(ArgString(args, 0)) is { } client)
            {
                _ = client.SetNickAsync(ArgString(args, 1));
            }

            return DynValue.Nil;
        });

        irc["topic"] = Callback(args =>
        {
            if (hostRef.FindClient(ArgString(args, 0)) is { } client)
            {
                var channel = ArgString(args, 1);
                var topic = ArgString(args, 2);
                _ = string.IsNullOrEmpty(topic) ? client.RequestTopicAsync(channel) : client.SetTopicAsync(channel, topic);
            }

            return DynValue.Nil;
        });

        irc["kick"] = Callback(args =>
        {
            if (hostRef.FindClient(ArgString(args, 0)) is { } client)
            {
                _ = client.KickAsync(ArgString(args, 1), ArgString(args, 2), args.Count > 3 ? ArgString(args, 3) : null);
            }

            return DynValue.Nil;
        });

        irc["invite"] = Callback(args =>
        {
            if (hostRef.FindClient(ArgString(args, 0)) is { } client)
            {
                _ = client.InviteAsync(ArgString(args, 1), ArgString(args, 2));
            }

            return DynValue.Nil;
        });

        irc["mode"] = Callback(args =>
        {
            if (hostRef.FindClient(ArgString(args, 0)) is { } client)
            {
                var extra = new List<string>();
                for (var i = 3; i < args.Count; i++)
                {
                    if (args[i].Type == DataType.String)
                    {
                        extra.Add(args[i].String);
                    }
                }

                _ = client.SetModeAsync(ArgString(args, 1), ArgString(args, 2), [.. extra]);
            }

            return DynValue.Nil;
        });

        irc["away"] = Callback(args =>
        {
            if (hostRef.FindClient(ArgString(args, 0)) is { } client)
            {
                var message = ArgString(args, 1);
                _ = client.SetAwayAsync(string.IsNullOrEmpty(message) ? null : message);
            }

            return DynValue.Nil;
        });

        irc["whois"] = Callback(args =>
        {
            if (hostRef.FindClient(ArgString(args, 0)) is { } client)
            {
                _ = client.WhoisAsync(ArgString(args, 1));
            }

            return DynValue.Nil;
        });

        irc["ctcp"] = Callback(args =>
        {
            if (hostRef.FindClient(ArgString(args, 0)) is { } client)
            {
                _ = client.SendCtcpAsync(ArgString(args, 1), ArgString(args, 2), args.Count > 3 ? ArgString(args, 3) : null);
            }

            return DynValue.Nil;
        });

        irc["quit"] = Callback(args =>
        {
            if (hostRef.FindClient(ArgString(args, 0)) is { } client)
            {
                _ = client.QuitAsync(args.Count > 1 ? ArgString(args, 1) : null);
            }

            return DynValue.Nil;
        });

        irc["disconnect"] = Callback(args =>
        {
            if (hostRef.FindClient(ArgString(args, 0)) is { } client)
            {
                _ = client.DisconnectAsync(args.Count > 1 ? ArgString(args, 1) : null);
            }

            return DynValue.Nil;
        });

        irc["reconnect"] = Callback(args =>
        {
            if (hostRef.FindClient(ArgString(args, 0)) is { } client)
            {
                _ = client.ReconnectAsync(args.Count > 1 ? ArgString(args, 1) : null);
            }

            return DynValue.Nil;
        });

        // ------------------------------------------------------------------
        // Introspection helpers.
        // ------------------------------------------------------------------

        irc["mynick"] = Callback(args =>
            DynValue.NewString(hostRef.FindClient(ArgString(args, 0))?.Nickname ?? string.Empty));

        irc["isConnected"] = Callback(args =>
            DynValue.NewBoolean(hostRef.FindClient(ArgString(args, 0))?.IsConnected ?? false));

        irc["systemInfo"] = Callback(_ => DynValue.NewTable(BuildSystemInfoTable(script)));

        irc["channels"] = Callback(args =>
        {
            var table = new Table(script);
            if (hostRef.FindClient(ArgString(args, 0)) is { } client)
            {
                foreach (var channel in client.State.JoinedChannels)
                {
                    table.Append(DynValue.NewString(channel.Name));
                }
            }

            return DynValue.NewTable(table);
        });

        // ------------------------------------------------------------------
        // Text formatting helpers (mIRC control codes).
        // ------------------------------------------------------------------

        irc["bold"] = Callback(args =>
            DynValue.NewString(CIrc.Core.Formatting.IrcFormatting.Bold(ArgString(args, 0))));

        irc["italic"] = Callback(args =>
            DynValue.NewString(CIrc.Core.Formatting.IrcFormatting.Italic(ArgString(args, 0))));

        irc["underline"] = Callback(args =>
            DynValue.NewString(CIrc.Core.Formatting.IrcFormatting.Underline(ArgString(args, 0))));

        irc["color"] = Callback(args =>
        {
            var fg = args.Count > 1 && args[1].Type == DataType.Number ? (int)args[1].Number : 0;
            int? bg = args.Count > 2 && args[2].Type == DataType.Number ? (int)args[2].Number : null;
            return DynValue.NewString(CIrc.Core.Formatting.IrcFormatting.Colored(ArgString(args, 0), fg, bg));
        });

        return irc;
    }

    private static string ArgString(CallbackArguments args, int index) =>
        index < args.Count && args[index].Type == DataType.String ? args[index].String : string.Empty;

    private static DynValue Callback(Func<CallbackArguments, DynValue> func) =>
        DynValue.NewCallback(new CallbackFunction((ScriptExecutionContext _, CallbackArguments args) => func(args)));

    private sealed class LoadedLuaScript(string id, string path, Script script)
    {
        public LoadedScript Meta { get; } = new()
        {
            Id = id,
            Path = path,
            Name = Path.GetFileNameWithoutExtension(path),
        };

        public Script Script { get; } = script;

        public List<ScriptHook> Hooks { get; } = [];

        public List<ScriptTimer> Timers { get; } = [];

        public List<ScriptCommand> Commands { get; } = [];
    }

    private sealed class ScriptHook
    {
        public required string EventName { get; init; }

        public required DynValue Function { get; init; }
    }

    private sealed class ScriptTimer
    {
        public required DynValue Function { get; init; }

        public TimeSpan Interval { get; init; }

        public DateTimeOffset NextRun { get; set; }
    }

    private sealed class ScriptCommand
    {
        public required string Name { get; init; }

        public required DynValue Function { get; init; }
    }
}
