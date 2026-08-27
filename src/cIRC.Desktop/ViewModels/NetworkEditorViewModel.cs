using System.Collections.ObjectModel;
using System.Linq;
using CIrc.Core.Configuration;
using CIrc.Core.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CIrc.Desktop.ViewModels;

public sealed partial class NetworkEditorViewModel : ObservableObject
{
    public NetworkEditorViewModel(NetworkConfiguration network)
    {
        Network = network;
    }

    public NetworkConfiguration Network { get; }

    public string Name
    {
        get => Network.Name;
        set => Network.Name = value;
    }

    public bool Enabled
    {
        get => Network.Enabled;
        set => Network.Enabled = value;
    }

    public bool AutoConnect
    {
        get => Network.AutoConnect;
        set => Network.AutoConnect = value;
    }

    public ObservableCollection<ServerConfiguration> Servers => Network.Servers;
    public ObservableCollection<ChannelConfiguration> Channels => Network.Channels;
    public SaslConfiguration Sasl => Network.Sasl;
    public ProxyConfiguration? Proxy => Network.Proxy;

    [ObservableProperty]
    private ServerConfiguration? _selectedServer;

    [ObservableProperty]
    private ChannelConfiguration? _selectedChannel;

    [ObservableProperty]
    private bool _useProxy;

    [ObservableProperty]
    private bool _proxyEnabled;

    public bool HasServers => Servers.Count > 0;
    public bool HasChannels => Channels.Count > 0;

    partial void OnSelectedServerChanged(ServerConfiguration? value)
    {
        OnPropertyChanged(nameof(HasSelectedServer));
    }

    partial void OnSelectedChannelChanged(ChannelConfiguration? value)
    {
        OnPropertyChanged(nameof(HasSelectedChannel));
    }

    private bool HasSelectedServer => SelectedServer is not null;
    private bool HasSelectedChannel => SelectedChannel is not null;

    [RelayCommand]
    private void AddServer()
    {
        var server = new ServerConfiguration { Port = 6697, UseTls = true, Enabled = true };
        Servers.Add(server);
        SelectedServer = server;
    }

    [RelayCommand]
    private void RemoveServer()
    {
        if (SelectedServer is { } server)
        {
            var index = Servers.IndexOf(server);
            Servers.Remove(server);
            if (Servers.Count > 0)
            {
                SelectedServer = Servers[Math.Min(index, Servers.Count - 1)];
            }
        }
    }

    [RelayCommand]
    private void MoveServerUp()
    {
        if (SelectedServer is { } server)
        {
            var index = Servers.IndexOf(server);
            if (index > 0)
            {
                Servers.RemoveAt(index);
                Servers.Insert(index - 1, server);
                SelectedServer = server;
            }
        }
    }

    [RelayCommand]
    private void MoveServerDown()
    {
        if (SelectedServer is { } server)
        {
            var index = Servers.IndexOf(server);
            if (index >= 0 && index < Servers.Count - 1)
            {
                Servers.RemoveAt(index);
                Servers.Insert(index + 1, server);
                SelectedServer = server;
            }
        }
    }

    [RelayCommand]
    private void AddChannel()
    {
        var channel = new ChannelConfiguration { Name = "#channel", AutoJoin = true };
        Channels.Add(channel);
        SelectedChannel = channel;
    }

    [RelayCommand]
    private void RemoveChannel()
    {
        if (SelectedChannel is { } channel)
        {
            var index = Channels.IndexOf(channel);
            Channels.Remove(channel);
            if (Channels.Count > 0)
            {
                SelectedChannel = Channels[Math.Min(index, Channels.Count - 1)];
            }
        }
    }

    [RelayCommand]
    private void MoveChannelUp()
    {
        if (SelectedChannel is { } channel)
        {
            var index = Channels.IndexOf(channel);
            if (index > 0)
            {
                Channels.RemoveAt(index);
                Channels.Insert(index - 1, channel);
                SelectedChannel = channel;
            }
        }
    }

    [RelayCommand]
    private void MoveChannelDown()
    {
        if (SelectedChannel is { } channel)
        {
            var index = Channels.IndexOf(channel);
            if (index >= 0 && index < Channels.Count - 1)
            {
                Channels.RemoveAt(index);
                Channels.Insert(index + 1, channel);
                SelectedChannel = channel;
            }
        }
    }

    public void InitializeProxy()
    {
        if (ProxyEnabled && Network.Proxy is null)
        {
            Network.Proxy = new ProxyConfiguration();
            OnPropertyChanged(nameof(Proxy));
        }
        else if (!ProxyEnabled && Network.Proxy is not null)
        {
            Network.Proxy = null;
            OnPropertyChanged(nameof(Proxy));
        }
        UseProxy = ProxyEnabled;
    }
}
