using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace CIrc.Core.Sasl;

/// <summary>
/// SCRAM (RFC 5802 / RFC 7677) for SHA-1, SHA-256 and SHA-512 without channel binding.
/// </summary>
public sealed class ScramMechanism : ISaslMechanism
{
    public const string Sha256 = "SCRAM-SHA-256";
    public const string Sha512 = "SCRAM-SHA-512";
    public const string Sha1 = "SCRAM-SHA-1";

    private readonly SaslCredentials _credentials;
    private readonly HashAlgorithmName _hashAlgorithm;
    private readonly int _hashLength;
    private readonly string _clientNonce;
    private string _clientFirstMessageBare = string.Empty;
    private byte[]? _serverSignature;
    private State _state = State.Initial;

    private enum State
    {
        Initial,
        WaitingForServerFirst,
        WaitingForServerFinal,
        Completed,
    }

    public ScramMechanism(string mechanismName, SaslCredentials credentials, string? nonceOverride = null)
    {
        Name = mechanismName.ToUpperInvariant();
        _credentials = credentials;
        (_hashAlgorithm, _hashLength) = Name switch
        {
            Sha512 => (HashAlgorithmName.SHA512, 64),
            Sha256 => (HashAlgorithmName.SHA256, 32),
            Sha1 => (HashAlgorithmName.SHA1, 20),
            _ => throw new NotSupportedException($"Unsupported SCRAM mechanism: {mechanismName}"),
        };

        _clientNonce = nonceOverride ?? GenerateNonce();
    }

    public string Name { get; }

    public bool IsCompleted => _state == State.Completed;

    public bool HasInitialResponse => true;

    /// <summary>Number of iterations requested by the server, for diagnostics.</summary>
    public int Iterations { get; private set; }

    public static bool IsScram(string mechanism) =>
        mechanism.StartsWith("SCRAM-", StringComparison.OrdinalIgnoreCase);

    public static bool IsSupported(string mechanism) =>
        mechanism.Equals(Sha256, StringComparison.OrdinalIgnoreCase) ||
        mechanism.Equals(Sha512, StringComparison.OrdinalIgnoreCase) ||
        mechanism.Equals(Sha1, StringComparison.OrdinalIgnoreCase);

    private static string GenerateNonce()
    {
        var bytes = RandomNumberGenerator.GetBytes(24);
        return Convert.ToBase64String(bytes).Replace(",", string.Empty, StringComparison.Ordinal);
    }

    public byte[]? GetInitialResponse()
    {
        var username = EscapeUsername(SaslPrep.PrepareOrOriginal(_credentials.Username ?? string.Empty));
        _clientFirstMessageBare = $"n={username},r={_clientNonce}";
        _state = State.WaitingForServerFirst;

        // "n,," = no channel binding, no authzid.
        var authzid = string.IsNullOrEmpty(_credentials.AuthorizationId)
            ? string.Empty
            : "a=" + EscapeUsername(_credentials.AuthorizationId);

        return Encoding.UTF8.GetBytes($"n,{authzid},{_clientFirstMessageBare}");
    }

    public byte[]? ProcessChallenge(ReadOnlySpan<byte> challenge)
    {
        var text = Encoding.UTF8.GetString(challenge);

        switch (_state)
        {
            case State.Initial:
                return GetInitialResponse();

            case State.WaitingForServerFirst:
                return BuildClientFinal(text);

            case State.WaitingForServerFinal:
                VerifyServerFinal(text);
                return null;

            default:
                return null;
        }
    }

    private byte[] BuildClientFinal(string serverFirstMessage)
    {
        var attributes = ParseAttributes(serverFirstMessage);

        if (attributes.TryGetValue('e', out var serverError))
        {
            throw new SaslException($"SCRAM server error: {serverError}");
        }

        if (!attributes.TryGetValue('r', out var serverNonce) ||
            !attributes.TryGetValue('s', out var saltBase64) ||
            !attributes.TryGetValue('i', out var iterationsText))
        {
            throw new SaslException("Malformed SCRAM server-first message.");
        }

        if (!serverNonce.StartsWith(_clientNonce, StringComparison.Ordinal))
        {
            throw new SaslException("SCRAM server nonce does not contain the client nonce.");
        }

        if (!int.TryParse(iterationsText, CultureInfo.InvariantCulture, out var iterations) || iterations <= 0)
        {
            throw new SaslException("Invalid SCRAM iteration count.");
        }

        Iterations = iterations;
        var salt = Convert.FromBase64String(saltBase64);
        var password = SaslPrep.PrepareOrOriginal(_credentials.Password ?? string.Empty);

        var saltedPassword = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            _hashAlgorithm,
            _hashLength);

        var clientKey = Hmac(saltedPassword, "Client Key");
        var storedKey = Hash(clientKey);

        // gs2-header "n,," base64 encoded, no channel binding data.
        var channelBinding = Convert.ToBase64String(Encoding.UTF8.GetBytes("n,,"));
        var clientFinalWithoutProof = $"c={channelBinding},r={serverNonce}";
        var authMessage = $"{_clientFirstMessageBare},{serverFirstMessage},{clientFinalWithoutProof}";
        var authMessageBytes = Encoding.UTF8.GetBytes(authMessage);

        var clientSignature = Hmac(storedKey, authMessageBytes);
        var clientProof = new byte[clientKey.Length];
        for (var i = 0; i < clientProof.Length; i++)
        {
            clientProof[i] = (byte)(clientKey[i] ^ clientSignature[i]);
        }

        var serverKey = Hmac(saltedPassword, "Server Key");
        _serverSignature = Hmac(serverKey, authMessageBytes);
        _state = State.WaitingForServerFinal;

        return Encoding.UTF8.GetBytes($"{clientFinalWithoutProof},p={Convert.ToBase64String(clientProof)}");
    }

    private void VerifyServerFinal(string serverFinalMessage)
    {
        var attributes = ParseAttributes(serverFinalMessage);

        if (attributes.TryGetValue('e', out var error))
        {
            throw new SaslException($"SCRAM authentication failed: {error}");
        }

        if (!attributes.TryGetValue('v', out var verifier))
        {
            throw new SaslException("Missing SCRAM server verifier.");
        }

        var expected = _serverSignature ?? throw new SaslException("SCRAM state error: no server signature.");
        var actual = Convert.FromBase64String(verifier);

        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
        {
            throw new SaslException("SCRAM server signature mismatch, the server could not prove knowledge of the password.");
        }

        _state = State.Completed;
    }

    private byte[] Hash(byte[] data) => _hashAlgorithm.Name switch
    {
        nameof(HashAlgorithmName.SHA512) => SHA512.HashData(data),
        nameof(HashAlgorithmName.SHA256) => SHA256.HashData(data),
        _ => SHA1.HashData(data),
    };

    private byte[] Hmac(byte[] key, string data) => Hmac(key, Encoding.UTF8.GetBytes(data));

    private byte[] Hmac(byte[] key, byte[] data) => _hashAlgorithm.Name switch
    {
        nameof(HashAlgorithmName.SHA512) => HMACSHA512.HashData(key, data),
        nameof(HashAlgorithmName.SHA256) => HMACSHA256.HashData(key, data),
        _ => HMACSHA1.HashData(key, data),
    };

    private static string EscapeUsername(string username) => username
        .Replace("=", "=3D", StringComparison.Ordinal)
        .Replace(",", "=2C", StringComparison.Ordinal);

    private static Dictionary<char, string> ParseAttributes(string message)
    {
        var result = new Dictionary<char, string>();
        foreach (var part in message.Split(','))
        {
            if (part.Length >= 2 && part[1] == '=')
            {
                result[part[0]] = part[2..];
            }
        }

        return result;
    }
}

public sealed class SaslException(string message) : Exception(message);
