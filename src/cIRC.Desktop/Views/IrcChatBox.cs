using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Data;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using CIrc.Core.Configuration;
using CIrc.Core.Formatting;
using CIrc.Core.Irc;
using CIrc.Desktop.Models;
using CIrc.Desktop.ViewModels;

namespace CIrc.Desktop.Views;

/// <summary>
/// Renders an entire channel's message backlog as a single, selectable document. Because the text
/// lives in one control, the user can smoothly select and copy across as many lines as they like
/// instead of being limited to one message at a time.
/// </summary>
public sealed class IrcChatBox : SelectableTextBlock
{
    public static readonly StyledProperty<IEnumerable<MessageLine>?> MessagesProperty =
        AvaloniaProperty.Register<IrcChatBox, IEnumerable<MessageLine>?>(nameof(Messages));

    public IEnumerable<MessageLine>? Messages
    {
        get => GetValue(MessagesProperty);
        set => SetValue(MessagesProperty, value);
    }

    public static readonly StyledProperty<bool> ShowTimestampProperty =
        AvaloniaProperty.Register<IrcChatBox, bool>(nameof(ShowTimestamp), true);

    public bool ShowTimestamp
    {
        get => GetValue(ShowTimestampProperty);
        set => SetValue(ShowTimestampProperty, value);
    }

    private readonly Dictionary<Run, NickViewModel> _nickRuns = new();
    private readonly Dictionary<Run, Uri> _urlRuns = new();
    private readonly ContextMenu _contextMenu;
    private Point _lastPointer;

    public IrcChatBox()
    {
        // Register as a tunnel handler so this runs *before* the base SelectableTextBlock
        // OnPointerPressed, which otherwise marks the event handled and starts a text selection,
        // preventing link/nick handling from ever executing.
        AddHandler(PointerPressedEvent, OnBoxPointerPressed, RoutingStrategies.Tunnel);
        PointerMoved += OnBoxPointerMoved;

        // Single context menu, opened by the framework on right-click release. Its contents are
        // built dynamically (nick actions / link actions) in OnContextMenuOpening based on the
        // point that was right-clicked.
        _contextMenu = new ContextMenu();
        _contextMenu.Opening += OnContextMenuOpening;
        ContextMenu = _contextMenu;
    }

    static IrcChatBox()
    {
        MessagesProperty.Changed.AddClassHandler<IrcChatBox>((x, e) => x.OnMessagesChanged(e));
        ShowTimestampProperty.Changed.AddClassHandler<IrcChatBox>((x, _) => x.RenderAll());
        TextWrappingProperty.OverrideDefaultValue(typeof(IrcChatBox), TextWrapping.Wrap);
    }

    private void OnMessagesChanged(AvaloniaPropertyChangedEventArgs e)
    {
        if (e.OldValue is INotifyCollectionChanged oldCollection)
        {
            oldCollection.CollectionChanged -= OnCollectionChanged;
        }

        if (e.NewValue is INotifyCollectionChanged newCollection)
        {
            newCollection.CollectionChanged += OnCollectionChanged;
        }

        RenderAll();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems is not null)
        {
            foreach (MessageLine message in e.NewItems)
            {
                AppendLine(message);
            }

            InvalidateTextLayout();
        }
        else
        {
            RenderAll();
        }
    }

    private void RenderAll()
    {
        Inlines!.Clear();
        _nickRuns.Clear();
        _urlRuns.Clear();

        if (Messages is not null)
        {
            foreach (var message in Messages)
            {
                AppendLine(message);
            }
        }
    }

    private void AppendLine(MessageLine message)
    {
        if (ShowTimestamp)
        {
            Inlines!.Add(new Run
            {
                Text = $"[{message.Timestamp.ToLocalTime():HH:mm:ss}] ",
                Foreground = new SolidColorBrush(Color.Parse(
                    Application.Current?.ActualThemeVariant == ThemeVariant.Light ? "#5a5a5a" : "#777777")),
            });
        }

        var channel = (DataContext as MainViewModel)?.ActiveChannel;

        if (!string.IsNullOrEmpty(message.Sender))
        {
            var senderBrush = new SolidColorBrush(Color.Parse(
                Application.Current?.ActualThemeVariant == ThemeVariant.Light ? "#0a6cbd" : "#88c0ff"));
            if (IsNickClickable(message.Sender, channel))
            {
                var vm = ResolveNick(message.Sender, channel);
                Inlines!.Add(MakeNickRun(message.Sender, senderBrush, FontWeight.Normal, FontStyle.Normal, vm));
                Inlines!.Add(new Run { Text = ": ", Foreground = senderBrush, FontWeight = FontWeight.Normal });
            }
            else
            {
                Inlines!.Add(new Run
                {
                    Text = $"{message.Sender}: ",
                    Foreground = senderBrush,
                    FontWeight = FontWeight.Normal,
                });
            }
        }

        AppendSegmentsWithNicks(Inlines!, message.Text, channel);
        Inlines!.Add(new LineBreak());
    }

    /// <summary>Resolves a nick name to its channel member view model (or a standalone one).</summary>
    private NickViewModel ResolveNick(string name, ChannelViewModel? channel)
    {
        if (channel?.Nicks is { } nicks && channel.Network.Client is { } client)
        {
            var comparer = client.State.Isupport.Comparer;
            var found = nicks.FirstOrDefault(n => comparer.Equals(n.Nick, name));
            return found ?? new NickViewModel { Nick = name, Owner = channel, IsSelf = comparer.Equals(client.Nickname, name) };
        }

        return new NickViewModel { Nick = name, Owner = channel };
    }

    /// <summary>
    /// Builds an inline <see cref="Run"/> for a nick. Because it is real text (not an embedded control)
    /// it shares the exact baseline and layout of the surrounding runs, so sender and message text line
    /// up perfectly. The nick is registered in <see cref="_nickRuns"/> so right-click / hover can be
    /// resolved at the box level via hit-testing.
    /// </summary>
    private Run MakeNickRun(string text, IBrush foreground, FontWeight weight, FontStyle style, NickViewModel vm)
    {
        var run = new Run(text)
        {
            Foreground = foreground,
            FontWeight = weight,
            FontStyle = style,
        };

        _nickRuns[run] = vm;
        return run;
    }

    private void OnBoxPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _lastPointer = e.GetPosition(this);

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            var uri = IrcTextBlock.HitTestUri(this, _urlRuns, _lastPointer);
            if (uri is not null)
            {
                e.Handled = true;
                IrcTextBlock.OpenUri(this, uri);
            }

            return;
        }

        // Right button: don't open a menu here. The framework raises ContextRequested on pointer
        // release, which opens the single ContextMenu assigned to this control; its items are built
        // dynamically in OnContextMenuOpening based on the right-clicked point recorded above.
    }

    private void OnBoxPointerMoved(object? sender, PointerEventArgs e)
    {
        var point = e.GetPosition(this);
        var vm = HitTestNick(point);
        if (vm is not null)
        {
            ToolTip.SetTip(this, vm.HoverInfo);
            ToolTip.SetPlacement(this, PlacementMode.Pointer);
            ToolTip.SetIsOpen(this, true);
        }
        else
        {
            ToolTip.SetIsOpen(this, false);
        }

        Cursor = vm is not null || IrcTextBlock.HitTestUri(this, _urlRuns, point) is not null
            ? new Cursor(StandardCursorType.Hand)
            : null;
    }

    /// <summary>Builds the context-menu contents for the right-clicked point: nick actions when a nick
    /// was hit, URL actions ("Open URL" / "Copy URL") when a link was hit, plus the standard text
    /// actions (Copy / Copy All / Select All) for any right-click.</summary>
    private void OnContextMenuOpening(object? sender, CancelEventArgs e)
    {
        var items = new List<Control>();
        var vm = HitTestNick(_lastPointer);
        var uri = IrcTextBlock.HitTestUri(this, _urlRuns, _lastPointer);

        if (vm is not null)
        {
            items.AddRange(NickActions.BuildContextMenuItems(new List<NickViewModel> { vm }));
        }
        else if (uri is not null)
        {
            items.Add(MakeMenuItem(Tr.Instance.Get("nicklist.contextOpenUrl"), () => IrcTextBlock.OpenUri(this, uri)));
            items.Add(MakeMenuItem(Tr.Instance.Get("nicklist.contextCopyUrl"), () => CopyText(uri.ToString())));
        }
        else
        {
            items.Add(MakeMenuItem(Tr.Instance.Get("menu.copy"), CopySelectionOrAll));
            items.Add(MakeMenuItem(Tr.Instance.Get("menu.copyAll"), CopyAllMessages));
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
            CopyAllMessages();
        }
    }

    private void CopyAllMessages()
    {
        if (Messages is not { } messages)
        {
            return;
        }

        var all = string.Join(
            Environment.NewLine,
            messages.Select(m => $"[{m.Timestamp.ToLocalTime():HH:mm:ss}] {(m.Sender is not null ? $"<{m.Sender}> " : "")}{m.Text}"));
        CopyText(all);
    }

    private NickViewModel? HitTestNick(Point point)
    {
        if (TextLayout is null)
        {
            return null;
        }

        var padding = Padding;
        var local = point - new Point(padding.Left, padding.Top);
        var index = TextLayout.HitTestPoint(local).TextPosition;
        if (index < 0)
        {
            return null;
        }

        var offset = 0;
        foreach (var inline in Inlines!)
        {
            if (inline is Run run)
            {
                var len = run.Text?.Length ?? 0;
                if (_nickRuns.TryGetValue(run, out var vm) && index >= offset && index < offset + len)
                {
                    return vm;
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

    private static bool IsNickClickable(string? name, ChannelViewModel? channel)
    {
        if (string.IsNullOrEmpty(name) || channel is null)
        {
            return false;
        }

        if (channel.Kind == ChannelKind.Query)
        {
            return true;
        }

        if (channel.Nicks is { } nicks && channel.Network.Client is { } client)
        {
            var comparer = client.State.Isupport.Comparer;
            return nicks.Any(n => comparer.Equals(n.Nick, name));
        }

        return false;
    }

    private static readonly Regex NickTokenRegex = new(@"[\w\-]+", RegexOptions.Compiled);

    /// <summary>
    /// Renders the message body, turning any http(s)/www URL into a clickable link and any word that
    /// matches a channel member into a clickable <see cref="NickControl"/>, while leaving the surrounding
    /// IRC formatting intact.
    /// </summary>
    private void AppendSegmentsWithNicks(InlineCollection inlines, string? text, ChannelViewModel? channel)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        IrcNameComparer? comparer = channel?.Network.Client?.State.Isupport.Comparer;
        HashSet<string>? nickSet = null;
        if (channel?.Kind == ChannelKind.Channel && comparer is not null)
        {
            nickSet = new HashSet<string>(channel.Nicks.Select(static n => n.Nick), comparer);
        }

        var appearance = (DataContext as MainViewModel)?.Hub.Configuration.Appearance;

        foreach (var segment in IrcFormatting.Parse(text))
        {
            if (string.IsNullOrEmpty(segment.Text))
            {
                continue;
            }

            if (nickSet is null || comparer is null)
            {
                IrcTextBlock.AppendUrlOrText(inlines, segment, segment.Text, appearance, this, _urlRuns);
                continue;
            }

            var content = segment.Text;
            var index = 0;
            foreach (Match urlMatch in IrcTextBlock.UrlRegex.Matches(content))
            {
                if (urlMatch.Index > index)
                {
                    AppendNickText(inlines, segment, content.Substring(index, urlMatch.Index - index), channel, comparer, nickSet, appearance);
                }

                var url = urlMatch.Value;
                var end = url.Length;
                while (end > 0 && ".,;:!?".IndexOf(url[end - 1]) >= 0)
                {
                    end--;
                }

                var clean = url.Substring(0, end);
                if (clean.Length == 0)
                {
                    AppendNickText(inlines, segment, url, channel, comparer, nickSet, appearance);
                }
                else
                {
                    IrcTextBlock.AppendUrlRun(inlines, clean, segment, _urlRuns);
                    if (end < url.Length)
                    {
                        AppendNickText(inlines, segment, url.Substring(end), channel, comparer, nickSet, appearance);
                    }
                }

                index = urlMatch.Index + url.Length;
            }

            if (index < content.Length)
            {
                AppendNickText(inlines, segment, content.Substring(index), channel, comparer, nickSet, appearance);
            }
        }
    }

    /// <summary>
    /// Appends <paramref name="text"/>, turning channel-member words into clickable nick runs while
    /// keeping the rest of the formatting intact.
    /// </summary>
    private void AppendNickText(
        InlineCollection inlines, IrcTextSegment segment, string text, ChannelViewModel? channel,
        IrcNameComparer comparer, HashSet<string> nickSet, AppearanceConfiguration? appearance)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var index = 0;
        foreach (Match match in NickTokenRegex.Matches(text))
        {
            if (match.Index > index)
            {
                IrcTextBlock.AppendStyledText(inlines, segment, text.Substring(index, match.Index - index), appearance);
            }

            var token = match.Value;
            if (nickSet.Contains(token))
            {
                var vm = ResolveNick(token, channel);
                var fg = IrcTextBlock.GetForegroundBrush(segment) ?? Foreground ?? Brushes.Transparent;
                var weight = segment.Style.HasFlag(IrcTextStyle.Bold) ? FontWeight.ExtraBold : FontWeight.Normal;
                var style = segment.Style.HasFlag(IrcTextStyle.Italic) ? FontStyle.Italic : FontStyle.Normal;
                inlines.Add(MakeNickRun(token, fg, weight, style, vm));
            }
            else
            {
                IrcTextBlock.AppendStyledText(inlines, segment, token, appearance);
            }

            index = match.Index + match.Length;
        }

        if (index < text.Length)
        {
            IrcTextBlock.AppendStyledText(inlines, segment, text.Substring(index), appearance);
        }
    }
}
