using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Mailozaurr;

/// <summary>Creates the proof of possession that Microsoft Graph requires for application <c>addKey</c> and <c>removeKey</c>.</summary>
/// <remarks>
/// The proof is an RS256 JSON Web Token signed with a certificate that is currently registered on the same application.
/// Its audience is the Azure AD Graph application ID and its issuer is the application's object ID, not its client ID.
/// The proof is a short-lived bearer of authority: never log or persist it.
/// </remarks>
public static class GraphApplicationKeyProof {
    /// <summary>The audience Microsoft Graph requires in key rollover proofs.</summary>
    public const string Audience = "00000002-0000-0000-c000-000000000000";

    /// <summary>The longest lifetime Microsoft Graph accepts for a proof.</summary>
    public static readonly TimeSpan MaximumLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Signs a key rollover proof.</summary>
    /// <param name="signingCertificate">A currently valid certificate of the application with an accessible RSA private key. It stays caller-owned.</param>
    /// <param name="applicationObjectId">The application object ID (the <c>id</c> of the application, not its <c>appId</c>).</param>
    /// <param name="notBefore">Start of the proof's validity; defaults to the current UTC time.</param>
    /// <param name="lifetime">
    /// Validity period, greater than zero and at most ten minutes. Defaults to ten minutes, or to the signing
    /// certificate's remaining validity when that is shorter, so a certificate about to expire can still sign.
    /// </param>
    /// <returns>The compact JWT.</returns>
    public static string Create(X509Certificate2 signingCertificate, string applicationObjectId, DateTimeOffset? notBefore = null, TimeSpan? lifetime = null) {
        if (signingCertificate == null) throw new ArgumentNullException(nameof(signingCertificate));
        string objectId = GraphApplicationIdentifiers.NormalizeGuid(applicationObjectId, nameof(applicationObjectId));
        DateTimeOffset start = (notBefore ?? DateTimeOffset.UtcNow).ToUniversalTime();
        TimeSpan validity;
        if (lifetime.HasValue) {
            validity = lifetime.Value;
            if (validity <= TimeSpan.Zero || validity > MaximumLifetime) {
                throw new ArgumentOutOfRangeException(nameof(lifetime), "A key proof must be valid for more than zero and at most ten minutes.");
            }
        } else {
            // JWT times are whole seconds; round the certificate's remaining validity down so exp never passes NotAfter.
            long remainingSeconds = new DateTimeOffset(signingCertificate.NotAfter.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeSeconds() - start.ToUnixTimeSeconds();
            if (remainingSeconds <= 0) throw new InvalidOperationException("The signing certificate has expired.");
            validity = TimeSpan.FromSeconds(Math.Min(remainingSeconds, (long)MaximumLifetime.TotalSeconds));
            start = DateTimeOffset.FromUnixTimeSeconds(start.ToUnixTimeSeconds());
        }
        DateTimeOffset end = start.Add(validity);
        if (end.UtcDateTime > signingCertificate.NotAfter.ToUniversalTime() || start.UtcDateTime < signingCertificate.NotBefore.ToUniversalTime()) {
            throw new InvalidOperationException("The signing certificate is not valid for the whole proof lifetime.");
        }

        using RSA rsa = signingCertificate.GetRSAPrivateKey()
            ?? throw new InvalidOperationException("The signing certificate has no accessible RSA private key.");

        byte[] header = WriteJson(writer => {
            writer.WriteString("alg", "RS256");
            writer.WriteString("typ", "JWT");
            writer.WriteString("x5t", Base64Url(signingCertificate.GetCertHash()));
        });
        byte[] payload = WriteJson(writer => {
            writer.WriteString("aud", Audience);
            writer.WriteString("iss", objectId);
            writer.WriteNumber("nbf", start.ToUnixTimeSeconds());
            writer.WriteNumber("exp", end.ToUnixTimeSeconds());
        });
        string signingInput = Base64Url(header) + "." + Base64Url(payload);
        byte[] signature = rsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return signingInput + "." + Base64Url(signature);
    }

    private static byte[] WriteJson(Action<Utf8JsonWriter> write) {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    private static string Base64Url(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

internal static class GraphApplicationIdentifiers {
    internal static string NormalizeGuid(string? value, string parameterName) {
        if (string.IsNullOrWhiteSpace(value) || !Guid.TryParse(value!.Trim(), out Guid parsed) || parsed == Guid.Empty) {
            throw new ArgumentException("A non-empty GUID is required.", parameterName);
        }
        return parsed.ToString("D");
    }
}
