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
        // When embedded inline in the chat backlog (InlineUIContainer) a stretch-aligned TextBlock
        // takes the full line width and pushes the following text onto the next line. Left align so
        // it sizes to its content and stays on the same line as the message. VerticalAlignment Top
        // stops the element from being stretched to the line box, which would break baseline alignment.
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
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
        // The entries depend on the server's PREFIX= list, so build the items when the menu opens.
        // The resolved nick is available via DataContext by then; the actual targets are worked out
        // from the marked (multi-selected) nicks in the list by the opening handler.
        menu.Opening += (_, _) =>
        {
            if (menu.DataContext is NickViewModel nick)
            {
                menu.ItemsSource = NickActions.BuildContextMenuItems(new List<NickViewModel> { nick });
            }
        };
        return menu;
    }
}

/// <summary>
/// Builds the nick context-menu entries (query, WHOIS, copy, per-prefix grant/remove, kick, ban,
/// ignore) and executes them on a <see cref="MainViewModel"/>. Entries target every marked nick, not
/// just one. The grant/remove entries are derived from the server's PREFIX= capability, so every
/// supported mode is offered, not just @ and +.
/// </summary>
internal static class NickActions
{
    /// <summary>Builds the menu for the given targets. A single target keeps the per-nick query/WHOIS/
    /// ignore entries; multiple targets offer actions that apply to the whole selection at once.</summary>
    public static List<Control> BuildContextMenuItems(IEnumerable<NickViewModel> targets)
    {
        var list = targets.Where(static t => t is not null).Distinct().ToList();
        if (list.Count == 0)
        {
            return new List<Control>();
        }

        var items = new List<Control>();

        if (list.Count == 1)
        {
            var nick = list[0];
            items.Add(MakeItem(nick, list, Tr.Instance.Get("nicklist.contextQuery"), "query", hideSelf: true));
            items.Add(MakeItem(nick, list, Tr.Instance.Get("nicklist.contextWhois"), "whois"));
            if (nick.Owner?.Kind == ChannelKind.Channel)
            {
                items.Add(MakeItem(nick, list, Tr.Instance.Get("nicklist.contextInvite"), "invite", hideSelf: true));
            }
            items.Add(new Separator());
            items.Add(MakeItem(nick, list, Tr.Instance.Get("nicklist.contextCtcpVersion"), "ctcpversion", hideSelf: true));
            items.Add(MakeItem(nick, list, Tr.Instance.Get("nicklist.contextCtcpPing"), "ctcpping", hideSelf: true));
            items.Add(MakeItem(nick, list, Tr.Instance.Get("nicklist.contextCtcpTime"), "ctcptime", hideSelf: true));
            items.Add(new Separator());
            items.Add(MakeItem(nick, list, Tr.Instance.Get("nicklist.contextCopy"), "copy"));
            items.Add(MakeItem(nick, list, Tr.Instance.Get("nicklist.contextCopyHostmask"), "copyhostmask"));
            items.Add(new Separator());
        }
        else
        {
            items.Add(MakeItem(null, list, Tr.Instance.Format("nicklist.contextCopyNicks", list.Count), "copynicks"));
            items.Add(new Separator());
        }

        // Modes are the same for the whole channel, so take them from the first target and check the
        // capability across every marked nick (an action is offered only when it applies to all of them).
        var modeItems = new List<Control>();
        foreach (var action in list[0].PrefixModeActions)
        {
            var canGrant = list.All(t => t.PrefixModeActions.FirstOrDefault(a => a.Mode == action.Mode) is { CanGrant: true });
            var canRemove = list.All(t => t.PrefixModeActions.FirstOrDefault(a => a.Mode == action.Mode) is { CanRemove: true });

            if (canGrant)
            {
                modeItems.Add(MakeItem(null, list, Tr.Instance.Format("nicklist.contextGrant", action.Label), "grant:" + action.Mode));
            }

            if (canRemove)
            {
                modeItems.Add(MakeItem(null, list, Tr.Instance.Format("nicklist.contextRemove", action.Label), "remove:" + action.Mode));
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

        if (list.Any(static t => t.CanKick))
        {
            items.Add(MakeItem(null, list, Tr.Instance.Get("nicklist.contextKick"), "kick"));
        }

        if (list.Any(static t => t.CanBan))
        {
            items.Add(MakeItem(null, list, Tr.Instance.Get("nicklist.contextBan"), "ban"));
        }

        if (list.Count == 1)
        {
            items.Add(MakeItem(list[0], list, Tr.Instance.Get("nicklist.contextIgnore"), "ignore", hideSelf: true));
        }

        return items;
    }

    private static MenuItem MakeItem(NickViewModel? single, List<NickViewModel> targets, string header, string tag, bool hideSelf = false)
    {
        var item = new MenuItem { Header = header, Tag = tag };

        // The "self" check only makes sense for a single target; bind it against that nick directly.
        if (hideSelf && single is not null)
        {
            item.DataContext = single;
            item.Bind(MenuItem.IsVisibleProperty, new Binding("IsSelf") { Converter = Converters.InverseBool });
        }

        item.Click += (_, _) => OnClick(item, targets, tag);
        return item;
    }

    private static void OnClick(MenuItem item, List<NickViewModel> targets, string tag)
    {
        switch (tag)
        {
            case "copy":
                if (item.GetVisualRoot() is TopLevel tl)
                {
                    _ = tl.Clipboard?.SetTextAsync(targets[0].Nick);
                }
                return;
            case "copyhostmask":
                if (item.GetVisualRoot() is TopLevel hostmaskTopLevel)
                {
                    var mask = !string.IsNullOrWhiteSpace(targets[0].Hostmask)
                        ? targets[0].Hostmask
                        : $"{targets[0].Nick}!*@*";
                    _ = hostmaskTopLevel.Clipboard?.SetTextAsync(mask);
                }
                return;
            case "copynicks":
                {
                    if (item.GetVisualRoot() is TopLevel top)
                    {
                        _ = top.Clipboard?.SetTextAsync(string.Join(" ", targets.Select(static t => t.Nick)));
                    }
                    return;
                }
        }

        var main = targets[0].Owner?.Main;
        if (main is null)
        {
            return;
        }

        switch (tag)
        {
            case "query":
                main.QueryNickCommand.Execute(targets[0]);
                break;
            case "whois":
                main.WhoisNickCommand.Execute(targets[0]);
                break;
            case "invite":
                main.InviteNickCommand.Execute(targets[0]);
                break;
            case "ctcpversion":
                main.CtcpVersionNickCommand.Execute(targets[0]);
                break;
            case "ctcpping":
                main.CtcpPingNickCommand.Execute(targets[0]);
                break;
            case "ctcptime":
                main.CtcpTimeNickCommand.Execute(targets[0]);
                break;
            case "ignore":
                main.IgnoreNickCommand.Execute(targets[0]);
                break;
            case "kick":
                foreach (var t in targets)
                {
                    main.KickNickCommand.Execute(t);
                }
                break;
            case "ban":
                foreach (var t in targets)
                {
                    main.BanNickCommand.Execute(t);
                }
                break;
            default:
                if (tag.StartsWith("grant:", StringComparison.OrdinalIgnoreCase))
                {
                    ApplyMode(targets, add: true, tag[6]);
                }
                else if (tag.StartsWith("remove:", StringComparison.OrdinalIgnoreCase))
                {
                    ApplyMode(targets, add: false, tag[7]);
                }
                break;
        }
    }

    /// <summary>Applies a membership mode to every marked nick in a single MODE command.</summary>
    private static void ApplyMode(List<NickViewModel> targets, bool add, char mode)
    {
        var owner = targets[0].Owner;
        if (owner?.Network.Client is { } client)
        {
            _ = client.SetMemberModesAsync(owner.Name, add, mode, targets.Select(static t => t.Nick).ToArray());
        }
    }
}
