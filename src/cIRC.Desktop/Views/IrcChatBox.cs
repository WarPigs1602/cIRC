using System.Collections.Generic;
using System.Collections.Specialized;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Data;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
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
            if (IsNickClickable(message.Sender, channel))
            {
                var senderBrush = new SolidColorBrush(Color.Parse(
                    Application.Current?.ActualThemeVariant == ThemeVariant.Light ? "#0a6cbd" : "#88c0ff"));
                var nick = CreateNickControl(message.Sender, channel);
                nick.Foreground = senderBrush;
                nick.FontWeight = FontWeight.Bold;
                Inlines!.Add(new InlineUIContainer(nick) { BaselineAlignment = BaselineAlignment.Bottom });
                Inlines!.Add(new Run { Text = ": ", Foreground = senderBrush, FontWeight = FontWeight.Bold });
            }
            else
            {
                Inlines!.Add(new Run
                {
                    Text = $"{message.Sender}: ",
                    Foreground = new SolidColorBrush(Color.Parse(
                        Application.Current?.ActualThemeVariant == ThemeVariant.Light ? "#0a6cbd" : "#88c0ff")),
                    FontWeight = FontWeight.Bold,
                });
            }
        }

        AppendSegmentsWithNicks(Inlines!, message.Text, channel);
        Inlines!.Add(new LineBreak());
    }

    /// <summary>
    /// Creates a <see cref="NickControl"/> whose typography tracks the chat box. Binding (instead of
    /// copying) the font, size and line height means the embedded control keeps the same height as the
    /// surrounding runs after appearance settings change, so <see cref="BaselineAlignment.Bottom"/>
    /// stays aligned with the rest of the line and new fonts apply immediately.
    /// </summary>
    private NickControl CreateNickControl(string displayText, ChannelViewModel? channel)
    {
        var nick = new NickControl
        {
            DisplayText = displayText,
            Channel = channel,
        };

        nick.Bind(TextBlock.FontFamilyProperty, new Binding { Source = this, Path = nameof(FontFamily) });
        nick.Bind(TextBlock.FontSizeProperty, new Binding { Source = this, Path = nameof(FontSize) });
        nick.Bind(TextBlock.FontStretchProperty, new Binding { Source = this, Path = nameof(FontStretch) });
        nick.Bind(TextBlock.LineHeightProperty, new Binding { Source = this, Path = nameof(LineHeight) });

        return nick;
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
                    var nickControl = CreateNickControl(token, channel);
                    nickControl.Foreground = IrcTextBlock.GetForegroundBrush(segment) ?? Foreground;
                    nickControl.FontWeight = segment.Style.HasFlag(IrcTextStyle.Bold) ? FontWeight.ExtraBold : FontWeight.Normal;
                    nickControl.FontStyle = segment.Style.HasFlag(IrcTextStyle.Italic) ? FontStyle.Italic : FontStyle.Normal;
                    inlines.Add(new InlineUIContainer(nickControl) { BaselineAlignment = BaselineAlignment.Bottom });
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
