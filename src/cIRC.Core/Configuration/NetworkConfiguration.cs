using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using CIrc.Core.Client;
using CIrc.Core.Net;
using CIrc.Core.Sasl;

namespace CIrc.Core.Configuration;

/// <summary>
/// A single server of a network.
/// </summary>
public sealed class ServerConfiguration
{
    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 6697;

    public bool UseTls { get; set; } = true;

    /// <summary>Negotiate TLS with the STARTTLS extension on a plain text port.</summary>
    public bool UseStartTls { get; set; }

    public bool AcceptInvalidCertificate { get; set; }

    /// <summary>Pinned SHA-256 fingerprint of the server certificate.</summary>
    public string? PinnedFingerprint { get; set; }

    public string? SniHost { get; set; }

    public bool CheckCertificateRevocation { get; set; }

    /// <summary>Prefer IPv6 when resolving the server hostname.</summary>
    public bool UseIpv6 { get; set; }

    public bool Enabled { get; set; } = true;

    public override string ToString() => $"{Host}:{(UseTls ? "+" : string.Empty)}{Port}";
}

public sealed class SaslConfiguration
{
    public bool Enabled { get; set; }

    /// <summary>
    /// Preference order. The client intersects this with the mechanisms the server advertises in
    /// the <c>sasl=</c> capability value or RPL_SASLMECHS.
    /// </summary>
    public List<string> Mechanisms { get; set; } = [.. SaslMechanismSelector.DefaultPreferences];

    public string? Username { get; set; }

    public string? Password { get; set; }

    public string? AuthorizationId { get; set; }

    public bool RequireSuccess { get; set; } = true;

    public bool FallbackToNextMechanism { get; set; } = true;

    /// <summary>Client certificate used by SASL EXTERNAL / CertFP.</summary>
    public string? CertificatePath { get; set; }

    public string? CertificateKeyPath { get; set; }

    public string? CertificatePassword { get; set; }

    [JsonIgnore]
    public string MechanismsText
    {
        get => string.Join(", ", Mechanisms);
        set => Mechanisms = value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                                 .Select(s => s.Trim())
                                 .Where(s => s.Length > 0)
                                 .ToList();
    }
}

public sealed class ChannelConfiguration
{
    public string Name { get; set; } = string.Empty;

    public string? Key { get; set; }

    public bool AutoJoin { get; set; } = true;

    /// <summary>Delay in milliseconds before joining.</summary>
    public int JoinDelay { get; set; }

    public bool EnableLogging { get; set; } = true;

    public bool ShowJoinPart { get; set; } = true;

    public bool HighlightAll { get; set; }

    public List<string> IgnoredNicks { get; set; } = [];
}

public sealed class FloodConfiguration
{
    public bool Enabled { get; set; } = true;

    public int BurstSize { get; set; } = 5;

    public double MessagesPerSecond { get; set; } = 1.0;

    public int BytePenaltyMilliseconds { get; set; }
}

public sealed class ProxyConfiguration
{
    public ProxyKind Kind { get; set; } = ProxyKind.None;

    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 1080;

    public string? Username { get; set; }

    public string? Password { get; set; }

    public ProxySettings ToSettings() => new()
    {
        Kind = Kind,
        Host = Host,
        Port = Port,
        Username = Username,
        Password = Password,
    };
}

public sealed class ReconnectConfiguration
{
    public bool Enabled { get; set; } = true;

    public int InitialDelaySeconds { get; set; } = 5;

    public int MaxDelaySeconds { get; set; } = 300;

    public double BackoffMultiplier { get; set; } = 2.0;

    public int MaxAttempts { get; set; }

    public int JitterSeconds { get; set; } = 3;
}

/// <summary>
/// One IRC network with its servers, identity and per-network preferences.
/// </summary>
public sealed class NetworkConfiguration
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "Network";

    public bool Enabled { get; set; } = true;

    public bool IsFavorite { get; set; } = true;

    public bool AutoConnect { get; set; }

    public ObservableCollection<ServerConfiguration> Servers { get; set; } = [];

    public string? Nickname { get; set; }

    public List<string> AlternateNicknames { get; set; } = [];

    public string? UserName { get; set; }

    public string? RealName { get; set; }

    public string? ServerPassword { get; set; }

    public string? UserModes { get; set; }

    public string? QuitMessage { get; set; }

    public SaslConfiguration Sasl { get; set; } = new();

    public ObservableCollection<ChannelConfiguration> Channels { get; set; } = [];

    public List<string> PerformCommands { get; set; } = [];

    public List<string> MonitorNicks { get; set; } = [];

    public List<string> AdditionalCapabilities { get; set; } = [];

    public List<string> DisabledCapabilities { get; set; } = [];

    [JsonIgnore]
    public string AlternateNicknamesText
    {
        get => string.Join(", ", AlternateNicknames);
        set => AlternateNicknames = value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                                            .Select(s => s.Trim()).ToList();
    }

    [JsonIgnore]
    public string PerformCommandsText
    {
        get => string.Join(Environment.NewLine, PerformCommands);
        set => PerformCommands = value.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
                                      .Select(s => s.Trim())
                                      .Where(s => s.Length > 0)
                                      .ToList();
    }

    [JsonIgnore]
    public string MonitorNicksText
    {
        get => string.Join(", ", MonitorNicks);
        set => MonitorNicks = value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                                   .Select(s => s.Trim()).ToList();
    }

    [JsonIgnore]
    public string AdditionalCapabilitiesText
    {
        get => string.Join(", ", AdditionalCapabilities);
        set => AdditionalCapabilities = value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                                             .Select(s => s.Trim()).ToList();
    }

    [JsonIgnore]
    public string DisabledCapabilitiesText
    {
        get => string.Join(", ", DisabledCapabilities);
        set => DisabledCapabilities = value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                                           .Select(s => s.Trim()).ToList();
    }

    public string Encoding { get; set; } = "utf-8";

    public string FallbackEncoding { get; set; } = "iso-8859-1";

    public ReconnectConfiguration Reconnect { get; set; } = new();

    public FloodConfiguration Flood { get; set; } = new();

    public ProxyConfiguration? Proxy { get; set; }

    public bool RequestWhoOnJoin { get; set; } = true;

    public bool UseWhoX { get; set; } = true;

    public bool UseMonitor { get; set; } = true;

    public bool AutoRejoinOnKick { get; set; }

    public int ChatHistoryLimit { get; set; }

    /// <summary>Seconds to wait after registration until the server is quiet before auto-joining (0 = off).</summary>
    public int AutoJoinQuietSeconds { get; set; }

    public int PingIntervalSeconds { get; set; } = 120;

    public int PingTimeoutSeconds { get; set; } = 300;

    public int ConnectTimeoutSeconds { get; set; } = 30;

    /// <summary>Index of the server used last, so reconnects can rotate.</summary>
    [JsonIgnore]
    public int CurrentServerIndex { get; set; }

    public ServerConfiguration? GetCurrentServer()
    {
        var enabled = Servers.Where(static s => s.Enabled).ToList();
        if (enabled.Count == 0)
        {
            return Servers.FirstOrDefault();
        }

        return enabled[CurrentServerIndex % enabled.Count];
    }

    public void AdvanceServer()
    {
        var enabled = Servers.Count(static s => s.Enabled);
        if (enabled > 1)
        {
            CurrentServerIndex = (CurrentServerIndex + 1) % enabled;
        }
    }

    /// <summary>
    /// Builds the runtime options for <see cref="IrcClient"/> from this configuration.
    /// </summary>
    public IrcClientOptions ToClientOptions(ClientConfiguration root)
    {
        var server = GetCurrentServer() ?? new ServerConfiguration { Host = "localhost" };
        var proxy = (Proxy ?? root.Proxy)?.ToSettings();

        var options = new IrcClientOptions
        {
            NetworkName = Name,
            Nickname = Nickname ?? root.Identity.Nickname,
            AlternateNicknames = AlternateNicknames.Count > 0 ? [.. AlternateNicknames] : [.. root.Identity.AlternateNicknames],
            UserName = UserName ?? root.Identity.UserName,
            RealName = RealName ?? root.Identity.RealName,
            ServerPassword = ServerPassword,
            QuitMessage = QuitMessage ?? root.Identity.QuitMessage,
            UserModesOnConnect = UserModes,
            RequestWhoOnJoin = RequestWhoOnJoin,
            UseWhoX = UseWhoX,
            UseMonitor = UseMonitor,
            AutoRejoinOnKick = AutoRejoinOnKick,
            AutoJoinQuietDelay = AutoJoinQuietSeconds > 0
                ? TimeSpan.FromSeconds(AutoJoinQuietSeconds)
                : TimeSpan.Zero,
            // Honour the global "Request chat history" toggle. When enabled but no explicit
            // per-network limit is configured, fall back to a sensible default so history is
            // actually fetched instead of being silently skipped because the limit is 0.
            ChatHistoryLimit = ChatHistoryLimit > 0
                ? ChatHistoryLimit
                : root.Behaviour.RequestChatHistory ? 50 : 0,
            ExpandEmojiShortcodes = root.Appearance.ExpandEmojiShortcodes,
            NormaliseOutgoingEmoji = root.Appearance.NormaliseOutgoingEmoji,
            AdditionalCapabilities = [.. AdditionalCapabilities],
            DisabledCapabilities = [.. DisabledCapabilities],
            PerformCommands = [.. PerformCommands],
            MonitorNicks = [.. MonitorNicks],
            Sasl = new SaslOptions
            {
                Enabled = Sasl.Enabled,
                Mechanisms = [.. Sasl.Mechanisms],
                Username = Sasl.Username ?? Nickname ?? root.Identity.Nickname,
                Password = Sasl.Password,
                AuthorizationId = Sasl.AuthorizationId,
                RequireSuccess = Sasl.RequireSuccess,
                FallbackToNextMechanism = Sasl.FallbackToNextMechanism,
            },
            Reconnect = new ReconnectOptions
            {
                Enabled = Reconnect.Enabled,
                InitialDelay = TimeSpan.FromSeconds(Reconnect.InitialDelaySeconds),
                MaxDelay = TimeSpan.FromSeconds(Reconnect.MaxDelaySeconds),
                BackoffMultiplier = Reconnect.BackoffMultiplier,
                MaxAttempts = Reconnect.MaxAttempts,
                Jitter = TimeSpan.FromSeconds(Reconnect.JitterSeconds),
            },
            Ctcp = new CtcpOptions
            {
                AnswerVersion = root.Behaviour.AnswerCtcpVersion,
                AnswerPing = root.Behaviour.AnswerCtcpPing,
                AnswerTime = root.Behaviour.AnswerCtcpTime,
                AnswerClientInfo = root.Behaviour.AnswerCtcpClientInfo,
                VersionReply = root.Behaviour.CtcpVersionReply,
            },
            Connection = new IrcConnectionOptions
            {
                Host = server.Host,
                Port = server.Port,
                UseTls = server.UseTls,
                UseStartTls = server.UseStartTls,
                AcceptInvalidCertificates = server.AcceptInvalidCertificate,
                PinnedFingerprint = server.PinnedFingerprint,
                SniHost = server.SniHost,
                CheckCertificateRevocation = server.CheckCertificateRevocation,
                UseIpv6 = server.UseIpv6,
                ClientCertificatePath = Sasl.CertificatePath,
                ClientCertificateKeyPath = Sasl.CertificateKeyPath,
                ClientCertificatePassword = Sasl.CertificatePassword,
                Encoding = new IrcTextEncoding(Encoding, FallbackEncoding),
                Proxy = proxy,
                ConnectTimeout = TimeSpan.FromSeconds(ConnectTimeoutSeconds),
                PingInterval = TimeSpan.FromSeconds(PingIntervalSeconds),
                PingTimeout = TimeSpan.FromSeconds(PingTimeoutSeconds),
                Flood = new FloodSettings
                {
                    Enabled = Flood.Enabled,
                    BurstSize = Math.Clamp(Flood.BurstSize, 1, 100),
                    MessagesPerSecond = Math.Clamp(Flood.MessagesPerSecond, 0.01, 100),
                    BytePenaltyMilliseconds = Math.Clamp(Flood.BytePenaltyMilliseconds, 0, 1000),
                },
            },
        };

        foreach (var channel in Channels.Where(static c => c.AutoJoin && !string.IsNullOrWhiteSpace(c.Name)))
        {
            options.AutoJoinChannels.Add(new AutoJoinChannel
            {
                Name = channel.Name,
                Key = channel.Key,
                Delay = channel.JoinDelay,
            });
        }

        return options;
    }
}
