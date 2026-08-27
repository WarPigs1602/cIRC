using CIrc.Core.Client;
using CIrc.Core.Configuration;
using CIrc.Core.Localization;

namespace CIrc.Core.Scripting;

/// <summary>
/// An event handed to scripts. Handlers may cancel the event or rewrite the text.
/// </summary>
public sealed class ScriptEvent(string name)
{
    public string Name { get; } = name;

    public Dictionary<string, object?> Data { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Set by a script to suppress further processing (e.g. hide a message).</summary>
    public bool Cancelled { get; set; }

    /// <summary>Set by a script to replace the message text.</summary>
    public string? ReplacementText { get; set; }

    public ScriptEvent With(string key, object? value)
    {
        Data[key] = value;
        return this;
    }

    public string GetString(string key) => Data.TryGetValue(key, out var value) ? value?.ToString() ?? string.Empty : string.Empty;
}

/// <summary>Well known script event names.</summary>
public static class ScriptEvents
{
    public const string Message = "message";
    public const string Notice = "notice";
    public const string Action = "action";
    public const string Ctcp = "ctcp";
    public const string Join = "join";
    public const string Part = "part";
    public const string Quit = "quit";
    public const string Kick = "kick";
    public const string Nick = "nick";
    public const string Mode = "mode";
    public const string Topic = "topic";
    public const string Invite = "invite";
    public const string RawIn = "raw_in";
    public const string RawOut = "raw_out";
    public const string Connect = "connect";
    public const string Registered = "registered";
    public const string Disconnect = "disconnect";
    public const string CapabilityChange = "capabilities";
    public const string Sasl = "sasl";
    public const string Monitor = "monitor";
    public const string Input = "input";
    public const string Tick = "tick";
    public const string Unload = "unload";
}

/// <summary>Context passed to a script provided command.</summary>
public sealed class ScriptCommandContext
{
    public required string Command { get; init; }

    public required string Arguments { get; init; }

    public string? NetworkName { get; init; }

    public string? Target { get; init; }

    public IrcClient? Client { get; init; }
}

public delegate void ScriptCommandHandler(ScriptCommandContext context);

/// <summary>Metadata of a loaded script.</summary>
public sealed class LoadedScript
{
    public required string Id { get; init; }

    public required string Path { get; init; }

    public string Name { get; set; } = string.Empty;

    public string? Version { get; set; }

    public string? Author { get; set; }

    public string? Description { get; set; }

    public DateTimeOffset LoadedAt { get; } = DateTimeOffset.Now;

    public List<string> RegisteredCommands { get; } = [];

    public List<string> HookedEvents { get; } = [];

    public string? LastError { get; set; }
}

/// <summary>
/// Services the host (the client application) offers to scripts.
/// </summary>
public interface IScriptHost
{
    ILocalizer Localizer { get; }

    ClientConfiguration Configuration { get; }

    string DataDirectory { get; }

    string ScriptDirectory { get; }

    IReadOnlyList<IrcClient> Clients { get; }

    IrcClient? FindClient(string? networkName);

    /// <summary>Writes a line into the UI window of the given target.</summary>
    void Print(string? networkName, string? target, string text);

    Task SendRawAsync(string? networkName, string line);

    Task SendMessageAsync(string? networkName, string target, string text);

    Task SendActionAsync(string? networkName, string target, string text);

    Task JoinAsync(string? networkName, string channel, string? key = null);

    Task PartAsync(string? networkName, string channel, string? reason = null);

    void RegisterCommand(string scriptId, string name, string? description, ScriptCommandHandler handler);

    void UnregisterCommands(string scriptId);

    void Log(string message);

    /// <summary>Persistent key/value storage shared with the configuration file.</summary>
    string? GetSetting(string key);

    void SetSetting(string key, string? value);
}

/// <summary>
/// A scripting backend. Implemented by the Lua module and, in principle, by other languages.
/// </summary>
public interface IScriptEngine : IDisposable
{
    string Name { get; }

    IReadOnlyList<string> FileExtensions { get; }

    IReadOnlyList<LoadedScript> Scripts { get; }

    void Initialise(IScriptHost host);

    LoadedScript Load(string path);

    bool Unload(string idOrName);

    LoadedScript? Reload(string idOrName);

    /// <summary>Dispatches an event to all scripts. Returns true when a script cancelled it.</summary>
    bool Dispatch(ScriptEvent scriptEvent);

    /// <summary>Executes a script provided command. Returns false when the command is unknown.</summary>
    bool TryExecuteCommand(ScriptCommandContext context);

    /// <summary>Called regularly so engines can run timers.</summary>
    void Tick();
}
