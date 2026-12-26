using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Mailozaurr;

/// <summary>Renews the certificate or client secret a Graph application signs in with.</summary>
/// <remarks>
/// <para>
/// Each call signs in with the current credential, adds a new credential to the same application, and then signs in
/// with the new credential to confirm Entra accepts it. Previous credentials are never removed automatically: call
/// <see cref="RemoveCertificateAsync"/> or <see cref="RemoveSecretAsync"/> after the overlap the host needs.
/// </para>
/// <para>
/// Scheduling, storing the new credential and alerting stay with the host. Adding a credential is never retried;
/// when a call fails with a timeout or connection error, read the application's credentials before trying again.
/// </para>
/// </remarks>
public sealed class GraphApplicationCredentialRotation {
    private static readonly TimeSpan MaximumVerificationTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan MaximumVerificationDelay = TimeSpan.FromSeconds(30);
    private readonly HttpClient _graphClient;
    private readonly GraphApplicationCredentialRotationOptions _options;

    /// <summary>Creates a rotation helper.</summary>
    /// <param name="graphClient">
    /// A caller-owned client for Microsoft Graph requests. Its base address defaults to the Graph v1.0 endpoint. Do not
    /// add a handler that retries POST requests, which could register duplicate credentials.
    /// </param>
    /// <param name="options">Authority, scopes and verification timing.</param>
    public GraphApplicationCredentialRotation(HttpClient graphClient, GraphApplicationCredentialRotationOptions? options = null) {
        _graphClient = graphClient ?? throw new ArgumentNullException(nameof(graphClient));
        _options = options ?? new GraphApplicationCredentialRotationOptions();
        if (_options.VerificationTimeout < TimeSpan.Zero || _options.VerificationTimeout > MaximumVerificationTimeout) {
            throw new ArgumentOutOfRangeException(nameof(options), "VerificationTimeout must be between zero and ten minutes.");
        }
        if (_options.VerificationDelay < TimeSpan.Zero || _options.VerificationDelay > MaximumVerificationDelay) {
            throw new ArgumentOutOfRangeException(nameof(options), "VerificationDelay must be between zero and 30 seconds.");
        }
    }

    /// <summary>Reads the application's certificates and secrets, signing in with <paramref name="current"/>.</summary>
    /// <remarks>Requires <c>Application.Read.All</c>, or <c>Application.ReadWrite.OwnedBy</c> when the application owns itself.</remarks>
    public async Task<GraphApplicationCredentials> GetCredentialsAsync(GraphCredential current, CancellationToken cancellationToken = default) {
        using GraphApiClient graph = await CreateGraphClientAsync(current, cancellationToken).ConfigureAwait(false);
        return await graph.GetApplicationCredentialsAsync(current.ClientId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Adds a certificate to the application using a proof signed by the current certificate.</summary>
    /// <remarks>
    /// Needs no directory permissions when <see cref="GraphCertificateRotationRequest.ApplicationObjectId"/> is supplied.
    /// The previous certificate stays registered.
    /// </remarks>
    /// <param name="current">The current certificate credential, which must still be valid.</param>
    /// <param name="request">Replacement certificate settings; defaults generate a 2048-bit, 180-day certificate.</param>
    /// <param name="cancellationToken">
    /// Cancels sign-in and the request. Once the certificate is registered, cancellation only ends verification and the
    /// result is returned with <see cref="GraphCertificateRotationResult.Verified"/> set to <c>false</c>.
    /// </param>
    public async Task<GraphCertificateRotationResult> RotateCertificateAsync(GraphCredential current, GraphCertificateRotationRequest? request = null,
        CancellationToken cancellationToken = default) {
        ValidateIdentity(current);
        request ??= new GraphCertificateRotationRequest();
        using CertificateLease currentCertificate = LoadCertificate(current);
        X509Certificate2 newCertificate = request.NewCertificate ?? CreateSelfSignedCertificate(
            string.IsNullOrWhiteSpace(request.Subject) ? "CN=" + current.ClientId.Trim() : request.Subject!, request.KeySize, request.CertificateLifetime);
        bool generated = request.NewCertificate == null;
        GraphApplicationKeyCredential key;
        string objectId;
        try {
            ValidateReplacement(newCertificate, currentCertificate.Certificate);
            using GraphApiClient graph = await CreateGraphClientAsync(current, cancellationToken).ConfigureAwait(false);
            objectId = await ResolveObjectIdAsync(graph, current.ClientId, request.ApplicationObjectId, cancellationToken).ConfigureAwait(false);
            key = await graph.AddApplicationKeyAsync(current.ClientId, objectId, newCertificate,
                currentCertificate.Certificate, request.DisplayName, cancellationToken).ConfigureAwait(false);
        } catch {
            if (generated) newCertificate.Dispose();
            throw;
        }
        // The certificate is registered from here on, so the caller always gets it back.
        bool verified = await VerifyAsync(new GraphCredential {
            ClientId = current.ClientId, DirectoryId = current.DirectoryId, Certificate = newCertificate, Cloud = current.Cloud
        }, cancellationToken).ConfigureAwait(false);
        return new GraphCertificateRotationResult {
            Certificate = newCertificate, KeyId = key.KeyId, ApplicationObjectId = objectId, Verified = verified
        };
    }

    /// <summary>Removes a certificate, signing in and signing the proof with a certificate that stays registered.</summary>
    /// <param name="remaining">The certificate credential that remains in use, normally the new one.</param>
    /// <param name="keyId">The key ID of the certificate to remove.</param>
    /// <param name="applicationObjectId">The application object ID; read from Graph when omitted, which needs read permission.</param>
    /// <param name="cancellationToken">Cancels sign-in and the request.</param>
    public async Task RemoveCertificateAsync(GraphCredential remaining, Guid keyId, string? applicationObjectId = null,
        CancellationToken cancellationToken = default) {
        ValidateIdentity(remaining);
        if (keyId == Guid.Empty) throw new ArgumentException("A key ID is required.", nameof(keyId));
        using CertificateLease certificate = LoadCertificate(remaining);
        using GraphApiClient graph = await CreateGraphClientAsync(remaining, cancellationToken).ConfigureAwait(false);
        string objectId = await ResolveObjectIdAsync(graph, remaining.ClientId, applicationObjectId, cancellationToken).ConfigureAwait(false);
        await graph.RemoveApplicationKeyAsync(remaining.ClientId, objectId, keyId, certificate.Certificate, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Adds a client secret to the application.</summary>
    /// <remarks>
    /// Requires <c>Application.ReadWrite.OwnedBy</c> with the application's service principal as an owner of its own
    /// application, or <c>Application.ReadWrite.All</c>, granted by an administrator. The previous secret stays registered.
    /// </remarks>
    /// <param name="current">The current credential (secret or certificate).</param>
    /// <param name="request">Secret settings; defaults to a 180-day secret.</param>
    /// <param name="cancellationToken">
    /// Cancels sign-in and the request. Once the secret is added, cancellation only ends verification and the result
    /// is returned with <see cref="GraphSecretRotationResult.Verified"/> set to <c>false</c>.
    /// </param>
    public async Task<GraphSecretRotationResult> RotateSecretAsync(GraphCredential current, GraphSecretRotationRequest? request = null,
        CancellationToken cancellationToken = default) {
        ValidateIdentity(current);
        request ??= new GraphSecretRotationRequest();
        if (request.SecretLifetime <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(request), "SecretLifetime must be positive.");
        using GraphApiClient graph = await CreateGraphClientAsync(current, cancellationToken).ConfigureAwait(false);
        GraphApplicationPasswordCredential password = await graph.AddApplicationPasswordAsync(current.ClientId, request.DisplayName,
            DateTimeOffset.UtcNow.Add(request.SecretLifetime), cancellationToken).ConfigureAwait(false);
        var result = new GraphSecretRotationResult {
            SecretText = password.SecretText!, KeyId = password.KeyId, EndDateTime = password.EndDateTime
        };
        result.Verified = await VerifyAsync(new GraphCredential {
            ClientId = current.ClientId, DirectoryId = current.DirectoryId, ClientSecret = result.SecretText, Cloud = current.Cloud
        }, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>Removes a client secret. Needs the same permissions as <see cref="RotateSecretAsync"/>.</summary>
    /// <param name="remaining">A credential that stays registered, normally the new secret.</param>
    /// <param name="keyId">The key ID of the secret to remove.</param>
    /// <param name="cancellationToken">Cancels sign-in and the request.</param>
    public async Task RemoveSecretAsync(GraphCredential remaining, Guid keyId, CancellationToken cancellationToken = default) {
        ValidateIdentity(remaining);
        if (keyId == Guid.Empty) throw new ArgumentException("A key ID is required.", nameof(keyId));
        using GraphApiClient graph = await CreateGraphClientAsync(remaining, cancellationToken).ConfigureAwait(false);
        await graph.RemoveApplicationPasswordAsync(remaining.ClientId, keyId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Adds a new certificate or secret when the current one expires within the lead time.</summary>
    /// <remarks>
    /// Safe to call on a schedule: when the credential is not due, nothing is sent for certificates or for secrets
    /// whose expiry is supplied. A certificate credential rotates the certificate; a secret credential rotates the
    /// secret. Nothing is removed.
    /// </remarks>
    /// <param name="current">The credential the application currently signs in with.</param>
    /// <param name="request">Lead time and rotation settings.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    public async Task<GraphCredentialRenewalResult> RenewIfDueAsync(GraphCredential current, GraphCredentialRenewalRequest? request = null,
        CancellationToken cancellationToken = default) {
        ValidateIdentity(current);
        request ??= new GraphCredentialRenewalRequest();
        if (request.RenewBefore < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(request), "RenewBefore cannot be negative.");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        // A replacement that is already due would be replaced again on the next call.
        if (HasCertificate(current)) {
            X509Certificate2? supplied = request.Certificate.NewCertificate;
            if (supplied == null && request.Certificate.CertificateLifetime <= request.RenewBefore) {
                throw new ArgumentOutOfRangeException(nameof(request), "CertificateLifetime must be longer than RenewBefore.");
            }
            DateTimeOffset expiresOn;
            using (CertificateLease lease = LoadCertificate(current)) {
                expiresOn = new DateTimeOffset(lease.Certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero);
            }
            var result = new GraphCredentialRenewalResult { Kind = GraphApplicationCredentialKind.Certificate, CurrentExpiresOn = expiresOn };
            if (expiresOn - now > request.RenewBefore) return result;
            if (supplied != null && new DateTimeOffset(supplied.NotAfter.ToUniversalTime(), TimeSpan.Zero) - now <= request.RenewBefore) {
                throw new ArgumentException("The new certificate expires within RenewBefore.", nameof(request));
            }
            result.Certificate = await RotateCertificateAsync(current, request.Certificate, cancellationToken).ConfigureAwait(false);
            result.Renewed = true;
            return result;
        }
        if (string.IsNullOrWhiteSpace(current.ClientSecret)) throw new ArgumentException("A certificate or client secret is required.", nameof(current));
        if (request.Secret.SecretLifetime <= request.RenewBefore) {
            throw new ArgumentOutOfRangeException(nameof(request), "SecretLifetime must be longer than RenewBefore.");
        }
        DateTimeOffset secretExpiresOn = request.CurrentSecretExpiresOn
            ?? await FindSecretExpiryAsync(current, request.CurrentSecretKeyId, cancellationToken).ConfigureAwait(false);
        var secretResult = new GraphCredentialRenewalResult { Kind = GraphApplicationCredentialKind.Secret, CurrentExpiresOn = secretExpiresOn };
        if (secretExpiresOn - now > request.RenewBefore) return secretResult;
        secretResult.Secret = await RotateSecretAsync(current, request.Secret, cancellationToken).ConfigureAwait(false);
        secretResult.Renewed = true;
        return secretResult;
    }

    /// <summary>Creates a self-signed RSA certificate suitable for Entra application sign-in.</summary>
    /// <param name="subject">Distinguished name, for example <c>CN=contoso-mail-service</c>.</param>
    /// <param name="keySize">2048, 3072 or 4096.</param>
    /// <param name="lifetime">Validity, at least one day.</param>
    /// <returns>An exportable certificate with its private key, owned by the caller.</returns>
    public static X509Certificate2 CreateSelfSignedCertificate(string subject, int keySize = 2048, TimeSpan? lifetime = null) {
        if (string.IsNullOrWhiteSpace(subject)) throw new ArgumentException("A certificate subject is required.", nameof(subject));
        if (keySize != 2048 && keySize != 3072 && keySize != 4096) throw new ArgumentOutOfRangeException(nameof(keySize), "Use 2048, 3072 or 4096 bits.");
        TimeSpan validity = lifetime ?? TimeSpan.FromDays(180);
        if (validity < TimeSpan.FromDays(1)) throw new ArgumentOutOfRangeException(nameof(lifetime), "Use a lifetime of at least one day.");
#if NETSTANDARD2_0
        throw new NotSupportedException("Generating certificates requires .NET Framework 4.7.2 or .NET.");
#else
#if NETFRAMEWORK
        // RSA.Create() on .NET Framework returns a 1024-bit provider that ignores a later KeySize change.
        using RSA rsa = new RSACryptoServiceProvider(keySize);
#else
        using RSA rsa = RSA.Create(keySize);
#endif
        var certificateRequest = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        certificateRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        certificateRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        certificateRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.2") }, false));
        certificateRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(certificateRequest.PublicKey, false));
        DateTimeOffset notBefore = DateTimeOffset.UtcNow.AddMinutes(-5);
        using X509Certificate2 created = certificateRequest.CreateSelfSigned(notBefore, notBefore.Add(validity));
        // Re-import so the key is exportable and usable on every platform, including .NET Framework on Windows.
        string password = Convert.ToBase64String(Guid.NewGuid().ToByteArray());
        byte[] pfx = created.Export(X509ContentType.Pfx, password);
        try {
            return CertificateDataLoader.LoadPkcs12(pfx, password, X509KeyStorageFlags.Exportable);
        } finally {
            Array.Clear(pfx, 0, pfx.Length);
        }
#endif
    }

    private async Task<GraphApiClient> CreateGraphClientAsync(GraphCredential credential, CancellationToken cancellationToken) {
        GraphAuthorization authorization;
        using (GraphAuthenticationClient authentication = CreateAuthenticationClient(credential)) {
            authorization = await authentication.GetAuthorizationAsync(cancellationToken).ConfigureAwait(false);
        }
        // The HTTP client is shared, so it must not keep the address of the cloud that used it first.
        return new GraphApiClient(_graphClient, new OAuthCredential {
            ClientId = credential.ClientId, AccessToken = authorization.AccessToken, ExpiresOn = authorization.ExpiresOn, Cloud = credential.Cloud
        }, _graphClient.BaseAddress ?? MicrosoftCloudEndpoints.For(credential.Cloud).GraphBaseAddress);
    }

    private GraphAuthenticationClient CreateAuthenticationClient(GraphCredential credential) =>
        new(credential, _options.AuthorityHost, _options.AuthenticationSend, _options.Scopes);

    // New credentials take time to replicate in Entra. Each attempt uses a fresh client so no cached token can pass.
    // The credential is already registered, so verification never throws: timeout, cancellation and errors all mean
    // "not verified", and the caller keeps the new credential.
    private async Task<bool> VerifyAsync(GraphCredential credential, CancellationToken cancellationToken) {
        if (_options.VerificationTimeout <= TimeSpan.Zero) return false;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(_options.VerificationTimeout);
        TimeSpan delay = _options.VerificationDelay;
        try {
            while (true) {
                await Task.Delay(delay, budget.Token).ConfigureAwait(false);
                try {
                    using GraphAuthenticationClient authentication = CreateAuthenticationClient(credential);
                    await authentication.GetAuthorizationAsync(budget.Token).ConfigureAwait(false);
                    return true;
                } catch (InvalidOperationException) {
                    // Not replicated yet, or rejected; try again until the budget runs out.
                }
                TimeSpan doubled = TimeSpan.FromTicks(Math.Max(delay.Ticks * 2, TimeSpan.FromSeconds(1).Ticks));
                delay = doubled > MaximumVerificationDelay ? MaximumVerificationDelay : doubled;
            }
        } catch (OperationCanceledException) {
            return false;
        }
    }

    private static async Task<string> ResolveObjectIdAsync(GraphApiClient graph, string clientId, string? objectId, CancellationToken cancellationToken) {
        if (!string.IsNullOrWhiteSpace(objectId)) return GraphApplicationIdentifiers.NormalizeGuid(objectId, nameof(objectId));
        GraphApplicationCredentials application = await graph.GetApplicationCredentialsAsync(clientId, cancellationToken).ConfigureAwait(false);
        return GraphApplicationIdentifiers.NormalizeGuid(application.Id, nameof(objectId));
    }

    private async Task<DateTimeOffset> FindSecretExpiryAsync(GraphCredential current, Guid? keyId, CancellationToken cancellationToken) {
        GraphApplicationCredentials application = await GetCredentialsAsync(current, cancellationToken).ConfigureAwait(false);
        GraphApplicationPasswordCredential? match = null;
        if (keyId.HasValue) {
            match = application.PasswordCredentials.FirstOrDefault(p => p.KeyId == keyId.Value);
        } else {
            // Graph reports the first characters of each secret as a hint; use it only when it identifies one secret.
            var candidates = application.PasswordCredentials
                .Where(p => !string.IsNullOrEmpty(p.Hint) && current.ClientSecret!.StartsWith(p.Hint!, StringComparison.Ordinal))
                .ToList();
            if (candidates.Count == 1) match = candidates[0];
        }
        if (match?.EndDateTime == null) {
            throw new InvalidOperationException("The current client secret could not be identified. Supply CurrentSecretKeyId or CurrentSecretExpiresOn.");
        }
        return match.EndDateTime.Value;
    }

    private static void ValidateIdentity(GraphCredential credential) {
        if (credential == null) throw new ArgumentNullException(nameof(credential));
        GraphApplicationIdentifiers.NormalizeGuid(credential.ClientId, nameof(credential));
        if (string.IsNullOrWhiteSpace(credential.DirectoryId)) throw new ArgumentException("A tenant ID is required.", nameof(credential));
    }

    private static void ValidateReplacement(X509Certificate2 replacement, X509Certificate2 current) {
        if (!replacement.HasPrivateKey) throw new ArgumentException("The new certificate needs its private key.", nameof(replacement));
        using (RSA? key = replacement.GetRSAPublicKey()) {
            if (key == null) throw new ArgumentException("The new certificate must use an RSA key.", nameof(replacement));
        }
        if (replacement.NotAfter.ToUniversalTime() <= DateTime.UtcNow) throw new ArgumentException("The new certificate has expired.", nameof(replacement));
        if (string.Equals(replacement.Thumbprint, current.Thumbprint, StringComparison.OrdinalIgnoreCase)) {
            throw new ArgumentException("The new certificate is the current certificate.", nameof(replacement));
        }
    }

    private static bool HasCertificate(GraphCredential credential) =>
        credential.Certificate != null || !string.IsNullOrWhiteSpace(credential.CertificateThumbprint) ||
        !string.IsNullOrWhiteSpace(credential.CertificatePath) || credential.CertificateBytes != null ||
        !string.IsNullOrWhiteSpace(credential.CertificatePemPath);

    private static CertificateLease LoadCertificate(GraphCredential credential) {
        if (credential.Certificate != null) return new CertificateLease(credential.Certificate, owned: false);
        X509Certificate2 certificate = GraphAuthenticationClient.LoadCertificate(credential)
            ?? throw new ArgumentException("A certificate credential is required.", nameof(credential));
        return new CertificateLease(certificate, owned: true);
    }

    private sealed class CertificateLease(X509Certificate2 certificate, bool owned) : IDisposable {
        internal X509Certificate2 Certificate { get; } = certificate;

        public void Dispose() {
            if (owned) Certificate.Dispose();
        }
    }
}
