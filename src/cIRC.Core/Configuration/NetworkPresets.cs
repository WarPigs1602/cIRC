using CIrc.Core.Sasl;

namespace CIrc.Core.Configuration;

/// <summary>
/// Well-known IRC networks offered as starting points in the settings UI so users do not have to
/// look up host names and ports. Each call returns a fresh copy so presets can never be mutated.
/// </summary>
public static class NetworkPresets
{
    /// <summary>Preset networks the user can add with a single click.</summary>
    public static IReadOnlyList<NetworkConfiguration> Examples { get; } = BuildExamples();

    public static NetworkConfiguration? GetExample(string name) =>
        Examples.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    private static List<NetworkConfiguration> BuildExamples() => new()
    {
        Libera(),
        Oftc(),
        Hackint(),
        Rizon(),
        QuakeNet(),
        Snoonet(),
        DalNet(),
        IrcNet(),
        Freenode(),
    };

    private static NetworkConfiguration Network(string name, string host, int port = 6697, bool tls = true, params string[] channels)
    {
        var network = new NetworkConfiguration
        {
            Name = name,
            AutoConnect = false,
            Servers =
            [
                new ServerConfiguration { Host = host, Port = port, UseTls = tls, Enabled = true },
            ],
            Sasl = new SaslConfiguration
            {
                Enabled = false,
                Mechanisms = [.. SaslMechanismSelector.DefaultPreferences],
            },
        };

        foreach (var channel in channels)
        {
            network.Channels.Add(new ChannelConfiguration { Name = channel, AutoJoin = false });
        }

        return network;
    }

    public static NetworkConfiguration Libera() =>
        Network("Libera.Chat", "irc.libera.chat", 6697, true, "#libera");

    public static NetworkConfiguration Oftc() =>
        Network("OFTC", "irc.oftc.net", 6697, true, "#oftc");

    public static NetworkConfiguration Hackint() =>
        Network("Hackint", "irc.hackint.org", 6697, true);

    public static NetworkConfiguration Rizon() =>
        Network("Rizon", "irc.rizon.net", 6697, true, "#rizon");

    public static NetworkConfiguration QuakeNet() =>
        Network("QuakeNet", "irc.quakenet.org", 6697, true);

    public static NetworkConfiguration Snoonet() =>
        Network("Snoonet", "irc.snoonet.org", 6697, true, "#snoonet");

    public static NetworkConfiguration DalNet() =>
        Network("DALnet", "irc.dal.net", 6697, true);

    public static NetworkConfiguration IrcNet() =>
        Network("IRCnet", "irc.ircnet.org", 6667, false);

    public static NetworkConfiguration Freenode() =>
        Network("Freenode", "irc.freenode.net", 6697, true, "#freenode");
}
