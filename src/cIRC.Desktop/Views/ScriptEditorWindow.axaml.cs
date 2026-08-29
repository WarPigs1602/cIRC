using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CIrc.Desktop.ViewModels;

namespace CIrc.Desktop.Views;

public partial class ScriptEditorWindow : Window
{
    private readonly ScriptEditorViewModel _vm;

    public ScriptEditorWindow()
    {
        InitializeComponent();
        _vm = new ScriptEditorViewModel();
        DataContext = _vm;
    }

    private void OnNewClick(object? sender, RoutedEventArgs e)
    {
        if (_vm.HasUnsavedChanges)
        {
            // TODO: Show save confirmation dialog
        }
        _vm.NewFile();
        EditorTextBox.Text = "";
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Lua Script",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Lua Scripts") { Patterns = ["*.lua"] },
                FilePickerFileTypes.All
            ]
        });
        if (files is { Count: > 0 } picked && picked[0].Path is { } path)
        {
            _vm.OpenFile(path.LocalPath);
            EditorTextBox.Text = _vm.Content;
        }
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        _vm.Content = EditorTextBox.Text!;
        if (string.IsNullOrEmpty(_vm.FilePath))
        {
            await SaveAs();
        }
        else
        {
            _vm.Save();
        }
    }

    private async void OnSaveAsClick(object? sender, RoutedEventArgs e)
    {
        _vm.Content = EditorTextBox.Text!;
        await SaveAs();
    }

    private async Task SaveAs()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Lua Script",
            DefaultExtension = "lua",
            FileTypeChoices =
            [
                new FilePickerFileType("Lua Scripts") { Patterns = ["*.lua"] },
                FilePickerFileTypes.All
            ]
        });
        if (file is { Path: { } path })
        {
            _vm.FilePath = path.LocalPath;
            _vm.Save();
        }
    }

    private void OnRunClick(object? sender, RoutedEventArgs e)
    {
        _vm.Content = EditorTextBox.Text!;
        _vm.Run();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}
