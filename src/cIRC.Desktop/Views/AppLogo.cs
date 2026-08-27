using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace CIrc.Desktop.Views;

/// <summary>
/// Single source of truth for the cIRC brand mark. The vector drawing is reused by the
/// welcome screen, the about dialog and the application/window icon.
/// </summary>
public static class AppLogo
{
    public static DrawingImage Image { get; } = Build();

    private static DrawingImage Build()
    {
        var gradient = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        };
        gradient.GradientStops.Add(new GradientStop(Color.Parse("#5B8DEF"), 0));
        gradient.GradientStops.Add(new GradientStop(Color.Parse("#9B5BEF"), 1));

        var tile = new GeometryDrawing
        {
            Brush = gradient,
            Geometry = new RectangleGeometry(new Rect(0, 0, 128, 128), 30, 30),
        };

        var bubble = new GeometryDrawing
        {
            Brush = Brushes.White,
            Geometry = PathGeometry.Parse(
                "M40,34 h48 a10,10 0 0 1 10,10 v28 a10,10 0 0 1 -10,10 h-26 l-16,14 v-14 h-6 " +
                "a10,10 0 0 1 -10,-10 v-28 a10,10 0 0 1 10,-10 z"),
        };

        var dot1 = new GeometryDrawing
        {
            Brush = gradient,
            Geometry = new EllipseGeometry(new Rect(49, 51, 10, 10)),
        };
        var dot2 = new GeometryDrawing
        {
            Brush = gradient,
            Geometry = new EllipseGeometry(new Rect(75, 51, 10, 10)),
        };

        var group = new DrawingGroup();
        group.Children.Add(tile);
        group.Children.Add(bubble);
        group.Children.Add(dot1);
        group.Children.Add(dot2);

        return new DrawingImage { Drawing = group };
    }

    /// <summary>Renders the logo to a window icon (used for the title bar and Windows taskbar).</summary>
    public static WindowIcon CreateWindowIcon(int size = 128)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext())
        {
            Image.Drawing!.Draw(context);
        }

        return new WindowIcon(bitmap);
    }
}
