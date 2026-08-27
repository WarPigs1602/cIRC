using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CIrc.Core.Capabilities;

/// <summary>
/// An IRCv3 Strict Transport Security policy as advertised through the <c>sts</c> capability.
/// </summary>
public sealed class StsPolicy
{
    [JsonPropertyName("host")]
    public string Host { get; set; } = string.Empty;

    /// <summary>TLS port to use for subsequent connections.</summary>
    [JsonPropertyName("port")]
    public int Port { get; set; }

    /// <summary>Policy lifetime in seconds as sent by the server.</summary>
    [JsonPropertyName("duration")]
    public long Duration { get; set; }

    [JsonPropertyName("expires")]
    public DateTimeOffset Expires { get; set; }

    [JsonPropertyName("preload")]
    public bool Preload { get; set; }

    public bool IsExpired => Expires <= DateTimeOffset.UtcNow;

    /// <summary>
    /// Parses an sts capability value such as <c>duration=2592000,port=6697,preload</c>.
    /// </summary>
    public static StsPolicy? Parse(string host, string? value, bool receivedOverTls)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var policy = new StsPolicy { Host = host };
        var sawDuration = false;

        foreach (var token in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = token.Split('=', 2);
            var key = parts[0].ToLowerInvariant();
            var argument = parts.Length > 1 ? parts[1] : string.Empty;

            switch (key)
            {
                case "duration" when long.TryParse(argument, CultureInfo.InvariantCulture, out var duration):
                    policy.Duration = duration;
                    sawDuration = true;
                    break;
                case "port" when int.TryParse(argument, CultureInfo.InvariantCulture, out var port):
                    policy.Port = port;
                    break;
                case "preload":
                    policy.Preload = true;
                    break;
            }
        }

        // Over a plain text connection only the port directive is meaningful: the client should
        // reconnect with TLS and only then persist the duration.
        if (!receivedOverTls)
        {
            policy.Duration = 0;
            policy.Expires = DateTimeOffset.UtcNow;
            return policy.Port > 0 ? policy : null;
        }

        if (!sawDuration)
        {
            return null;
        }

        policy.Expires = DateTimeOffset.UtcNow.AddSeconds(policy.Duration);
        return policy;
    }
}

/// <summary>
/// Persists STS policies so that later connections are automatically upgraded to TLS.
/// </summary>
public sealed class StsPolicyStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
    };

    private readonly Dictionary<string, StsPolicy> _policies = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _path;
    private readonly Lock _gate = new();

    public StsPolicyStore(string? path = null)
    {
        _path = path;
        Load();
    }

    public StsPolicy? Get(string host)
    {
        lock (_gate)
        {
            if (!_policies.TryGetValue(host, out var policy))
            {
                return null;
            }

            if (policy.IsExpired)
            {
                _policies.Remove(host);
                Save();
                return null;
            }

            return policy;
        }
    }

    public void Store(StsPolicy policy)
    {
        lock (_gate)
        {
            if (policy.Duration <= 0)
            {
                _policies.Remove(policy.Host);
            }
            else
            {
                _policies[policy.Host] = policy;
            }

            Save();
        }
    }

    public void Remove(string host)
    {
        lock (_gate)
        {
            if (_policies.Remove(host))
            {
                Save();
            }
        }
    }

    public IReadOnlyCollection<StsPolicy> All
    {
        get
        {
            lock (_gate)
            {
                return [.. _policies.Values];
            }
        }
    }

    private void Load()
    {
        if (string.IsNullOrEmpty(_path) || !File.Exists(_path))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_path);
            var policies = JsonSerializer.Deserialize<List<StsPolicy>>(json, SerializerOptions);
            if (policies is null)
            {
                return;
            }

            foreach (var policy in policies.Where(static p => !p.IsExpired))
            {
                _policies[policy.Host] = policy;
            }
        }
        catch (Exception)
        {
            // A corrupt policy file must never prevent the client from starting.
        }
    }

    private void Save()
    {
        if (string.IsNullOrEmpty(_path))
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(_path, JsonSerializer.Serialize(_policies.Values.ToList(), SerializerOptions));
        }
        catch (Exception)
        {
            // Ignore persistence errors.
        }
    }
}
