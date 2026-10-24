using System.Diagnostics;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CIrc.Core.Client;
using CIrc.Core.Configuration;
using CIrc.Core.Localization;
using CIrc.Core.Scripting;
using CIrc.Desktop.ViewModels;

namespace CIrc.Desktop.Views;

public partial class ScriptEditorWindow : Window
{
    private ScriptEditorViewModel Vm => (ScriptEditorViewModel)DataContext!;

    public ScriptEditorWindow() => Initialize();

    public ScriptEditorWindow(IrcHub hub)
    {
        Initialize();
        DataContext = new ScriptEditorViewModel(hub);
    }

    private void Initialize()
    {
        InitializeComponent();
        EditorTextBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.CaretIndexProperty)
            {
                OnEditorCaretChanged();
            }
        };
        EditorTextBox.Focus();
        CaretText.Text = JsonLocalizer.Instance.Format("scriptEditor.caret", 1, 1);
    }

    // ----- File menu -----------------------------------------------------------

    private void OnNewClick(object? sender, RoutedEventArgs e)
    {
        if (Vm.HasUnsavedChanges)
        {
            Vm.Output = "Discarded unsaved changes.";
        }

        Vm.NewFile();
        EditorTextBox.Text = "";
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = JsonLocalizer.Instance.Get("scriptEditor.openTitle"),
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Lua Scripts") { Patterns = ["*.lua"] },
                FilePickerFileTypes.All
            ]
        });
        if (files is { Count: > 0 } picked && picked[0].Path is { } path)
        {
            Vm.OpenFile(path.LocalPath);
            EditorTextBox.Text = Vm.Content;
        }
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        Vm.Content = EditorTextBox.Text!;
        if (string.IsNullOrEmpty(Vm.FilePath))
        {
            await SaveAs();
        }
        else
        {
            Vm.Save();
        }
    }

    private async void OnSaveAsClick(object? sender, RoutedEventArgs e) => await SaveAs();

    private async Task SaveAs()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = JsonLocalizer.Instance.Get("scriptEditor.saveTitle"),
            DefaultExtension = "lua",
            FileTypeChoices =
            [
                new FilePickerFileType("Lua Scripts") { Patterns = ["*.lua"] },
                FilePickerFileTypes.All
            ]
        });
        if (file is { Path: { } path })
        {
            Vm.FilePath = path.LocalPath;
            Vm.Save();
        }
    }

    private void OnRunClick(object? sender, RoutedEventArgs e)
    {
        Vm.Content = EditorTextBox.Text!;
        Vm.Run();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    // ----- Edit menu -----------------------------------------------------------

    private void OnUndoClick(object? sender, RoutedEventArgs e) => EditorTextBox.Undo();
    private void OnRedoClick(object? sender, RoutedEventArgs e) => EditorTextBox.Redo();
    private void OnCutClick(object? sender, RoutedEventArgs e) => EditorTextBox.Cut();
    private void OnCopyClick(object? sender, RoutedEventArgs e) => EditorTextBox.Copy();
    private void OnPasteClick(object? sender, RoutedEventArgs e) => EditorTextBox.Paste();
    private void OnSelectAllClick(object? sender, RoutedEventArgs e) => EditorTextBox.SelectAll();

    // ----- Insert menu ---------------------------------------------------------

    private void OnInsertEventClick(object? sender, RoutedEventArgs e) => InsertSnippet(
        "irc.On(\"message\", function(e)\n    -- e.network, e.target, e.nick, e.text\n    \nend)\n");

    private void OnInsertCommandClick(object? sender, RoutedEventArgs e) => InsertSnippet(
        "irc.RegisterCommand(\"name\", \"description\", function(c)\n    -- c.network, c.target, c.arguments\n    \nend)\n");

    private void OnInsertTimerClick(object? sender, RoutedEventArgs e) => InsertSnippet(
        "irc.SetTimer(60, function()\n    \nend)\n");

    private void OnInsertSendMessageClick(object? sender, RoutedEventArgs e) =>
        InsertSnippet("irc.sendMessage(e.network, e.target, \"text\")");

    private void OnInsertPrintClick(object? sender, RoutedEventArgs e) => InsertSnippet(
        "irc.print(e.network, e.target, \"text\")\nirc.log(\"text\")\n");

    private void OnInsertFormatClick(object? sender, RoutedEventArgs e) =>
        InsertSnippet("irc.color(\"text\", 4)");

    private void OnInsertTemplateClick(object? sender, RoutedEventArgs e) => InsertSnippet(
        "_NAME = \"myscript\"\n_VERSION = \"1.0\"\n_AUTHOR = \"you\"\n_DESCRIPTION = \"My first script.\"\n\n" +
        "irc.On(\"message\", function(e)\n    if e.text == \"ping\" then\n        irc.sendMessage(e.network, e.target, \"pong\")\n    end\nend)\n\n" +
        "irc.RegisterCommand(\"hello\", \"Greet someone\", function(c)\n    irc.sendMessage(c.network, c.target, \"Hello, \" .. (c.arguments ~= \"\" and c.arguments or \"world\") .. \"!\")\nend)\n");

    private void InsertSnippet(string snippet)
    {
        var caret = EditorTextBox.CaretIndex;
        var text = EditorTextBox.Text ?? "";
        EditorTextBox.Text = text[..caret] + snippet + text[caret..];
        EditorTextBox.CaretIndex = caret + snippet.Length;
        Vm.MarkChanged();
        EditorTextBox.Focus();
    }

    // ----- Scripts menu --------------------------------------------------------

    private void OnRefreshClick(object? sender, RoutedEventArgs e) => Vm.RefreshLoaded();

    private async void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        var dir = Vm.ScriptDirectory;
        if (Directory.Exists(dir))
        {
            Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
        }
        else
        {
            Vm.Output = $"Script directory not found: {dir}";
        }
    }

    private void OnScriptButtonClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: LoadedScript script } button)
        {
            return;
        }

        Vm.SelectedLoadedScript = script;
        switch (button.Tag?.ToString())
        {
            case "edit":
                Vm.OpenLoaded(script);
                EditorTextBox.Text = Vm.Content;
                break;
            case "reload":
                Vm.ReloadSelected();
                break;
            case "unload":
                Vm.UnloadSelected();
                break;
        }
    }

    // ----- Help menu -----------------------------------------------------------

    private void OnDocsClick(object? sender, RoutedEventArgs e)
    {
        var path = FindDocument("docs", "SCRIPTING.md") ?? FindDocument("", "README.md");
        if (path is not null)
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        else
        {
            Vm.Output = "Documentation not found in this build.";
        }
    }

    private void OnAboutClick(object? sender, RoutedEventArgs e) =>
        Vm.Output = $"cIRC {GetType().Assembly.GetName().Version} — Lua scripting enabled.";

    // ----- Caret / status ------------------------------------------------------

    private void OnEditorCaretChanged()
    {
        var text = EditorTextBox.Text ?? "";
        var caret = EditorTextBox.CaretIndex;
        var line = 1;
        var col = 1;
        for (var i = 0; i < caret && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                col = 1;
            }
            else
            {
                col++;
            }
        }

        CaretText.Text = JsonLocalizer.Instance.Format("scriptEditor.caret", line, col);
    }

    private static string? FindDocument(string relativeDir, string fileName)
    {
        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 6; i++)
        {
            var candidate = Path.Combine(dir, relativeDir, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = Path.GetDirectoryName(dir)!;
            if (string.IsNullOrEmpty(dir))
            {
                break;
            }
        }

        return null;
    }

    // ----- Aliases tab ----------------------------------------------------------

    private void OnAddAliasClick(object? sender, RoutedEventArgs e) =>
        Vm.Aliases.Add(new AliasDefinition { Name = "", Command = "", Description = "" });

    private void OnRemoveAliasClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: AliasDefinition alias })
        {
            Vm.Aliases.Remove(alias);
        }
    }

    private void OnSaveAliasesClick(object? sender, RoutedEventArgs e) => Vm.SaveAliases();
}
