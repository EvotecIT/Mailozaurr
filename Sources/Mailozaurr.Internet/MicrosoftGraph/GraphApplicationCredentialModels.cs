using System.Security.Cryptography.X509Certificates;

namespace Mailozaurr;

/// <summary>Credentials registered on a Microsoft Graph application.</summary>
public sealed class GraphApplicationCredentials {
    /// <summary>The application object ID, used as the issuer of key rollover proofs.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>The application (client) ID.</summary>
    public string AppId { get; set; } = string.Empty;

    /// <summary>Registered certificates.</summary>
    public IReadOnlyList<GraphApplicationKeyCredential> KeyCredentials { get; set; } = Array.Empty<GraphApplicationKeyCredential>();

    /// <summary>Registered client secrets. Graph never returns their values after creation.</summary>
    public IReadOnlyList<GraphApplicationPasswordCredential> PasswordCredentials { get; set; } = Array.Empty<GraphApplicationPasswordCredential>();
}

/// <summary>A certificate registered on an application.</summary>
public sealed class GraphApplicationKeyCredential {
    /// <summary>The credential ID used by <c>removeKey</c>. This is not the certificate thumbprint.</summary>
    public Guid KeyId { get; set; }

    /// <summary>Display name.</summary>
    public string? DisplayName { get; set; }

    /// <summary>Start of validity.</summary>
    public DateTimeOffset? StartDateTime { get; set; }

    /// <summary>End of validity.</summary>
    public DateTimeOffset? EndDateTime { get; set; }

    /// <summary>Credential type, for example <c>AsymmetricX509Cert</c>.</summary>
    public string? Type { get; set; }

    /// <summary>Credential usage, for example <c>Verify</c>.</summary>
    public string? Usage { get; set; }

    /// <summary>The SHA-1 certificate thumbprint in hexadecimal, when Graph reports it as the custom key identifier.</summary>
    public string? Thumbprint { get; set; }
}

/// <summary>A client secret registered on an application.</summary>
public sealed class GraphApplicationPasswordCredential {
    /// <summary>The credential ID used by <c>removePassword</c>.</summary>
    public Guid KeyId { get; set; }

    /// <summary>Display name.</summary>
    public string? DisplayName { get; set; }

    /// <summary>Start of validity.</summary>
    public DateTimeOffset? StartDateTime { get; set; }

    /// <summary>End of validity.</summary>
    public DateTimeOffset? EndDateTime { get; set; }

    /// <summary>The first characters of the secret, as reported by Graph.</summary>
    public string? Hint { get; set; }

    /// <summary>The secret value. Graph returns it only once, in the <c>addPassword</c> response.</summary>
    public string? SecretText { get; set; }
}

/// <summary>The kind of application credential the renewal worked with.</summary>
public enum GraphApplicationCredentialKind {
    /// <summary>A certificate.</summary>
    Certificate,
    /// <summary>A client secret.</summary>
    Secret
}

/// <summary>Settings shared by application credential rotation.</summary>
public sealed class GraphApplicationCredentialRotationOptions {
    /// <summary>Entra authority host; defaults to the one of <see cref="GraphCredential.Cloud"/>.</summary>
    public Uri? AuthorityHost { get; set; }

    /// <summary>Token scopes; defaults to the Graph application scope of <see cref="GraphCredential.Cloud"/>.</summary>
    public IEnumerable<string>? Scopes { get; set; }

    /// <summary>Optional HTTP pipeline for token requests, passed to <see cref="GraphAuthenticationClient"/>.</summary>
    public Func<Func<HttpRequestMessage>, CancellationToken, Task<HttpResponseMessage>>? AuthenticationSend { get; set; }

    /// <summary>How long to keep trying to sign in with a newly added credential while it replicates. Defaults to two minutes; at most ten.</summary>
    public TimeSpan VerificationTimeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Wait before the first sign-in attempt with a new credential, doubled after each failure up to 30 seconds. Defaults to five seconds.</summary>
    public TimeSpan VerificationDelay { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>Input for adding a certificate to the application that signs in.</summary>
public sealed class GraphCertificateRotationRequest {
    /// <summary>
    /// The application object ID. When omitted it is read from Graph, which needs <c>Application.Read.All</c> or
    /// ownership of the application. Supply it to rotate without directory permissions.
    /// </summary>
    public string? ApplicationObjectId { get; set; }

    /// <summary>A replacement certificate with its private key. When omitted, a self-signed certificate is generated.</summary>
    public X509Certificate2? NewCertificate { get; set; }

    /// <summary>Subject of a generated certificate; defaults to <c>CN=</c> followed by the client ID.</summary>
    public string? Subject { get; set; }

    /// <summary>RSA key size of a generated certificate: 2048, 3072 or 4096. Defaults to 2048.</summary>
    public int KeySize { get; set; } = 2048;

    /// <summary>Validity of a generated certificate. Defaults to 180 days. Tenant policy can impose a shorter maximum.</summary>
    public TimeSpan CertificateLifetime { get; set; } = TimeSpan.FromDays(180);

    /// <summary>Display name of the new key credential; defaults to the certificate subject.</summary>
    public string? DisplayName { get; set; }
}

/// <summary>The outcome of adding a certificate.</summary>
public sealed class GraphCertificateRotationResult {
    /// <summary>The new certificate with its private key. The caller owns, stores and disposes it.</summary>
    public X509Certificate2 Certificate { get; set; } = null!;

    /// <summary>The Graph credential ID of the new certificate; keep it to remove the certificate later.</summary>
    public Guid KeyId { get; set; }

    /// <summary>The application object ID used for the proof.</summary>
    public string ApplicationObjectId { get; set; } = string.Empty;

    /// <summary>
    /// <c>true</c> when a token was acquired with the new certificate. When <c>false</c> the certificate is still
    /// registered: store it, keep using the previous credential and verify again later.
    /// </summary>
    public bool Verified { get; set; }
}

/// <summary>Input for adding a client secret to the application.</summary>
public sealed class GraphSecretRotationRequest {
    /// <summary>Display name of the new secret.</summary>
    public string? DisplayName { get; set; }

    /// <summary>Validity of the new secret. Defaults to 180 days. Tenant policy can impose a shorter maximum.</summary>
    public TimeSpan SecretLifetime { get; set; } = TimeSpan.FromDays(180);
}

/// <summary>The outcome of adding a client secret.</summary>
public sealed class GraphSecretRotationResult {
    /// <summary>The new secret, returned once. Store it before doing anything else.</summary>
    public string SecretText { get; set; } = string.Empty;

    /// <summary>The Graph credential ID of the new secret; keep it to remove the secret later.</summary>
    public Guid KeyId { get; set; }

    /// <summary>End of the new secret's validity.</summary>
    public DateTimeOffset? EndDateTime { get; set; }

    /// <summary>
    /// <c>true</c> when a token was acquired with the new secret. When <c>false</c> the secret is still registered:
    /// store it, keep using the previous credential and verify again later.
    /// </summary>
    public bool Verified { get; set; }
}

/// <summary>Input for <see cref="GraphApplicationCredentialRotation.RenewIfDueAsync"/>.</summary>
public sealed class GraphCredentialRenewalRequest {
    /// <summary>Renew when the current credential has less than this left. Defaults to 30 days.</summary>
    public TimeSpan RenewBefore { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Certificate settings, used when the current credential is a certificate.</summary>
    public GraphCertificateRotationRequest Certificate { get; set; } = new();

    /// <summary>Secret settings, used when the current credential is a client secret.</summary>
    public GraphSecretRotationRequest Secret { get; set; } = new();

    /// <summary>
    /// Expiry of the current client secret, when the host recorded it. Lets the not-due check run without calling Graph.
    /// </summary>
    public DateTimeOffset? CurrentSecretExpiresOn { get; set; }

    /// <summary>Credential ID of the current client secret, used to find its expiry in Graph.</summary>
    public Guid? CurrentSecretKeyId { get; set; }
}

/// <summary>The outcome of <see cref="GraphApplicationCredentialRotation.RenewIfDueAsync"/>.</summary>
public sealed class GraphCredentialRenewalResult {
    /// <summary>The kind of the current credential.</summary>
    public GraphApplicationCredentialKind Kind { get; set; }

    /// <summary>When the current credential expires.</summary>
    public DateTimeOffset CurrentExpiresOn { get; set; }

    /// <summary><c>true</c> when a new credential was added. Nothing was removed either way.</summary>
    public bool Renewed { get; set; }

    /// <summary>The new certificate, when one was added.</summary>
    public GraphCertificateRotationResult? Certificate { get; set; }

    /// <summary>The new secret, when one was added.</summary>
    public GraphSecretRotationResult? Secret { get; set; }
}
