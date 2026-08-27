using System.Collections.ObjectModel;
using System.Windows.Input;
using CIrc.Core.Client;
using CIrc.Core.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CIrc.Desktop.ViewModels;

public sealed partial class NetworkViewModel : ObservableObject
{
    private readonly MainViewModel _owner;

    public NetworkViewModel(MainViewModel owner, IrcClient? client, string name)
    {
        _owner = owner;
        Client = client;
        Name = name;
        _status = owner.Localizer.Get("status.offline");
        ServerChannel = new ChannelViewModel(owner, this, owner.Localizer.Get("app.statusWindow"), ChannelKind.Server);
        Channels.Add(ServerChannel);
        _owner.Localizer.LanguageChanged += (_, _) =>
        {
            Status = _owner.Localizer.Get("status.offline");
        };
    }

    public IrcClient? Client { get; }

    public string Name { get; }

    public ObservableCollection<ChannelViewModel> Channels { get; } = new();

    public ChannelViewModel ServerChannel { get; }

    [ObservableProperty]
    private string _status;

    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    private bool _isRegistered;

    [ObservableProperty]
    private string? _nickname;

    [ObservableProperty]
    private int _unreadCount;

    public event EventHandler<ChannelViewModel>? ChannelCreated;

    public ChannelViewModel GetOrCreateChannel(string name, ChannelKind kind = ChannelKind.Channel)
    {
        var existing = Channels.FirstOrDefault(c => c.Kind == kind && c.Name == name);
        if (existing is not null)
        {
            return existing;
        }

        var created = new ChannelViewModel(_owner, this, name, kind);
        Channels.Add(created);
        ChannelCreated?.Invoke(this, created);
        return created;
    }

    public void RemoveChannel(ChannelViewModel channel)
    {
        if (channel.Kind != ChannelKind.Server)
        {
            Channels.Remove(channel);
        }
    }

    public ChannelViewModel GetOrCreateChannelListNode(ChannelListViewModel listViewModel)
    {
        var existing = Channels.FirstOrDefault(c => c.Kind == ChannelKind.List);
        if (existing is not null)
        {
            existing.ListViewModel = listViewModel;
            return existing;
        }

        var node = new ChannelViewModel(_owner, this, _owner.Localizer.Get("channelList.title"), ChannelKind.List);
        node.ListViewModel = listViewModel;
        Channels.Add(node);
        return node;
    }

    public void RemoveChannelListNode()
    {
        var node = Channels.FirstOrDefault(c => c.Kind == ChannelKind.List);
        if (node is not null)
        {
            Channels.Remove(node);
        }
    }

    public ChannelViewModel? FindChannel(string name) =>
        Channels.FirstOrDefault(c => c.Kind == ChannelKind.Channel && c.Name == name);
}
