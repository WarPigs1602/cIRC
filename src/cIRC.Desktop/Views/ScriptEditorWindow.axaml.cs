using Avalonia.Controls;
using Avalonia.Interactivity;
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
        var dialog = new OpenFileDialog();
        dialog.Filters.Add(new FileDialogFilter { Name = "Lua Scripts", Extensions = { "lua" } });
        dialog.Filters.Add(new FileDialogFilter { Name = "All Files", Extensions = { "*" } });
        var result = await dialog.ShowAsync(this);
        if (result is { Length: > 0 } files)
        {
            _vm.OpenFile(files[0]);
            EditorTextBox.Text = _vm.Content;
        }
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        _vm.Content = EditorTextBox.Text;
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
        _vm.Content = EditorTextBox.Text;
        await SaveAs();
    }

    private async Task SaveAs()
    {
        var dialog = new SaveFileDialog();
        dialog.Filters.Add(new FileDialogFilter { Name = "Lua Scripts", Extensions = { "lua" } });
        dialog.DefaultExtension = "lua";
        var result = await dialog.ShowAsync(this);
        if (result is not null)
        {
            _vm.FilePath = result;
            _vm.Save();
        }
    }

    private void OnRunClick(object? sender, RoutedEventArgs e)
    {
        _vm.Content = EditorTextBox.Text;
        _vm.Run();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}
