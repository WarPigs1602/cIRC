using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CIrc.Core.Client;
using CIrc.Core.Configuration;
using CIrc.Core.Localization;
using CIrc.Core.Scripting;
using CIrc.Scripting.Lua;
using Xunit;

namespace CIrc.Core.Tests.Scripting;

public class LuaEngineTests
{
    [Fact]
    public void Event_Hook_Can_Cancel_Message()
    {
        var host = new FakeHost();
        var engine = new LuaEngine();
        engine.Initialise(host);

        var path = WriteScript("irc.On('message', function(e) if e.text == 'block' then e.cancelled = true end end)");
        engine.Load(path);

        Assert.True(engine.Dispatch(new ScriptEvent(ScriptEvents.Message).With("text", "block")));
        Assert.False(engine.Dispatch(new ScriptEvent(ScriptEvents.Message).With("text", "allowed")));
    }

    [Fact]
    public void Registered_Command_Invokes_Print()
    {
        var host = new FakeHost();
        var engine = new LuaEngine();
        engine.Initialise(host);

        var path = WriteScript("irc.RegisterCommand('hello', 'say hi', function(c) irc.print(c.network, c.target, 'hi ' .. c.arguments) end)");
        engine.Load(path);

        var executed = engine.TryExecuteCommand(new ScriptCommandContext { Command = "hello", Arguments = "bob" });

        Assert.True(executed);
        Assert.Contains("hi bob", host.Prints);
    }

    [Fact]
    public void Timer_Fires_On_Tick()
    {
        var host = new FakeHost();
        var engine = new LuaEngine();
        engine.Initialise(host);

        var path = WriteScript("irc.SetTimer(0, function() irc.print(nil, nil, 'tick') end)");
        engine.Load(path);
        engine.Tick();

        Assert.Contains("tick", host.Prints);
    }

    [Fact]
    public void Unload_Removes_Hooks()
    {
        var host = new FakeHost();
        var engine = new LuaEngine();
        engine.Initialise(host);

        var path = WriteScript("irc.On('message', function(e) e.cancelled = true end)");
        engine.Load(path);
        Assert.True(engine.Unload(Path.GetFileName(path)));

        Assert.False(engine.Dispatch(new ScriptEvent(ScriptEvents.Message).With("text", "x")));
    }

    private static string WriteScript(string code)
    {
        var file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".lua");
        File.WriteAllText(file, code);
        return file;
    }

    private sealed class FakeHost : IScriptHost
    {
        public List<string> Prints { get; } = [];

        public ILocalizer Localizer => new JsonLocalizer("en");

        public ClientConfiguration Configuration => new();

        public string DataDirectory => Path.GetTempPath();

        public string ScriptDirectory => Path.GetTempPath();

        public IReadOnlyList<IrcClient> Clients => [];

        public IrcClient? FindClient(string? networkName) => null;

        public void Print(string? networkName, string? target, string text) => Prints.Add(text);

        public Task SendRawAsync(string? networkName, string line) => Task.CompletedTask;

        public Task SendMessageAsync(string? networkName, string target, string text) => Task.CompletedTask;

        public Task SendActionAsync(string? networkName, string target, string text) => Task.CompletedTask;

        public Task JoinAsync(string? networkName, string channel, string? key = null) => Task.CompletedTask;

        public Task PartAsync(string? networkName, string channel, string? reason = null) => Task.CompletedTask;

        public void RegisterCommand(string scriptId, string name, string? description, ScriptCommandHandler handler)
        {
        }

        public void UnregisterCommands(string scriptId)
        {
        }

        public void Log(string message)
        {
        }

        public string? GetSetting(string key) => null;

        public void SetSetting(string key, string? value)
        {
        }
    }
}
