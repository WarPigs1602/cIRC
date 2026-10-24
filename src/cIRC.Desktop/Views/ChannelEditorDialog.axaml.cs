using Avalonia.Controls;
using Avalonia.Interactivity;
using CIrc.Core.Configuration;

namespace CIrc.Desktop.Views;

public partial class ChannelEditorDialog : Window
{
    private readonly ChannelConfiguration _channel = null!;

    public ChannelEditorDialog()
    {
        InitializeComponent();
    }

    public ChannelEditorDialog(ChannelConfiguration channel) : this()
    {
        _channel = channel;
        DataContext = this;
    }

    public ChannelConfiguration Channel => _channel;

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
