using System.Collections.ObjectModel;
using System.IO;
using CIrc.Core.Client;
using CIrc.Core.Configuration;
using CIrc.Core.Localization;
using CIrc.Core.Scripting;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CIrc.Desktop.ViewModels;

public sealed partial class ScriptEditorViewModel : ObservableObject
{
    private readonly IrcHub _hub;

    public ScriptEditorViewModel(IrcHub hub)
    {
        _hub = hub;
        RefreshLoaded();
        LoadAliases();
    }

    [ObservableProperty]
    private string _content = "";

    [ObservableProperty]
    private string _output = "";

    [ObservableProperty]
    private string? _filePath;

    [ObservableProperty]
    private string _status = "";

    [ObservableProperty]
    private ObservableCollection<LoadedScript> _loadedScripts = new();

    [ObservableProperty]
    private ObservableCollection<AliasDefinition> _aliases = new();

    [ObservableProperty]
    private LoadedScript? _selectedLoadedScript;

    public bool ScriptingEnabled => _hub.Configuration.Scripting.Enabled;

    public bool HasUnsavedChanges { get; private set; }

    public void NewFile()
    {
        Content = "";
        FilePath = null;
        Output = "";
        Status = "New file.";
        HasUnsavedChanges = false;
    }

    public void OpenFile(string path)
    {
        try
        {
            Content = File.ReadAllText(path);
            FilePath = path;
            Output = JsonLocalizer.Instance.Format("scripts.fileLoaded", path);
            Status = Path.GetFileName(path);
            HasUnsavedChanges = false;
        }
        catch (Exception ex)
        {
            Output = JsonLocalizer.Instance.Format("scripts.fileError", ex.Message);
        }
    }

    public void Save()
    {
        if (string.IsNullOrEmpty(FilePath))
        {
            return;
        }

        try
        {
            File.WriteAllText(FilePath, Content);
            Output = JsonLocalizer.Instance.Format("scripts.fileSaved", FilePath);
            Status = Path.GetFileName(FilePath);
            HasUnsavedChanges = false;
        }
        catch (Exception ex)
        {
            Output = JsonLocalizer.Instance.Format("scripts.fileError", ex.Message);
        }
    }

    /// <summary>Loads (or reloads) the current file into the running client.</summary>
    public void Run()
    {
        if (string.IsNullOrEmpty(FilePath))
        {
            Output = "Save the script first (File ▶ Save As) before loading it into the client.";
            return;
        }

        if (!ScriptingEnabled)
        {
            Output = "Scripting is disabled in the configuration.";
            return;
        }

        var loaded = _hub.LoadScript(FilePath);
        if (loaded is not null && !string.IsNullOrEmpty(loaded.Path))
        {
            if (!_hub.Configuration.Scripting.AutoLoad.Contains(loaded.Path, StringComparer.OrdinalIgnoreCase))
            {
                _hub.Configuration.Scripting.AutoLoad.Add(loaded.Path);
                _hub.ConfigManager.Save();
            }
        }

        RefreshLoaded();
        Output = loaded is null
            ? $"Failed to load '{Path.GetFileName(FilePath)}'. See the diagnostic log."
            : $"Loaded '{loaded.Name}'" + (loaded.Version is { } v ? $" v{v}" : string.Empty) +
              $" — {loaded.RegisteredCommands.Count} command(s), {loaded.HookedEvents.Count} hook(s).";
    }

    public void OpenLoaded(LoadedScript script)
    {
        if (script.Path is { } path && File.Exists(path))
        {
            OpenFile(path);
        }
        else
        {
            Output = $"Source for '{script.Name}' is not available ({script.Path}).";
        }
    }

    public void UnloadSelected()
    {
        if (SelectedLoadedScript is null)
        {
            return;
        }

        var name = SelectedLoadedScript.Name;
        var path = SelectedLoadedScript.Path;
        var ok = _hub.UnloadScript(SelectedLoadedScript.Id);
        if (ok && !string.IsNullOrEmpty(path))
        {
            var baseName = Path.GetFileName(path);
            _hub.Configuration.Scripting.AutoLoad.RemoveAll(p =>
                p.Equals(path, StringComparison.OrdinalIgnoreCase) ||
                (!Path.IsPathRooted(p) && Path.GetFileName(p).Equals(baseName, StringComparison.OrdinalIgnoreCase)));
            _hub.ConfigManager.Save();
        }

        RefreshLoaded();
        Output = ok ? $"Unloaded '{name}'." : $"Could not unload '{name}'.";
        HasUnsavedChanges = false;
    }

    public void ReloadSelected()
    {
        if (SelectedLoadedScript is null)
        {
            return;
        }

        var reloaded = _hub.ReloadScript(SelectedLoadedScript.Id);
        RefreshLoaded();
        Output = reloaded is null
            ? $"Reload of '{SelectedLoadedScript.Name}' failed. See the diagnostic log."
            : $"Reloaded '{reloaded.Name}'.";
    }

    public void RefreshLoaded()
    {
        LoadedScripts = new ObservableCollection<LoadedScript>(_hub.LoadedScripts);
        SelectedLoadedScript = null;
        OnPropertyChanged(nameof(ScriptingEnabled));
    }

    public void MarkChanged() => HasUnsavedChanges = true;

    public string ScriptDirectory => _hub.ScriptDirectory;

    public void LoadAliases()
    {
        Aliases = new ObservableCollection<AliasDefinition>(
            _hub.Configuration.Aliases.Select(static a =>
                new AliasDefinition { Name = a.Name, Command = a.Command, Description = a.Description }));
    }

    public void SaveAliases()
    {
        _hub.Configuration.Aliases.Clear();
        foreach (var alias in Aliases)
        {
            if (string.IsNullOrWhiteSpace(alias.Name))
            {
                continue;
            }

            _hub.Configuration.Aliases.Add(new AliasDefinition
            {
                Name = alias.Name.Trim(),
                Command = alias.Command,
                Description = alias.Description,
            });
        }

        _hub.ConfigManager.Save();
        Output = $"Saved {_hub.Configuration.Aliases.Count} alias(es).";
    }
}
