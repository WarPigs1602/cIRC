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
        // The mode-specific entries depend on the server's PREFIX= list, so build the items when the
        // menu opens (the resolved nick is available via DataContext by then).
        menu.Opening += (_, _) => menu.ItemsSource = NickActions.BuildContextMenuItems(menu.DataContext as NickViewModel);
        return menu;
    }
}

/// <summary>
/// Builds the nick context-menu entries (query, WHOIS, copy, per-prefix grant/remove, kick, ban,
/// ignore) and executes them on a <see cref="MainViewModel"/>. The grant/remove entries are derived
/// from the server's PREFIX= capability, so every supported mode is offered, not just @ and +.
/// </summary>
internal static class NickActions
{
    public static List<Control> BuildContextMenuItems(NickViewModel? nick)
    {
        var items = new List<Control>();
        if (nick is null)
        {
            return items;
        }

        items.Add(MakeItem(nick, Tr.Instance.Get("nicklist.contextQuery"), "query", hideSelf: true));
        items.Add(MakeItem(nick, Tr.Instance.Get("nicklist.contextWhois"), "whois"));
        items.Add(MakeItem(nick, Tr.Instance.Get("nicklist.contextCopy"), "copy"));

        var modeItems = new List<Control>();
        foreach (var action in nick.PrefixModeActions)
        {
            if (action.CanGrant)
            {
                modeItems.Add(MakeItem(nick, Tr.Instance.Format("nicklist.contextGrant", action.Label), "grant:" + action.Mode));
            }

            if (action.CanRemove)
            {
                modeItems.Add(MakeItem(nick, Tr.Instance.Format("nicklist.contextRemove", action.Label), "remove:" + action.Mode));
            }
        }

        if (modeItems.Count > 0)
        {
            items.Add(new Separator());
            items.AddRange(modeItems);
            items.Add(new Separator());
        }
        else
        {
            items.Add(new Separator());
        }

        if (nick.CanKick)
        {
            items.Add(MakeItem(nick, Tr.Instance.Get("nicklist.contextKick"), "kick"));
        }

        if (nick.CanBan)
        {
            items.Add(MakeItem(nick, Tr.Instance.Get("nicklist.contextBan"), "ban"));
        }

        items.Add(MakeItem(nick, Tr.Instance.Get("nicklist.contextIgnore"), "ignore", hideSelf: true));

        return items;
    }

    private static MenuItem MakeItem(NickViewModel nick, string header, string tag, bool hideSelf = false)
    {
        var item = new MenuItem { Header = header, Tag = tag };
        item.Click += (_, _) => OnClick(item, nick, tag);

        if (hideSelf)
        {
            item.Bind(MenuItem.IsVisibleProperty, new Binding("IsSelf") { Converter = Converters.InverseBool });
        }

        return item;
    }

    private static void OnClick(MenuItem item, NickViewModel nick, string tag)
    {
        if (tag == "copy")
        {
            if (item.GetVisualRoot() is TopLevel tl)
            {
                _ = tl.Clipboard?.SetTextAsync(nick.Nick);
            }

            return;
        }

        Execute(nick.Owner?.Main, nick, tag);
    }

    public static void Execute(MainViewModel? main, NickViewModel? nick, string? tag)
    {
        if (main is null || nick is null || tag is null)
        {
            return;
        }

        if (tag.StartsWith("grant:", StringComparison.OrdinalIgnoreCase))
        {
            main.SetNickMode(nick, true, tag[6]);
            return;
        }

        if (tag.StartsWith("remove:", StringComparison.OrdinalIgnoreCase))
        {
            main.SetNickMode(nick, false, tag[7]);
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
