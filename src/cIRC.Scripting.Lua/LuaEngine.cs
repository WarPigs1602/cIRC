using System.Collections.Concurrent;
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
            DynValue.NewString(hostRef.GetSetting(ArgString(args, 0)) ?? string.Empty));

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
