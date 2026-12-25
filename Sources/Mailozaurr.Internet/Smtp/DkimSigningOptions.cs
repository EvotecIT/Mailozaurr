using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.OpenSsl;
using System.Runtime.CompilerServices;

namespace Mailozaurr;

/// <summary>
/// Settings and private key used to add a DKIM signature to mail sent over SMTP.
/// </summary>
/// <remarks>
/// The key is kept in memory only. It is never logged and is not stored with queued messages,
/// which are signed before they are queued.
/// </remarks>
public sealed class DkimSigningOptions {
    private const int MinimumRsaKeyBits = 1024;

    private static readonly string[] DefaultHeaders = {
        "From", "Sender", "Reply-To", "To", "Cc", "Subject", "Date", "Message-Id", "In-Reply-To", "References",
        "MIME-Version", "Content-Type", "Content-Transfer-Encoding", "List-Unsubscribe", "List-Unsubscribe-Post"
    };

    // Headers that are always signed when the message has them. RFC 8058 requires the unsubscribe pair.
    private static readonly string[] RequiredHeaders = { "From", "List-Unsubscribe", "List-Unsubscribe-Post" };

    // Headers that are added, removed or rewritten in transit and therefore cannot be signed.
    private static readonly HashSet<string> UnsignableHeaders = new(StringComparer.OrdinalIgnoreCase) {
        "Bcc", "Comments", "DKIM-Signature", "Keywords", "Received", "Resent-Bcc", "Return-Path"
    };

    private readonly DkimSigner _signer;
    private readonly ConditionalWeakTable<MimeMessage, Header> _added = new();
    private readonly object _sync = new();

    /// <summary>Initializes DKIM signing from PEM text.</summary>
    /// <param name="domain">Signing domain (the <c>d=</c> tag).</param>
    /// <param name="selector">Selector under which the public key is published (the <c>s=</c> tag).</param>
    /// <param name="privateKeyPem">Unencrypted PEM private key, RSA (1024 bits or more) or Ed25519.</param>
    /// <param name="signedHeaders">Headers to sign instead of the default set. From and the unsubscribe headers are always signed.</param>
    public DkimSigningOptions(string domain, string selector, string privateKeyPem, IEnumerable<string>? signedHeaders = null) {
        Domain = ValidateName(domain, nameof(domain));
        Selector = ValidateName(selector, nameof(selector));
        SignedHeaders = ResolveHeaders(signedHeaders);
        var key = ReadPrivateKey(privateKeyPem);
        var algorithm = key is Ed25519PrivateKeyParameters
            ? DkimSignatureAlgorithm.Ed25519Sha256
            : DkimSignatureAlgorithm.RsaSha256;
        _signer = new DkimSigner(key, Domain, Selector, algorithm) {
            HeaderCanonicalizationAlgorithm = DkimCanonicalizationAlgorithm.Relaxed,
            BodyCanonicalizationAlgorithm = DkimCanonicalizationAlgorithm.Relaxed
        };
    }

    /// <summary>Signing domain.</summary>
    public string Domain { get; }

    /// <summary>Selector of the published public key.</summary>
    public string Selector { get; }

    /// <summary>Headers covered by the signature when they are present on the message.</summary>
    public IReadOnlyList<string> SignedHeaders { get; }

    /// <summary>Initializes DKIM signing from a PEM private key file.</summary>
    /// <param name="domain">Signing domain.</param>
    /// <param name="selector">Selector under which the public key is published.</param>
    /// <param name="privateKeyPath">Path to an unencrypted PEM private key.</param>
    /// <param name="signedHeaders">Headers to sign instead of the default set.</param>
    public static DkimSigningOptions FromFile(string domain, string selector, string privateKeyPath, IEnumerable<string>? signedHeaders = null) {
        if (string.IsNullOrWhiteSpace(privateKeyPath)) {
            throw new ArgumentException("A DKIM private key path is required.", nameof(privateKeyPath));
        }

        return new DkimSigningOptions(domain, selector, File.ReadAllText(privateKeyPath), signedHeaders);
    }

    /// <summary>
    /// Signs the message, replacing a signature previously added by this instance.
    /// </summary>
    /// <remarks>
    /// Call this after every other change to the message, including S/MIME or PGP processing.
    /// The body is converted to 7-bit safe encodings first so that the server cannot force a re-encoding.
    /// </remarks>
    /// <param name="message">Message to sign.</param>
    public void Sign(MimeMessage message) {
        if (message == null) {
            throw new ArgumentNullException(nameof(message));
        }

        if (message.From.Count == 0) {
            throw new InvalidOperationException("DKIM signing requires a From address.");
        }

        lock (_sync) {
            if (_added.TryGetValue(message, out var previous)) {
                message.Headers.Remove(previous);
                _added.Remove(message);
            }

            if (message.Body != null && message.MimeVersion == null) {
                message.MimeVersion = new Version(1, 0);
            }

            message.Prepare(EncodingConstraint.SevenBit);
            var present = SignedHeaders.Where(name => name.Equals("From", StringComparison.OrdinalIgnoreCase) ||
                message.Headers.Contains(name) || message.Body?.Headers.Contains(name) == true).ToList();
            _signer.Sign(message, present);
            _added.Add(message, message.Headers[message.Headers.IndexOf(HeaderId.DkimSignature)]);
        }
    }

    private static string ValidateName(string value, string parameterName) {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed!.Any(c => c <= ' ' || c > '~' || c == ';' || c == '=')) {
            throw new ArgumentException($"DKIM {parameterName} must be a non-empty ASCII name without spaces.", parameterName);
        }

        return trimmed!;
    }

    private static IReadOnlyList<string> ResolveHeaders(IEnumerable<string>? signedHeaders) {
        var requested = signedHeaders?.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()).ToArray();
        if (requested == null || requested.Length == 0) {
            return Array.AsReadOnly(DefaultHeaders);
        }

        var unsignable = requested.FirstOrDefault(UnsignableHeaders.Contains);
        if (unsignable != null) {
            throw new ArgumentException($"The {unsignable} header cannot be DKIM signed.", nameof(signedHeaders));
        }

        return Array.AsReadOnly(RequiredHeaders.Concat(requested).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    private static AsymmetricKeyParameter ReadPrivateKey(string privateKeyPem) {
        if (string.IsNullOrWhiteSpace(privateKeyPem)) {
            throw new ArgumentException("A DKIM private key is required.", nameof(privateKeyPem));
        }

        object? parsed;
        try {
            using var reader = new StringReader(privateKeyPem);
            parsed = new PemReader(reader).ReadObject();
        } catch (Exception) {
            // Parser messages can quote key material, so they are not forwarded.
            throw new ArgumentException("The DKIM private key is not a readable unencrypted PEM key.", nameof(privateKeyPem));
        }

        var key = parsed is AsymmetricCipherKeyPair pair ? pair.Private : parsed as AsymmetricKeyParameter;
        if (key is RsaKeyParameters { IsPrivate: true } rsa) {
            if (rsa.Modulus.BitLength < MinimumRsaKeyBits) {
                throw new ArgumentException($"DKIM RSA keys must have at least {MinimumRsaKeyBits} bits.", nameof(privateKeyPem));
            }

            return rsa;
        }

        if (key is Ed25519PrivateKeyParameters) {
            return key;
        }

        throw new ArgumentException("DKIM signing requires an RSA or Ed25519 private key in PEM format.", nameof(privateKeyPem));
    }
}
