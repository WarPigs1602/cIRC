using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Styling;
using CIrc.Core.Configuration;
using CIrc.Core.Formatting;
using CIrc.Core.Text;

namespace CIrc.Desktop.Views;

/// <summary>
/// A <see cref="SelectableTextBlock"/> that renders IRC in-band formatting (colours, bold, italics, ...)
/// by translating the mIRC control codes into styled runs. Being selectable, the formatted text can be
/// freely selected and copied, and the control codes stay intact when the source text changes.
/// </summary>
public sealed class IrcTextBlock : SelectableTextBlock
{
    public static readonly StyledProperty<string?> SourceTextProperty =
        AvaloniaProperty.Register<IrcTextBlock, string?>(nameof(SourceText));

    public string? SourceText
    {
        get => GetValue(SourceTextProperty);
        set => SetValue(SourceTextProperty, value);
    }

    static IrcTextBlock()
    {
        SourceTextProperty.Changed.AddClassHandler<IrcTextBlock>((x, _) => x.RenderText());
        TextWrappingProperty.OverrideDefaultValue(typeof(IrcTextBlock), TextWrapping.Wrap);
    }

    private void RenderText()
    {
        Inlines!.Clear();
        RenderSegments(Inlines, SourceText);
    }

    /// <summary>
    /// Appends the formatted runs for <paramref name="text"/> to the given inline collection. Control
    /// codes are consumed and translated into visual attributes, so the rendered output is the plain
    /// text while the original codes are preserved in the source. Emoji are routed to the dedicated
    /// emoji font so they keep their colour presentation.
    /// </summary>
    public static void RenderSegments(InlineCollection inlines, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        foreach (var segment in IrcFormatting.Parse(text))
        {
            if (string.IsNullOrEmpty(segment.Text))
            {
                continue;
            }

            AppendStyledText(inlines, segment, segment.Text);
        }
    }

    /// <summary>Builds a <see cref="Run"/> for <paramref name="text"/> carrying the segment's styling.</summary>
    public static Run CreateStyledRun(IrcTextSegment segment, string text)
    {
        var run = new Run { Text = text };
        ApplyStyle(run, segment);
        return run;
    }

    /// <summary>
    /// Appends <paramref name="text"/> as one or more styled runs, splitting it into text and emoji
    /// runs so the configured emoji font can be applied where needed.
    /// </summary>
    public static void AppendStyledText(InlineCollection inlines, IrcTextSegment segment, string text)
    {
        AppendStyledText(inlines, segment, text, App.Configuration?.Appearance);
    }

    /// <summary>
    /// Like <see cref="AppendStyledText(InlineCollection, IrcTextSegment, string)"/> but with an
    /// explicit appearance configuration (used by callers that already resolved it).
    /// </summary>
    public static void AppendStyledText(
        InlineCollection inlines, IrcTextSegment segment, string text, AppearanceConfiguration? appearance)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var useEmojiFont =
            appearance is not null && appearance.UseSeparateEmojiFont &&
            !string.IsNullOrWhiteSpace(appearance.EmojiFontFamily);

        foreach (var run in EmojiSupport.SplitRuns(text))
        {
            var styled = new Run { Text = run.Text };
            ApplyStyle(styled, segment);

            if (run.Kind == TextRunKind.Emoji && useEmojiFont)
            {
                styled.FontFamily = new FontFamily(appearance!.EmojiFontFamily);
                if (appearance.EmojiScale is > 0 and not 1)
                {
                    styled.FontSize = appearance.FontSize * appearance.EmojiScale;
                }
            }

            inlines.Add(styled);
        }
    }

    /// <summary>The foreground brush implied by the segment, or <c>null</c> when unspecified.</summary>
    public static IBrush? GetForegroundBrush(IrcTextSegment segment)
    {
        var foreground = segment.ForegroundHex ??
                         (segment.Foreground.HasValue ? IrcFormatting.ColorToHex(segment.Foreground.Value) : null);
        return foreground is null ? null : new SolidColorBrush(Color.Parse("#" + foreground));
    }

    private static void ApplyStyle(Run run, IrcTextSegment segment)
    {
        var foreground = segment.ForegroundHex ??
                         (segment.Foreground.HasValue ? IrcFormatting.ColorToHex(segment.Foreground.Value) : null);
        var background = segment.BackgroundHex ??
                         (segment.Background.HasValue ? IrcFormatting.ColorToHex(segment.Background.Value) : null);

        if (segment.Style.HasFlag(IrcTextStyle.Bold))
        {
            run.FontWeight = FontWeight.ExtraBold;
            if (foreground is null)
            {
                run.Foreground = new SolidColorBrush(Color.Parse(DefaultTextHex));
            }
        }

        if (segment.Style.HasFlag(IrcTextStyle.Italic))
        {
            run.FontStyle = FontStyle.Italic;
        }

        if (segment.Style.HasFlag(IrcTextStyle.Strikethrough))
        {
            run.TextDecorations = new TextDecorationCollection
            {
                new TextDecoration { Location = TextDecorationLocation.Strikethrough }
            };
        }

        if (foreground is not null)
        {
            var color = Color.Parse("#" + foreground);
            run.Foreground = new SolidColorBrush(color);
            if (background is null)
            {
                var brightness = (color.R * 0.299 + color.G * 0.587 + color.B * 0.114) / 255;
                if (brightness < 0.3)
                {
                    run.Background = new SolidColorBrush(Color.Parse("#333333"));
                }
            }
        }

        if (background is not null)
        {
            run.Background = new SolidColorBrush(Color.Parse("#" + background));
        }

        if (segment.Style.HasFlag(IrcTextStyle.Reverse) && foreground is not null && background is null)
        {
            run.Background = new SolidColorBrush(Color.Parse("#" + foreground));
            run.Foreground = new SolidColorBrush(Color.Parse("#1b1b1f"));
        }

        if (segment.Style.HasFlag(IrcTextStyle.Underline))
        {
            var decorations = run.TextDecorations ?? new TextDecorationCollection();
            decorations.Add(new TextDecoration { Location = TextDecorationLocation.Underline });
            run.TextDecorations = decorations;
        }
    }

    private static string DefaultTextHex =>
        Application.Current?.ActualThemeVariant == ThemeVariant.Light ? "#1b1b1f" : "#eeeeee";
}
