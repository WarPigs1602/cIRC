namespace CIrc.Core.Capabilities;

/// <summary>
/// Names of the IRCv3 capabilities understood by this client.
/// </summary>
public static class CapabilityNames
{
    // IRCv3.1
    public const string MultiPrefix = "multi-prefix";
    public const string Sasl = "sasl";
    public const string AccountNotify = "account-notify";
    public const string AwayNotify = "away-notify";
    public const string ExtendedJoin = "extended-join";
    public const string TlsCapability = "tls";
    public const string UserhostInNames = "userhost-in-names";

    // IRCv3.2
    public const string CapNotify = "cap-notify";
    public const string AccountTag = "account-tag";
    public const string Batch = "batch";
    public const string ChgHost = "chghost";
    public const string EchoMessage = "echo-message";
    public const string InviteNotify = "invite-notify";
    public const string LabeledResponse = "labeled-response";
    public const string MessageTags = "message-tags";
    public const string ServerTime = "server-time";
    public const string Sts = "sts";
    public const string MonitorCapability = "monitor";
    public const string Metadata = "metadata";
    public const string MetadataNotify = "metadata-notify";

    // Post 3.2 ratified and widely deployed extensions
    public const string SetName = "setname";
    public const string StandardReplies = "standard-replies";
    public const string MessageIds = "message-ids";
    public const string ExtendedMonitor = "extended-monitor";
    public const string WebIrc = "webirc";

    // Drafts and vendor extensions that degrade gracefully
    public const string ChatHistory = "draft/chathistory";
    public const string EventPlayback = "draft/event-playback";
    public const string Multiline = "draft/multiline";
    public const string Typing = "message-tags";
    public const string ReadMarker = "draft/read-marker";
    public const string ZncSelfMessage = "znc.in/self-message";
    public const string ZncPlayback = "znc.in/playback";
    public const string SoloChanTypes = "solanum.chat/identify-msg";

    /// <summary>
    /// Capabilities requested by default. Ordered by importance; SASL is handled separately
    /// because it gates registration.
    /// </summary>
    public static readonly string[] Default =
    [
        CapNotify,
        MultiPrefix,
        UserhostInNames,
        ExtendedJoin,
        AwayNotify,
        AccountNotify,
        AccountTag,
        ChgHost,
        InviteNotify,
        ServerTime,
        MessageTags,
        Batch,
        LabeledResponse,
        EchoMessage,
        SetName,
        StandardReplies,
        MessageIds,
        MonitorCapability,
        ExtendedMonitor,
        Metadata,
        MetadataNotify,
        Multiline,
        ChatHistory,
        EventPlayback,
        ReadMarker,
        ZncSelfMessage,
    ];
}

/// <summary>
/// Tracks advertised and enabled capabilities of a connection, including IRCv3.2 values.
/// </summary>
public sealed class CapabilitySet
{
    private readonly Dictionary<string, string?> _available = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _enabled = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _requested = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the server answered CAP LS with version 302 semantics (values).</summary>
    public bool SupportsValues { get; internal set; }

    public IReadOnlyDictionary<string, string?> Available => _available;

    public IReadOnlyCollection<string> Enabled => _enabled;

    public IReadOnlyCollection<string> Requested => _requested;

    public bool IsAvailable(string capability) => _available.ContainsKey(capability);

    public bool IsEnabled(string capability) => _enabled.Contains(capability);

    public string? GetValue(string capability) => _available.TryGetValue(capability, out var value) ? value : null;

    public void Clear()
    {
        _available.Clear();
        _enabled.Clear();
        _requested.Clear();
        SupportsValues = false;
    }

    /// <summary>
    /// Parses a space separated capability list as sent in CAP LS / CAP NEW.
    /// </summary>
    public void AddAvailable(string capabilityList)
    {
        foreach (var token in capabilityList.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = token.IndexOf('=');
            if (separator < 0)
            {
                _available[token] = null;
            }
            else
            {
                _available[token[..separator]] = token[(separator + 1)..];
                SupportsValues = true;
            }
        }
    }

    public void RemoveAvailable(string capabilityList)
    {
        foreach (var token in capabilityList.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = token.Split('=')[0];
            _available.Remove(name);
            _enabled.Remove(name);
            _requested.Remove(name);
        }
    }

    /// <summary>
    /// Applies a CAP ACK list. Entries prefixed with <c>-</c> are disabled.
    /// </summary>
    public void Acknowledge(string capabilityList)
    {
        foreach (var token in capabilityList.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = token;
            var remove = false;
            if (name.StartsWith('-'))
            {
                remove = true;
                name = name[1..];
            }

            name = name.Split('=')[0];
            _requested.Remove(name);

            if (remove)
            {
                _enabled.Remove(name);
            }
            else
            {
                _enabled.Add(name);
            }
        }
    }

    public void Deny(string capabilityList)
    {
        foreach (var token in capabilityList.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            _requested.Remove(token.Split('=')[0]);
        }
    }

    public void MarkRequested(IEnumerable<string> capabilities)
    {
        foreach (var capability in capabilities)
        {
            _requested.Add(capability);
        }
    }

    /// <summary>
    /// Determines which capabilities should be requested: every wanted capability the server
    /// advertises, minus the explicitly disabled ones.
    /// </summary>
    public List<string> ComputeRequests(IEnumerable<string> wanted, IEnumerable<string>? disabled = null)
    {
        var blocked = new HashSet<string>(disabled ?? [], StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        foreach (var capability in wanted)
        {
            if (blocked.Contains(capability) || _enabled.Contains(capability) || !_available.ContainsKey(capability))
            {
                continue;
            }

            if (!result.Contains(capability, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(capability);
            }
        }

        return result;
    }

    /// <summary>
    /// SASL mechanisms advertised through the IRCv3.2 <c>sasl=</c> capability value.
    /// Returns an empty list when the server does not advertise any (IRCv3.1 style).
    /// </summary>
    public IReadOnlyList<string> GetSaslMechanisms()
    {
        var value = GetValue(CapabilityNames.Sasl);
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        return [.. value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static m => m.ToUpperInvariant())];
    }

    /// <summary>Splits capability requests into chunks that fit into a single CAP REQ line.</summary>
    public static IEnumerable<string> ChunkRequests(IReadOnlyList<string> capabilities, int maxLength = 400)
    {
        var current = new List<string>();
        var length = 0;

        foreach (var capability in capabilities)
        {
            if (length + capability.Length + 1 > maxLength && current.Count > 0)
            {
                yield return string.Join(' ', current);
                current.Clear();
                length = 0;
            }

            current.Add(capability);
            length += capability.Length + 1;
        }

        if (current.Count > 0)
        {
            yield return string.Join(' ', current);
        }
    }
}
