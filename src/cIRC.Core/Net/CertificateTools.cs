using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CIrc.Core.Net;

/// <summary>
/// TLS helpers: loading client certificates for SASL EXTERNAL / CertFP and fingerprint pinning.
/// </summary>
public static class CertificateTools
{
    /// <summary>
    /// Loads a client certificate from a PKCS#12 (.pfx/.p12) or PEM file. For PEM the private key
    /// may either be contained in the same file or in a sibling file passed as <paramref name="keyPath"/>.
    /// </summary>
    public static X509Certificate2? LoadClientCertificate(string? path, string? password = null, string? keyPath = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".pfx" or ".p12")
        {
            return X509CertificateLoader.LoadPkcs12FromFile(
                path,
                password,
                X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
        }

        var certificate = string.IsNullOrWhiteSpace(keyPath) || !File.Exists(keyPath)
            ? X509Certificate2.CreateFromPemFile(path)
            : X509Certificate2.CreateFromPemFile(path, keyPath);

        // On Windows an ephemeral key cannot be used for TLS authentication directly, so the
        // certificate is round-tripped through a PKCS#12 blob.
        if (OperatingSystem.IsWindows())
        {
            var exported = certificate.Export(X509ContentType.Pkcs12);
            certificate.Dispose();
            return X509CertificateLoader.LoadPkcs12(exported, null, X509KeyStorageFlags.EphemeralKeySet);
        }

        return certificate;
    }

    /// <summary>SHA-256 fingerprint in lower case hex without separators.</summary>
    public static string GetSha256Fingerprint(X509Certificate certificate)
    {
        var raw = certificate.GetRawCertData();
        return Convert.ToHexStringLower(SHA256.HashData(raw));
    }

    public static string GetSha512Fingerprint(X509Certificate certificate) =>
        Convert.ToHexStringLower(SHA512.HashData(certificate.GetRawCertData()));

    public static string NormaliseFingerprint(string fingerprint) =>
        fingerprint.Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Trim()
            .ToLowerInvariant();

    /// <summary>
    /// Builds a validation callback honouring optional fingerprint pinning and relaxed validation.
    /// </summary>
    public static RemoteCertificateValidationCallback CreateValidationCallback(
        string? pinnedFingerprint,
        bool acceptInvalidCertificates,
        Action<string>? onDiagnostic = null,
        Action<string>? onFingerprintSeen = null)
    {
        var pinned = string.IsNullOrWhiteSpace(pinnedFingerprint) ? null : NormaliseFingerprint(pinnedFingerprint);

        return (_, certificate, chain, errors) =>
        {
            if (certificate is null)
            {
                return false;
            }

            var fingerprint = GetSha256Fingerprint(certificate);
            onFingerprintSeen?.Invoke(fingerprint);

            if (pinned is not null)
            {
                var matches = string.Equals(fingerprint, pinned, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(GetSha512Fingerprint(certificate), pinned, StringComparison.OrdinalIgnoreCase);
                if (!matches)
                {
                    onDiagnostic?.Invoke($"Certificate fingerprint mismatch (got {fingerprint}).");
                }

                return matches;
            }

            if (errors == SslPolicyErrors.None)
            {
                return true;
            }

            onDiagnostic?.Invoke($"TLS validation problem: {errors}{DescribeChain(chain)}");
            return acceptInvalidCertificates;
        };

        static string DescribeChain(X509Chain? chain)
        {
            if (chain?.ChainStatus is not { Length: > 0 })
            {
                return string.Empty;
            }

            return " (" + string.Join(", ", chain.ChainStatus.Select(s => s.Status.ToString())) + ")";
        }
    }
}
