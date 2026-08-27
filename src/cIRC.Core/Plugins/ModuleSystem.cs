using System.Reflection;
using System.Runtime.Loader;
using CIrc.Core.Client;
using CIrc.Core.Configuration;
using CIrc.Core.Localization;
using CIrc.Core.Scripting;

namespace CIrc.Core.Plugins;

/// <summary>
/// Services a module receives from the host application.
/// </summary>
public interface IModuleContext
{
    ILocalizer Localizer { get; }

    ClientConfiguration Configuration { get; }

    string DataDirectory { get; }

    IReadOnlyList<IrcClient> Clients { get; }

    /// <summary>Registers a scripting backend such as Lua.</summary>
    void RegisterScriptEngine(IScriptEngine engine);

    /// <summary>Registers a client command handled by the module.</summary>
    void RegisterCommand(string name, string? description, Func<ScriptCommandContext, bool> handler);

    void Print(string? networkName, string? target, string text);

    void Log(string message);

    /// <summary>Subscribes to all client events of every network, current and future.</summary>
    void SubscribeToClients(Action<IrcClient> subscriber);
}

/// <summary>
/// A pluggable feature module. Modules live in their own assembly and are discovered at start up.
/// </summary>
public interface IClientModule
{
    string Name { get; }

    string Version { get; }

    string? Author { get; }

    string? Description { get; }

    void Initialise(IModuleContext context);

    void Shutdown();
}

/// <summary>
/// Base class that provides no-op implementations.
/// </summary>
public abstract class ClientModuleBase : IClientModule
{
    public abstract string Name { get; }

    public virtual string Version => "1.0";

    public virtual string? Author => null;

    public virtual string? Description => null;

    protected IModuleContext? Context { get; private set; }

    public virtual void Initialise(IModuleContext context) => Context = context;

    public virtual void Shutdown()
    {
    }
}

public sealed class LoadedModule
{
    public required IClientModule Module { get; init; }

    public required string AssemblyPath { get; init; }

    public bool IsBuiltIn { get; init; }

    public string? Error { get; set; }
}

/// <summary>
/// Discovers and instantiates modules from assemblies in the plugin directory.
/// </summary>
public sealed class ModuleLoader(IModuleContext context)
{
    private readonly List<LoadedModule> _modules = [];

    public IReadOnlyList<LoadedModule> Modules => _modules;

    public event EventHandler<string>? Diagnostic;

    /// <summary>Registers and initialises a module that is compiled into the application.</summary>
    public LoadedModule AddBuiltIn(IClientModule module)
    {
        var loaded = new LoadedModule
        {
            Module = module,
            AssemblyPath = module.GetType().Assembly.Location,
            IsBuiltIn = true,
        };

        try
        {
            module.Initialise(context);
        }
        catch (Exception ex)
        {
            loaded.Error = ex.Message;
            Diagnostic?.Invoke(this, $"Module {module.Name} failed to initialise: {ex.Message}");
        }

        _modules.Add(loaded);
        return loaded;
    }

    /// <summary>Loads every module assembly found in the given directory.</summary>
    public void LoadFromDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(directory, "*.dll", SearchOption.TopDirectoryOnly))
        {
            LoadAssembly(file);
        }
    }

    public void LoadAssembly(string path)
    {
        try
        {
            var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(path));
            var types = assembly.GetTypes()
                .Where(t => typeof(IClientModule).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false });

            foreach (var type in types)
            {
                if (Activator.CreateInstance(type) is not IClientModule module)
                {
                    continue;
                }

                var loaded = new LoadedModule { Module = module, AssemblyPath = path };
                try
                {
                    module.Initialise(context);
                    Diagnostic?.Invoke(this, $"Module {module.Name} {module.Version} loaded.");
                }
                catch (Exception ex)
                {
                    loaded.Error = ex.Message;
                    Diagnostic?.Invoke(this, $"Module {module.Name} failed to initialise: {ex.Message}");
                }

                _modules.Add(loaded);
            }
        }
        catch (Exception ex) when (ex is BadImageFormatException or FileLoadException or ReflectionTypeLoadException)
        {
            Diagnostic?.Invoke(this, $"{Path.GetFileName(path)} is not a valid module: {ex.Message}");
        }
        catch (Exception ex)
        {
            Diagnostic?.Invoke(this, $"Could not load {Path.GetFileName(path)}: {ex.Message}");
        }
    }

    public void ShutdownAll()
    {
        foreach (var module in _modules)
        {
            try
            {
                module.Module.Shutdown();
            }
            catch (Exception ex)
            {
                Diagnostic?.Invoke(this, $"Module {module.Module.Name} failed to shut down: {ex.Message}");
            }
        }

        _modules.Clear();
    }
}
