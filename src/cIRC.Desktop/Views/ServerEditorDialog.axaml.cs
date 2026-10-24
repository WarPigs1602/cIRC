using Avalonia.Controls;
using Avalonia.Interactivity;
using CIrc.Core.Configuration;

namespace CIrc.Desktop.Views;

public partial class ServerEditorDialog : Window
{
    private readonly ServerConfiguration _server = null!;

    public ServerEditorDialog()
    {
        InitializeComponent();
    }

    public ServerEditorDialog(ServerConfiguration server) : this()
    {
        _server = server;
        DataContext = this;
    }

    public ServerConfiguration Server => _server;

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
