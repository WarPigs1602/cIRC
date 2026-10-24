using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace CIrc.Desktop.Views;

    /// <summary>
    /// Single source of truth for the cIRC brand mark. The vector drawing is reused by the
    /// welcome screen, the about dialog and the application/window icon.
    ///
    /// The mark is a stylised "#" – the universal IRC channel prefix – rendered as four
    /// rounded bars on the brand gradient tile. It reads as a distinct product emblem rather
    /// than a generic chat/speech-bubble, which collides with many other messengers.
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
                Geometry = new RectangleGeometry(new Rect(0, 0, 128, 128), 28, 28),
            };

            var hash = new GeometryGroup();
            hash.Children.Add(new RectangleGeometry(new Rect(40, 33, 12, 62), 6, 6));
            hash.Children.Add(new RectangleGeometry(new Rect(76, 33, 12, 62), 6, 6));
            hash.Children.Add(new RectangleGeometry(new Rect(33, 47, 62, 12), 6, 6));
            hash.Children.Add(new RectangleGeometry(new Rect(33, 69, 62, 12), 6, 6));

            var mark = new GeometryDrawing
            {
                Brush = Brushes.White,
                Geometry = hash,
            };

            var group = new DrawingGroup();
            group.Children.Add(tile);
            group.Children.Add(mark);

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
