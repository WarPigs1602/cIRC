using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace CIrc.Desktop.Views;

/// <summary>
/// A small modal notice/prompt used for confirmations such as the language restart request.
/// </summary>
public sealed class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message, string acceptText, string cancelText)
    {
        Title = title;
        Width = 440;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#1e1e1e"));

        var messageText = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(20, 20, 20, 12),
        };

        var accept = new Button
        {
            Content = acceptText,
            MinWidth = 100,
            Margin = new Thickness(8, 0, 0, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        accept.Click += (_, _) => Close(true);

        var cancel = new Button
        {
            Content = cancelText,
            MinWidth = 100,
            Margin = new Thickness(8, 0, 0, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        cancel.Click += (_, _) => Close(false);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(20, 0, 20, 20),
            Children = { cancel, accept },
        };

        Content = new StackPanel
        {
            Children = { messageText, buttons },
        };
    }
}
