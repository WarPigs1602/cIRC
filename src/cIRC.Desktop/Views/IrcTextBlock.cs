using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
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

    private readonly Dictionary<Run, Uri> _urlRuns = new();
    private readonly ContextMenu _contextMenu;
    private Point _lastPointer;

    public IrcTextBlock()
    {
        // Register as a tunnel handler so this runs *before* the base SelectableTextBlock
        // OnPointerPressed, which otherwise marks the event handled and starts a text selection,
        // preventing link handling from ever executing.
        AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        PointerMoved += OnPointerMoved;

        // Single context menu, opened by the framework on right-click release. Its contents are
        // built dynamically (link actions) in OnContextMenuOpening based on the point that was
        // right-clicked.
        _contextMenu = new ContextMenu();
        _contextMenu.Opening += OnContextMenuOpening;
        ContextMenu = _contextMenu;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        _lastPointer = e.GetPosition(this);
        Cursor = HitTestUri(e.GetPosition(this)) is not null
            ? new Cursor(StandardCursorType.Hand)
            : null;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _lastPointer = e.GetPosition(this);

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            var uri = HitTestUri(_lastPointer);
            if (uri is not null)
            {
                e.Handled = true;
                OpenUri(this, uri);
            }
        }
    }

    /// <summary>Builds the context-menu contents for the right-clicked point: URL actions ("Open URL" /
    /// "Copy URL") when a link was hit, otherwise the standard text actions (Copy / Select All).</summary>
    private void OnContextMenuOpening(object? sender, CancelEventArgs e)
    {
        var items = new List<Control>();
        var uri = HitTestUri(_lastPointer);

        if (uri is not null)
        {
            items.Add(MakeMenuItem(Tr.Instance.Get("nicklist.contextOpenUrl"), () => OpenUri(this, uri)));
            items.Add(MakeMenuItem(Tr.Instance.Get("nicklist.contextCopyUrl"), () => CopyText(uri.ToString())));
        }
        else
        {
            items.Add(MakeMenuItem(Tr.Instance.Get("menu.copy"), CopySelectionOrAll));
            items.Add(MakeMenuItem(Tr.Instance.Get("menu.selectAll"), () => SelectAll()));
        }

        _contextMenu.ItemsSource = items;
    }

    private static MenuItem MakeMenuItem(string header, Action onActivate)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => onActivate();
        return item;
    }

    private void CopyText(string text)
    {
        if (TopLevel.GetTopLevel(this) is { } tl)
        {
            _ = tl.Clipboard?.SetTextAsync(text);
        }
    }

    private void CopySelectionOrAll()
    {
        var selected = SelectedText;
        if (!string.IsNullOrEmpty(selected))
        {
            CopyText(selected);
        }
        else
        {
            CopyText(Text ?? Inlines?.Text ?? string.Empty);
        }
    }

    private void RenderText()
    {
        Inlines!.Clear();
        _urlRuns.Clear();
        if (string.IsNullOrEmpty(SourceText))
        {
            return;
        }

        foreach (var segment in IrcFormatting.Parse(SourceText))
        {
            if (!string.IsNullOrEmpty(segment.Text))
            {
                AppendUrlOrText(Inlines, segment, segment.Text, App.Configuration?.Appearance, this, _urlRuns);
            }
        }
    }

    /// <summary>Detects http(s)/www URLs and exposes them for callers that want to split text on links.</summary>
    internal static readonly Regex UrlRegex = new(
        @"(?:https?://[^\s<>""'\]}]+|www\.[^\s<>""'\]}\.]+\.[^\s<>""'\}]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static bool UrlHighlightingEnabled(AppearanceConfiguration? appearance) =>
        appearance is null || appearance.HighlightUrls;

    /// <summary>
    /// Appends <paramref name="text"/>, turning any http(s)/www URL into a clickable, underlined run that
    /// opens in the default browser (see <see cref="HitTestUri"/>). The remaining text keeps its segment
    /// styling. Trailing sentence punctuation is kept out of the link target.
    /// </summary>
    public static void AppendUrlOrText(
        InlineCollection inlines, IrcTextSegment segment, string text,
        AppearanceConfiguration? appearance, Control? host, Dictionary<Run, Uri>? urlRuns)
    {
        if (host is null || urlRuns is null || !UrlHighlightingEnabled(appearance))
        {
            AppendStyledText(inlines, segment, text, appearance);
            return;
        }

        var index = 0;
        foreach (Match match in UrlRegex.Matches(text))
        {
            if (match.Index > index)
            {
                AppendStyledText(inlines, segment, text.Substring(index, match.Index - index), appearance);
            }

            var url = match.Value;
            var end = url.Length;
            while (end > 0 && ".,;:!?".IndexOf(url[end - 1]) >= 0)
            {
                end--;
            }

            var clean = url.Substring(0, end);
            if (clean.Length == 0)
            {
                AppendStyledText(inlines, segment, url, appearance);
            }
            else
            {
                AppendUrlRun(inlines, clean, segment, urlRuns);
                if (end < url.Length)
                {
                    AppendStyledText(inlines, segment, url.Substring(end), appearance);
                }
            }

            index = match.Index + url.Length;
        }

        if (index < text.Length)
        {
            AppendStyledText(inlines, segment, text.Substring(index), appearance);
        }
    }

    /// <summary>
    /// Builds a run for <paramref name="url"/> that keeps the surrounding IRC formatting (colour, bold,
    /// italics, ...) and registers it for click-to-open. An underline is added so the link stays
    /// recognisable as clickable.
    /// </summary>
    public static void AppendUrlRun(InlineCollection inlines, string url, IrcTextSegment segment, Dictionary<Run, Uri> urlRuns)
    {
        var normalized = url.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + url : url;
        var uri = Uri.TryCreate(normalized, UriKind.Absolute, out var created)
            ? created
            : new Uri(normalized, UriKind.Relative);

        var run = new Run { Text = url };
        ApplyStyle(run, segment);

        var decorations = run.TextDecorations ?? new TextDecorationCollection();
        decorations.Add(new TextDecoration { Location = TextDecorationLocation.Underline });
        run.TextDecorations = decorations;

        urlRuns[run] = uri;
        inlines.Add(run);
    }

    /// <summary>Resolves the URL at the given client point, or <c>null</c> when not over a link.</summary>
    public Uri? HitTestUri(Point point) => HitTestUri(this, _urlRuns, point);

    public static Uri? HitTestUri(Control control, Dictionary<Run, Uri> map, Point point)
    {
        if (control is not SelectableTextBlock block || block.TextLayout is null)
        {
            return null;
        }

        var padding = block.Padding;
        var local = point - new Point(padding.Left, padding.Top);
        var index = block.TextLayout.HitTestPoint(local).TextPosition;
        if (index < 0)
        {
            return null;
        }

        var offset = 0;
        foreach (var inline in block.Inlines!)
        {
            if (inline is Run run)
            {
                var len = run.Text?.Length ?? 0;
                if (map.TryGetValue(run, out var uri) && index >= offset && index < offset + len)
                {
                    return uri;
                }

                offset += len;
            }
            else if (inline is LineBreak)
            {
                offset += Environment.NewLine.Length;
            }
        }

        return null;
    }

    public static void OpenUri(Control host, Uri? uri)
    {
        if (uri is null)
        {
            return;
        }

        var launched = false;
        var topLevel = TopLevel.GetTopLevel(host);
        if (topLevel is not null)
        {
            try
            {
                topLevel.Launcher.LaunchUriAsync(uri).GetAwaiter().GetResult();
                launched = true;
            }
            catch
            {
            }
        }

        if (launched)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
        }
        catch
        {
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
