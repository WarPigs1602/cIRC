using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using CIrc.Desktop.ViewModels;

namespace CIrc.Desktop.Views;

/// <summary>
/// A nick rendered inline inside the chat backlog. It behaves like the nick list entries: a right
/// click opens the same context menu (query, WHOIS, op/voice, kick, ban, ignore, …) and hovering
/// shows the away/account information. The nick is resolved against the channel's member list so the
/// same rank-dependent actions and away state apply as everywhere else.
/// </summary>
public sealed class NickControl : TextBlock
{
    public static readonly StyledProperty<string?> DisplayTextProperty =
        AvaloniaProperty.Register<NickControl, string?>(nameof(DisplayText));

    public static readonly StyledProperty<ChannelViewModel?> ChannelProperty =
        AvaloniaProperty.Register<NickControl, ChannelViewModel?>(nameof(Channel));

    public string? DisplayText
    {
        get => GetValue(DisplayTextProperty);
        set => SetValue(DisplayTextProperty, value);
    }

    public ChannelViewModel? Channel
    {
        get => GetValue(ChannelProperty);
        set => SetValue(ChannelProperty, value);
    }

    public NickControl()
    {
        Padding = new Thickness(0);
        Margin = new Thickness(0);
        Cursor = new Cursor(StandardCursorType.Hand);
        Background = Brushes.Transparent;
        ContextMenu = BuildContextMenu();
        this.Bind(ToolTip.TipProperty, new Binding("HoverInfo"));
        DisplayTextProperty.Changed.AddClassHandler<NickControl>((x, _) => x.Resolve());
        ChannelProperty.Changed.AddClassHandler<NickControl>((x, _) => x.Resolve());
    }

    private void Resolve()
    {
        var name = DisplayText ?? string.Empty;
        Text = name;

        var channel = Channel;
        if (channel?.Nicks is { } nicks && channel.Network.Client is { } client)
        {
            var comparer = client.State.Isupport.Comparer;
            var found = nicks.FirstOrDefault(n => comparer.Equals(n.Nick, name));
            DataContext = found ?? new NickViewModel
            {
                Nick = name,
                Owner = channel,
                IsSelf = comparer.Equals(client.Nickname, name),
            };
        }
        else
        {
            DataContext = new NickViewModel { Nick = name, Owner = channel };
        }
    }

    private static ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(MakeItem("nicklist.contextQuery", "query", hideSelf: true));
        menu.Items.Add(MakeItem("nicklist.contextWhois", "whois"));
        menu.Items.Add(MakeItem("nicklist.contextCopy", "copy"));
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeItem("nicklist.contextOp", "op", visible: "CanOp"));
        menu.Items.Add(MakeItem("nicklist.contextDeop", "deop", visible: "CanDeop"));
        menu.Items.Add(MakeItem("nicklist.contextVoice", "voice", visible: "CanVoice"));
        menu.Items.Add(MakeItem("nicklist.contextDevoice", "devoice", visible: "CanDevoice"));
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeItem("nicklist.contextKick", "kick", visible: "CanKick"));
        menu.Items.Add(MakeItem("nicklist.contextBan", "ban", visible: "CanBan"));
        menu.Items.Add(MakeItem("nicklist.contextIgnore", "ignore", hideSelf: true));
        return menu;
    }

    private static MenuItem MakeItem(string locKey, string tag, bool hideSelf = false, string? visible = null)
    {
        var item = new MenuItem
        {
            Header = Tr.Instance[locKey],
            Tag = tag,
        };
        item.Click += OnMenuClick;

        if (hideSelf)
        {
            item.Bind(MenuItem.IsVisibleProperty, new Binding("IsSelf") { Converter = Converters.InverseBool });
        }
        else if (visible is not null)
        {
            item.Bind(MenuItem.IsVisibleProperty, new Binding(visible));
        }

        return item;
    }

    private static void OnMenuClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: NickViewModel nick } item)
        {
            return;
        }

        var tag = item.Tag?.ToString();
        if (tag is null)
        {
            return;
        }

        if (tag == "copy")
        {
            if (item.GetVisualRoot() is TopLevel tl)
            {
                _ = tl.Clipboard?.SetTextAsync(nick.Nick);
            }

            return;
        }

        NickActions.Execute(nick.Owner?.Main, nick, tag);
    }
}

/// <summary>Single source of truth for executing a nick context-menu action on a <see cref="MainViewModel"/>.</summary>
internal static class NickActions
{
    public static void Execute(MainViewModel? main, NickViewModel? nick, string? tag)
    {
        if (main is null || nick is null || tag is null)
        {
            return;
        }

        switch (tag)
        {
            case "query":
                main.QueryNickCommand.Execute(nick);
                break;
            case "whois":
                main.WhoisNickCommand.Execute(nick);
                break;
            case "op":
                main.OpNickCommand.Execute(nick);
                break;
            case "deop":
                main.DeopNickCommand.Execute(nick);
                break;
            case "voice":
                main.VoiceNickCommand.Execute(nick);
                break;
            case "devoice":
                main.DevoiceNickCommand.Execute(nick);
                break;
            case "kick":
                main.KickNickCommand.Execute(nick);
                break;
            case "ban":
                main.BanNickCommand.Execute(nick);
                break;
            case "ignore":
                main.IgnoreNickCommand.Execute(nick);
                break;
        }
    }
}
