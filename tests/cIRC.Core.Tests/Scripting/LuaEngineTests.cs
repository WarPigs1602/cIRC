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

    [Fact]
    public void All_Sample_Scripts_Load_And_Register_Commands()
    {
        var samples = FindSamplesDirectory();
        Assert.True(Directory.Exists(samples), "samples directory should exist");

        var host = new FakeHost();
        var engine = new LuaEngine();
        engine.Initialise(host);

        foreach (var file in Directory.EnumerateFiles(samples, "*.lua"))
        {
            var script = engine.Load(file);
            Assert.False(string.IsNullOrEmpty(script.Name), $"script {Path.GetFileName(file)} should have a name");
        }

        // Different scripts registered distinct commands; at least the sample set is present.
        var names = host.RegisteredCommands.ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("hello", names);
        Assert.Contains("kick", names);
        Assert.Contains("note", names);
    }

    [Fact]
    public void New_Api_Functions_Are_Callable()
    {
        var host = new FakeHost();
        var engine = new LuaEngine();
        engine.Initialise(host);

        // Each call must resolve a client (FakeHost returns null) without throwing.
        var code = string.Join("\n", new[]
        {
            "irc.sendNotice(nil, 'a', 'b')",
            "irc.nick(nil, 'neo')",
            "irc.topic(nil, '#c', 't')",
            "irc.kick(nil, '#c', 'bob', 'bye')",
            "irc.invite(nil, 'bob', '#c')",
            "irc.mode(nil, '#c', '+b', '*!*@*')",
            "irc.away(nil, 'brb')",
            "irc.whois(nil, 'bob')",
            "irc.ctcp(nil, 'bob', 'PING', '1')",
            "irc.quit(nil, 'bye')",
            "irc.disconnect(nil, 'bye')",
            "irc.reconnect(nil, 'bye')",
            "local n = irc.mynick(nil)",
            "local c = irc.isConnected(nil)",
            "local t = irc.channels(nil)",
            "local b = irc.bold('x')",
            "local i = irc.italic('x')",
            "local u = irc.underline('x')",
            "local col = irc.color('x', 4, 2)",
            "irc.print(nil, nil, tostring(#t) .. b .. i .. u .. col)",
        });

        var file = WriteScript(code);
        var script = engine.Load(file);
        Assert.False(string.IsNullOrEmpty(script.Name));
    }

    private static string FindSamplesDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "samples");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return Path.Combine(AppContext.BaseDirectory, "samples");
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

        public List<string> RegisteredCommands { get; } = [];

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
            RegisteredCommands.Add(name);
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
