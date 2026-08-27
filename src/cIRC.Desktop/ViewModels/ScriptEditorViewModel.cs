using System.IO;
using CIrc.Core.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CIrc.Desktop.ViewModels;

public sealed partial class ScriptEditorViewModel : ObservableObject
{
    [ObservableProperty]
    private string _content = "";

    [ObservableProperty]
    private string _output = "";

    [ObservableProperty]
    private string? _filePath;

    public bool HasUnsavedChanges { get; private set; }

    public void NewFile()
    {
        Content = "";
        FilePath = null;
        Output = "";
        HasUnsavedChanges = false;
    }

    public void OpenFile(string path)
    {
        try
        {
            Content = File.ReadAllText(path);
            FilePath = path;
            Output = JsonLocalizer.Instance.Format("scripts.fileLoaded", path);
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
            HasUnsavedChanges = false;
        }
        catch (Exception ex)
        {
            Output = JsonLocalizer.Instance.Format("scripts.fileError", ex.Message);
        }
    }

    public void Run()
    {
        Output = JsonLocalizer.Instance.Get("scripts.runInfo");
    }
}
