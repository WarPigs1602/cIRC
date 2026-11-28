using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using CIrc.Core.Client;
using CIrc.Core.Configuration;
using CIrc.Core.Localization;
using Xunit;

namespace CIrc.Core.Tests.Client;

/// <summary>
/// Connecting is always network specific: nothing may go online unless it is either configured
/// for auto-connect or explicitly connected by name.
/// </summary>
public class IrcHubConnectTests
{
    [Fact]
    public async Task AutoConnect_Skips_Networks_Without_The_Flag()
    {
        using var listener = StartListener(out var port);
        var accept = listener.AcceptTcpClientAsync();

        await using var hub = CreateHub(out var configuration);
        configuration.Behaviour.AutoConnectOnStart = true;
        configuration.Networks.Add(CreateNetwork("Manual", port, autoConnect: false));

        await hub.ConnectAutoNetworksAsync();

        Assert.Empty(hub.Clients);
        Assert.False(await Accepted(accept));
    }

    [Fact]
    public async Task AutoConnect_Skips_Everything_When_Disabled_Globally()
    {
        using var listener = StartListener(out var port);
        var accept = listener.AcceptTcpClientAsync();

        await using var hub = CreateHub(out var configuration);
        configuration.Behaviour.AutoConnectOnStart = false;
        configuration.Networks.Add(CreateNetwork("Auto", port, autoConnect: true));

        await hub.ConnectAutoNetworksAsync();

        Assert.Empty(hub.Clients);
        Assert.False(await Accepted(accept));
    }

    [Fact]
    public async Task AutoConnect_Connects_Only_Configured_Networks()
    {
        using var listener = StartListener(out var port);
        var accept = listener.AcceptTcpClientAsync();

        await using var hub = CreateHub(out var configuration);
        configuration.Behaviour.AutoConnectOnStart = true;
        configuration.Networks.Add(CreateNetwork("Auto", port, autoConnect: true));
        configuration.Networks.Add(CreateNetwork("Manual", port, autoConnect: false));

        await hub.ConnectAutoNetworksAsync();

        Assert.True(await Accepted(accept));
        Assert.Single(hub.Clients);
        Assert.Equal("Auto", hub.Clients[0].NetworkName);
    }

    [Fact]
    public async Task ConnectNetworkAsync_Connects_The_Named_Network_Only()
    {
        using var listener = StartListener(out var port);
        var accept = listener.AcceptTcpClientAsync();

        await using var hub = CreateHub(out var configuration);
        configuration.Networks.Add(CreateNetwork("First", port, autoConnect: false));
        configuration.Networks.Add(CreateNetwork("Second", port, autoConnect: false));

        var client = await hub.ConnectNetworkAsync("Second");

        Assert.True(await Accepted(accept));
        Assert.NotNull(client);
        Assert.Single(hub.Clients);
        Assert.Equal("Second", client!.NetworkName);
    }

    [Fact]
    public async Task ConnectNetworkAsync_Ignores_Disabled_Networks()
    {
        using var listener = StartListener(out var port);
        var accept = listener.AcceptTcpClientAsync();

        await using var hub = CreateHub(out var configuration);
        var network = CreateNetwork("Disabled", port, autoConnect: true);
        network.Enabled = false;
        configuration.Networks.Add(network);

        var client = await hub.ConnectNetworkAsync("Disabled");

        Assert.Null(client);
        Assert.Empty(hub.Clients);
        Assert.False(await Accepted(accept));
    }

    [Fact]
    public async Task LoadNetworksFromConfiguration_Keeps_Duplicate_Network_Names_Separate()
    {
        await using var hub = CreateHub(out var configuration);
        configuration.Networks.Add(CreateNetwork("Same", 6667, autoConnect: false));
        configuration.Networks.Add(CreateNetwork("Same", 6668, autoConnect: false));

        hub.LoadNetworksFromConfiguration();
        hub.ConfigManager.Save(ConfigurationManager.Clone(configuration));
        hub.LoadNetworksFromConfiguration();

        Assert.Equal(2, hub.Clients.Count);
        Assert.Null(hub.FindClient("Same"));
    }

    [Fact]
    public async Task ApplyNetworkConfiguration_Loads_Favorites_And_New_Networks_But_Not_Other_Existing_Networks()
    {
        await using var hub = CreateHub(out var configuration);
        var favorite = CreateNetwork("Favorite", 6667, autoConnect: false);
        var other = CreateNetwork("Other", 6668, autoConnect: false);
        other.IsFavorite = false;
        configuration.Networks.Add(favorite);
        configuration.Networks.Add(other);

        hub.LoadFavoriteNetworksFromConfiguration();
        Assert.Single(hub.Clients);

        hub.ApplyNetworkConfiguration();
        Assert.Single(hub.Clients);

        var added = CreateNetwork("Added", 6669, autoConnect: false);
        added.IsFavorite = false;
        configuration.Networks.Add(added);
        hub.ApplyNetworkConfiguration();

        Assert.Equal(2, hub.Clients.Count);
        Assert.Contains(hub.Clients, client => client.NetworkName == "Added");
    }

    [Fact]
    public async Task RemoveNetworkTemporarilyAsync_DoesNotReloadNetwork_UntilNextSession()
    {
        await using var hub = CreateHub(out var configuration);
        configuration.Networks.Add(CreateNetwork("Temporary", 6667, autoConnect: false));
        hub.LoadNetworksFromConfiguration();

        await hub.RemoveNetworkTemporarilyAsync(hub.Clients[0]);
        hub.LoadNetworksFromConfiguration();

        Assert.Empty(hub.Clients);
    }

    [Fact]
    public void FloodConfiguration_IsMappedToConnectionOptions()
    {
        var network = CreateNetwork("Flood", 6667, autoConnect: false);
        network.Flood = new FloodConfiguration
        {
            Enabled = true,
            BurstSize = 8,
            MessagesPerSecond = 2.5,
            BytePenaltyMilliseconds = 25,
        };
        var root = new ClientConfiguration();

        var options = network.ToClientOptions(root);

        Assert.True(options.Connection.Flood.Enabled);
        Assert.Equal(8, options.Connection.Flood.BurstSize);
        Assert.Equal(2.5, options.Connection.Flood.MessagesPerSecond);
        Assert.Equal(25, options.Connection.Flood.BytePenaltyMilliseconds);
    }

    private static IrcHub CreateHub(out ClientConfiguration configuration)
    {
        var manager = new ConfigurationManager(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
        configuration = manager.Configuration;
        configuration.Logging.Enabled = false;
        configuration.Identd.Enabled = false;
        return new IrcHub(manager, JsonLocalizer.Instance);
    }

    private static NetworkConfiguration CreateNetwork(string name, int port, bool autoConnect) => new()
    {
        Name = name,
        Enabled = true,
        AutoConnect = autoConnect,
        Nickname = "tester",
        UserName = "tester",
        RealName = "tester",
        Servers = new ObservableCollection<ServerConfiguration>
        {
            new() { Host = "127.0.0.1", Port = port, UseTls = false, Enabled = true },
        },
        Reconnect = new ReconnectConfiguration { Enabled = false },
    };

    private static TcpListener StartListener(out int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        port = ((IPEndPoint)listener.LocalEndpoint).Port;
        return listener;
    }

    /// <summary>Waits briefly for an inbound connection so both outcomes can be asserted.</summary>
    private static async Task<bool> Accepted(Task<TcpClient> accept)
    {
        var completed = await Task.WhenAny(accept, Task.Delay(2000)).ConfigureAwait(false);
        if (completed != accept)
        {
            return false;
        }

        (await accept.ConfigureAwait(false)).Dispose();
        return true;
    }
}
