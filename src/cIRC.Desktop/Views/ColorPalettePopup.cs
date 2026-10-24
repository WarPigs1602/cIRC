using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using CIrc.Core.Formatting;

namespace CIrc.Desktop.Views;

public sealed class ColorPalettePopup : Window
{
    public event EventHandler<int>? ColorSelected;

    public ColorPalettePopup(Control placementTarget)
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        SystemDecorations = SystemDecorations.None;
        Topmost = true;
        Background = new SolidColorBrush(Color.Parse("#1e1e24"));
        Padding = new Thickness(2);
        Title = "";
        Deactivated += (_, _) => Close();

        var palette = new ColorPalette { Margin = new Thickness(1) };
        palette.ColorSelected += (_, index) => ColorSelected?.Invoke(this, index);

        Content = palette;

        if (placementTarget.GetVisualRoot() is Window parent)
        {
            Owner = parent;
            var inputScreenPos = placementTarget.PointToScreen(new Point(0, 0));
            var paletteHeight = 99.0;
            var yPos = inputScreenPos.Y - paletteHeight - 8;
            Position = new PixelPoint((int)inputScreenPos.X, (int)yPos);
        }
    }
}
