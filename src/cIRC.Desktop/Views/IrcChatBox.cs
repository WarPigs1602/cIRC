using System.Collections.Generic;
using System.Collections.Specialized;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Data;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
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

    public IrcChatBox()
    {
        PointerPressed += OnBoxPointerPressed;
        PointerMoved += OnBoxPointerMoved;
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
        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            return;
        }

        var vm = HitTestNick(e.GetPosition(this));
        if (vm is null)
        {
            return;
        }

        e.Handled = true;
        var menu = new ContextMenu
        {
            ItemsSource = NickActions.BuildContextMenuItems(new List<NickViewModel> { vm }),
        };
        menu.PlacementTarget = this;
        menu.Placement = PlacementMode.Pointer;
        menu.Open();
    }

    private void OnBoxPointerMoved(object? sender, PointerEventArgs e)
    {
        var vm = HitTestNick(e.GetPosition(this));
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
    /// Renders the message body, turning any word that matches a channel member into a clickable
    /// <see cref="NickControl"/> while leaving the surrounding formatting intact.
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
                IrcTextBlock.AppendStyledText(inlines, segment, segment.Text, appearance);
                continue;
            }

            var content = segment.Text;
            var index = 0;
            foreach (Match match in NickTokenRegex.Matches(content))
            {
                if (match.Index > index)
                {
                    IrcTextBlock.AppendStyledText(inlines, segment, content.Substring(index, match.Index - index), appearance);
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

            if (index < content.Length)
            {
                IrcTextBlock.AppendStyledText(inlines, segment, content.Substring(index), appearance);
            }
        }
    }
}
