using System.Text;

namespace CIrc.Core.Sasl;

/// <summary>
/// Credentials handed to a SASL mechanism.
/// </summary>
public sealed class SaslCredentials
{
    public string? Username { get; set; }

    public string? Password { get; set; }

    /// <summary>Optional authorisation identity (SASL authzid).</summary>
    public string? AuthorizationId { get; set; }

    /// <summary>True when a TLS client certificate is available, required by EXTERNAL.</summary>
    public bool HasClientCertificate { get; set; }

    public bool HasPassword => !string.IsNullOrEmpty(Password);

    public bool HasUsername => !string.IsNullOrEmpty(Username);
}

/// <summary>
/// A SASL authentication mechanism.
/// </summary>
public interface ISaslMechanism
{
    /// <summary>Mechanism name as used in <c>AUTHENTICATE &lt;name&gt;</c>.</summary>
    string Name { get; }

    /// <summary>True once the exchange finished successfully from the client's point of view.</summary>
    bool IsCompleted { get; }

    /// <summary>True when the mechanism sends data before receiving a server challenge.</summary>
    bool HasInitialResponse { get; }

    /// <summary>The initial client response, or null when the server speaks first.</summary>
    byte[]? GetInitialResponse();

    /// <summary>
    /// Processes a decoded server challenge and returns the response to send, or null when
    /// nothing has to be sent.
    /// </summary>
    byte[]? ProcessChallenge(ReadOnlySpan<byte> challenge);
}

/// <summary>
/// SASL PLAIN (RFC 4616): <c>authzid \0 authcid \0 password</c>.
/// </summary>
public sealed class PlainMechanism(SaslCredentials credentials) : ISaslMechanism
{
    public const string MechanismName = "PLAIN";

    public string Name => MechanismName;

    public bool IsCompleted { get; private set; }

    public bool HasInitialResponse => true;

    public byte[]? GetInitialResponse()
    {
        var authzid = credentials.AuthorizationId ?? string.Empty;
        var authcid = SaslPrep.PrepareOrOriginal(credentials.Username ?? string.Empty);
        var password = SaslPrep.PrepareOrOriginal(credentials.Password ?? string.Empty);

        IsCompleted = true;
        return Encoding.UTF8.GetBytes($"{authzid}\0{authcid}\0{password}");
    }

    public byte[]? ProcessChallenge(ReadOnlySpan<byte> challenge)
    {
        // The server sends an empty challenge; the response is the initial one.
        return IsCompleted ? null : GetInitialResponse();
    }
}

/// <summary>
/// SASL EXTERNAL (RFC 4422 appendix A): authentication via the TLS client certificate (CertFP).
/// </summary>
public sealed class ExternalMechanism(SaslCredentials credentials) : ISaslMechanism
{
    public const string MechanismName = "EXTERNAL";

    public string Name => MechanismName;

    public bool IsCompleted { get; private set; }

    public bool HasInitialResponse => true;

    public byte[]? GetInitialResponse()
    {
        IsCompleted = true;
        var authzid = credentials.AuthorizationId;
        return string.IsNullOrEmpty(authzid) ? [] : Encoding.UTF8.GetBytes(authzid);
    }

    public byte[]? ProcessChallenge(ReadOnlySpan<byte> challenge) => IsCompleted ? null : GetInitialResponse();
}
