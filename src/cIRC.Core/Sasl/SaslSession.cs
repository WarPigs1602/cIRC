using System.Text;

namespace CIrc.Core.Sasl;

/// <summary>
/// Creates mechanism instances and selects the strongest usable mechanism from the list the
/// server advertises through the IRCv3.2 <c>sasl=</c> capability value or RPL_SASLMECHS (908).
/// </summary>
public static class SaslMechanismSelector
{
    /// <summary>Default preference order, strongest first.</summary>
    public static readonly string[] DefaultPreferences =
    [
        ScramMechanism.Sha512,
        ScramMechanism.Sha256,
        ExternalMechanism.MechanismName,
        PlainMechanism.MechanismName,
    ];

    /// <summary>All mechanisms implemented by this client.</summary>
    public static readonly string[] Supported =
    [
        ScramMechanism.Sha512,
        ScramMechanism.Sha256,
        ScramMechanism.Sha1,
        ExternalMechanism.MechanismName,
        PlainMechanism.MechanismName,
    ];

    public static bool IsSupported(string mechanism) =>
        Supported.Contains(mechanism, StringComparer.OrdinalIgnoreCase);

    public static ISaslMechanism? Create(string mechanism, SaslCredentials credentials)
    {
        if (mechanism.Equals(PlainMechanism.MechanismName, StringComparison.OrdinalIgnoreCase))
        {
            return new PlainMechanism(credentials);
        }

        if (mechanism.Equals(ExternalMechanism.MechanismName, StringComparison.OrdinalIgnoreCase))
        {
            return new ExternalMechanism(credentials);
        }

        if (ScramMechanism.IsSupported(mechanism))
        {
            return new ScramMechanism(mechanism, credentials);
        }

        return null;
    }

    /// <summary>
    /// True when the credentials satisfy the requirements of the mechanism.
    /// </summary>
    public static bool CanUse(string mechanism, SaslCredentials credentials)
    {
        if (mechanism.Equals(ExternalMechanism.MechanismName, StringComparison.OrdinalIgnoreCase))
        {
            return credentials.HasClientCertificate;
        }

        if (mechanism.Equals(PlainMechanism.MechanismName, StringComparison.OrdinalIgnoreCase) ||
            ScramMechanism.IsScram(mechanism))
        {
            return credentials.HasUsername && credentials.HasPassword;
        }

        return false;
    }

    /// <summary>
    /// Picks a mechanism. <paramref name="serverMechanisms"/> may be empty when the server does
    /// not advertise a mechanism list (IRCv3.1 style <c>sasl</c> capability), in that case the
    /// preference list alone decides.
    /// </summary>
    public static string? Select(
        IReadOnlyList<string> serverMechanisms,
        IReadOnlyList<string>? preferences,
        SaslCredentials credentials,
        IReadOnlySet<string>? alreadyAttempted = null)
    {
        var order = preferences is { Count: > 0 } ? preferences : DefaultPreferences;
        var attempted = alreadyAttempted ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in order)
        {
            var mechanism = candidate.Trim().ToUpperInvariant();

            if (!IsSupported(mechanism) || attempted.Contains(mechanism) || !CanUse(mechanism, credentials))
            {
                continue;
            }

            if (serverMechanisms.Count > 0 &&
                !serverMechanisms.Contains(mechanism, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            return mechanism;
        }

        return null;
    }
}

/// <summary>
/// Drives the <c>AUTHENTICATE</c> exchange including base64 chunking as required by the IRCv3
/// SASL specification (400 byte chunks, <c>+</c> for empty payloads).
/// </summary>
public sealed class SaslSession(ISaslMechanism mechanism)
{
    public const int ChunkSize = 400;

    private readonly StringBuilder _incoming = new();

    public ISaslMechanism Mechanism { get; } = mechanism;

    public string MechanismName => Mechanism.Name;

    public bool IsFinished { get; private set; }

    public bool Succeeded { get; private set; }

    public string? Error { get; private set; }

    /// <summary>Number of AUTHENTICATE lines sent so far, for diagnostics.</summary>
    public int SentLines { get; private set; }

    /// <summary>
    /// Payloads to send right after <c>AUTHENTICATE &lt;mechanism&gt;</c> was acknowledged with an
    /// empty challenge.
    /// </summary>
    public IReadOnlyList<string> CreateInitialPayloads()
    {
        if (!Mechanism.HasInitialResponse)
        {
            return [];
        }

        try
        {
            var response = Mechanism.GetInitialResponse();
            return Encode(response);
        }
        catch (Exception ex)
        {
            Fail(ex.Message);
            return [];
        }
    }

    /// <summary>
    /// Handles the payload of an incoming <c>AUTHENTICATE</c> line. Returns the payload lines to
    /// send back, which is empty while a multi-line challenge is still being received.
    /// </summary>
    public IReadOnlyList<string> HandleChallenge(string payload)
    {
        if (IsFinished)
        {
            return [];
        }

        if (payload == "*")
        {
            Fail("The server aborted the SASL exchange.");
            return [];
        }

        if (payload != "+")
        {
            _incoming.Append(payload);

            // A chunk of exactly 400 characters means the challenge continues on the next line.
            if (payload.Length == ChunkSize)
            {
                return [];
            }
        }

        var encoded = _incoming.ToString();
        _incoming.Clear();

        byte[] challenge;
        try
        {
            challenge = encoded.Length == 0 ? [] : Convert.FromBase64String(encoded);
        }
        catch (FormatException)
        {
            Fail("The server sent an invalid base64 challenge.");
            return [];
        }

        try
        {
            var response = Mechanism.ProcessChallenge(challenge);
            if (Mechanism.IsCompleted && response is null)
            {
                // Nothing left to send, waiting for the numeric result.
                return [];
            }

            return Encode(response);
        }
        catch (Exception ex)
        {
            Fail(ex.Message);
            return ["*"];
        }
    }

    /// <summary>Marks the session as successfully finished (RPL_SASLSUCCESS).</summary>
    public void MarkSucceeded()
    {
        IsFinished = true;
        Succeeded = true;
    }

    public void Fail(string reason)
    {
        IsFinished = true;
        Succeeded = false;
        Error = reason;
    }

    private IReadOnlyList<string> Encode(byte[]? response)
    {
        if (response is null)
        {
            return [];
        }

        var lines = new List<string>();
        if (response.Length == 0)
        {
            lines.Add("+");
        }
        else
        {
            var base64 = Convert.ToBase64String(response);
            for (var offset = 0; offset < base64.Length; offset += ChunkSize)
            {
                lines.Add(base64.Substring(offset, Math.Min(ChunkSize, base64.Length - offset)));
            }

            // A payload whose length is a multiple of the chunk size needs an explicit terminator.
            if (base64.Length % ChunkSize == 0)
            {
                lines.Add("+");
            }
        }

        SentLines += lines.Count;
        return lines;
    }
}
