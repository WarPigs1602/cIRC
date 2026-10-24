using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using CIrc.Core.Formatting;

namespace CIrc.Desktop.Views;

public sealed class ColorPalette : Control
{
    public static readonly StyledProperty<int?> SelectedColorProperty =
        AvaloniaProperty.Register<ColorPalette, int?>(nameof(SelectedColor));

    public int? SelectedColor
    {
        get => GetValue(SelectedColorProperty);
        set => SetValue(SelectedColorProperty, value);
    }

    public event EventHandler<int>? ColorSelected;

    static ColorPalette()
    {
        AffectsRender<ColorPalette>(SelectedColorProperty);
        CursorProperty.OverrideDefaultValue(typeof(ColorPalette), new Cursor(StandardCursorType.Hand));
    }

    private const int StandardColorsCount = 16;
    private const int StandardColorsPerRow = 8;
    private const int ExtendedColorsPerRow = 12;
    private static readonly double SwatchSize = 10;
    private static readonly double SwatchPadding = 1;

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var palette = IrcFormatting.Palette;

        for (var i = 0; i < palette.Length; i++)
        {
            int row, col, colorsPerRow;
            if (i < StandardColorsCount)
            {
                colorsPerRow = StandardColorsPerRow;
                row = i / colorsPerRow;
                col = i % colorsPerRow;
            }
            else
            {
                colorsPerRow = ExtendedColorsPerRow;
                var extIndex = i - StandardColorsCount;
                var extRow = extIndex / colorsPerRow;
                row = 2 + extRow;
                col = extIndex % colorsPerRow;
            }

            var x = col * (SwatchSize + SwatchPadding);
            var y = row * (SwatchSize + SwatchPadding);

            var color = Color.Parse("#" + palette[i]);
            var brush = new SolidColorBrush(color);
            context.FillRectangle(brush, new Rect(x, y, SwatchSize, SwatchSize));

            if (SelectedColor == i)
            {
                context.DrawRectangle(new Pen(Brushes.White, 2), new Rect(x, y, SwatchSize, SwatchSize));
            }
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var extColors = IrcFormatting.Palette.Length - StandardColorsCount;
        var extRows = (int)Math.Ceiling(extColors / (double)ExtendedColorsPerRow);
        var totalRows = 2 + extRows;
        var maxWidth = Math.Max(StandardColorsPerRow, ExtendedColorsPerRow) * (SwatchSize + SwatchPadding);
        return new Size(maxWidth, totalRows * (SwatchSize + SwatchPadding));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetPosition(this);

        var row = (int)(point.Y / (SwatchSize + SwatchPadding));
        var col = (int)(point.X / (SwatchSize + SwatchPadding));

        int index;
        if (row < 2)
        {
            index = row * StandardColorsPerRow + col;
        }
        else
        {
            var extRow = row - 2;
            index = StandardColorsCount + extRow * ExtendedColorsPerRow + col;
        }

        if (index >= 0 && index < IrcFormatting.Palette.Length)
        {
            SelectedColor = index;
            ColorSelected?.Invoke(this, index);
        }
    }
}
