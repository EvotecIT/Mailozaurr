# Rotating Microsoft Graph application credentials

A service that sends mail through Microsoft Graph as an app registration signs in with a certificate or a client
secret, and both expire. `GraphApplicationCredentialRotation` lets the service add a replacement to its own app
registration before that happens. The host keeps control of everything around it: when to call it, where the new
credential is stored, when the old one is removed, and who is alerted.

These helpers are a .NET library API in the `Mailozaurr.MicrosoftGraph` package. The PowerShell module has no cmdlets
for them, because the result is a private key or secret that the host has to store.

## Permissions

| Operation | Graph call | Permission |
| --- | --- | --- |
| Read the app's certificates and secrets | `GET /applications(appId='{clientId}')` | `Application.Read.All`, or `Application.ReadWrite.OwnedBy` with the app's service principal as an owner of its own app registration |
| Add or remove a certificate | `addKey`, `removeKey` | None. A proof signed by a currently valid certificate of the same app authorizes the call |
| Add or remove a client secret | `addPassword`, `removePassword` | `Application.ReadWrite.OwnedBy` with the service principal as an owner of its own app registration, or `Application.ReadWrite.All`. An administrator must grant either one |

Certificate rotation is the better fit for an unattended service: it needs no directory permission, as long as the
service still holds one valid certificate. If every certificate has expired, an administrator has to add one again.

The certificate proof is issued by the application's **object ID** (the `id` of the app registration, shown as
"Object ID" in the Entra admin center), not its client ID. Pass it as `ApplicationObjectId` to rotate without any
permission. When it is omitted, Mailozaurr reads it from Graph, which needs one of the read permissions above.

To let the app own itself, an administrator adds the app's service principal as an owner of the app registration:

```http
POST https://graph.microsoft.com/v1.0/applications/{objectId}/owners/$ref
Content-Type: application/json

{ "@odata.id": "https://graph.microsoft.com/v1.0/servicePrincipals/{servicePrincipalId}" }
```

## How a rotation runs

1. Sign in with the current credential.
2. Add the new credential. A certificate is added with `addKey` and a proof signed by the current certificate
   (RS256, audience `00000002-0000-0000-c000-000000000000`, issuer set to the object ID, valid for ten minutes, or less
   when the signing certificate expires sooner). A
   secret is added with `addPassword`; Graph returns its value only in this response.
3. Sign in with the new credential to confirm Entra accepts it. New credentials take a while to replicate, so this step
   retries with a growing delay until `VerificationTimeout` (two minutes by default, ten at most), which also cuts off a
   sign-in request that hangs. Each attempt starts a fresh sign-in, so no cached token can stand in for the new
   credential.
4. Return the new certificate (with its private key) or secret, its key ID, and `Verified`.

When `Verified` is `false`, the new credential is registered but Entra did not accept it in time. Store it anyway, keep
signing in with the previous credential, and try it again later. Cancelling after the credential is registered has the
same effect: the call returns the new certificate or secret unverified rather than throwing, so it is never lost.

Nothing is removed automatically. Keep both credentials for an overlap window (for example, until every instance of the
service uses the new one), then call `RemoveCertificateAsync` or `RemoveSecretAsync` with the old key ID. Removing a
certificate signs the proof with a certificate that stays registered, normally the new one.

## Retries

Reading credentials retries throttling and server errors, three attempts in all. A server `Retry-After` is honoured as
given; when it asks for more than five minutes, the error is returned with `GraphApiException.RetryAfter` set so the host
can schedule the next attempt. Adding or removing a
credential is never retried, because a repeated `addKey` or `addPassword` registers a second credential. If one of
those calls ends with a timeout or connection error, read the app's credentials before trying again. Don't give the
`HttpClient` a handler that retries POST requests.

## Example

A Windows service can call `RenewIfDueAsync` once a day. It does nothing until the current credential has less than
`RenewBefore` left. For a certificate the check is local; for a secret, supply the recorded expiry to keep it local, or
its key ID to look it up.

```csharp
using Mailozaurr;
using System.Security.Cryptography.X509Certificates;

using var graphHttp = new HttpClient();
var rotation = new GraphApplicationCredentialRotation(graphHttp);

using X509Certificate2 current = GraphCertificateStore.Load(settings.Thumbprint, StoreLocation.LocalMachine);
var credential = new GraphCredential {
    ClientId = settings.ClientId,
    DirectoryId = settings.TenantId,
    Certificate = current
};

GraphCredentialRenewalResult result = await rotation.RenewIfDueAsync(credential, new GraphCredentialRenewalRequest {
    RenewBefore = TimeSpan.FromDays(30),
    Certificate = {
        ApplicationObjectId = settings.ApplicationObjectId,
        Subject = "CN=mail-service.contoso.com",
        KeySize = 3072,
        CertificateLifetime = TimeSpan.FromDays(180)
    }
}, cancellationToken);

if (result.Renewed) {
    GraphCertificateRotationResult renewed = result.Certificate!;
    using X509Certificate2 next = renewed.Certificate;
    // Store the new certificate with its private key, for example in LocalMachine\My.
    byte[] pfx = next.Export(X509ContentType.Pfx, pfxPassword);
    using var persisted = new X509Certificate2(pfx, pfxPassword,
        X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.PersistKeySet);
    using (var store = new X509Store(StoreName.My, StoreLocation.LocalMachine)) {
        store.Open(OpenFlags.ReadWrite);
        store.Add(persisted);
    }
    settings.PendingThumbprint = persisted.Thumbprint;
    settings.PendingKeyId = renewed.KeyId;
    settings.PendingVerified = renewed.Verified;
    settings.Save();
}

// Later, once every instance signs in with the new certificate:
using X509Certificate2 active = GraphCertificateStore.Load(settings.Thumbprint, StoreLocation.LocalMachine);
await rotation.RemoveCertificateAsync(new GraphCredential {
    ClientId = settings.ClientId, DirectoryId = settings.TenantId, Certificate = active
}, settings.PreviousKeyId, settings.ApplicationObjectId, cancellationToken);
```

Record the key ID of each credential when it is added; Graph identifies credentials by key ID, not by thumbprint. To
look up the key ID of a certificate added before you started recording them, read the app's credentials with
`GetCredentialsAsync` (or `GraphApiClient.GetApplicationCredentialsAsync`) and match `Thumbprint`. This needs a read
permission.

For a client secret, the same call rotates the secret instead:

```csharp
GraphCredentialRenewalResult result = await rotation.RenewIfDueAsync(new GraphCredential {
    ClientId = settings.ClientId, DirectoryId = settings.TenantId, ClientSecret = settings.Secret
}, new GraphCredentialRenewalRequest {
    CurrentSecretExpiresOn = settings.SecretExpiresOn,
    Secret = { DisplayName = "mail service", SecretLifetime = TimeSpan.FromDays(180) }
}, cancellationToken);
if (result.Renewed) {
    // Store result.Secret!.SecretText immediately: Graph never returns it again.
}
```

## Lower-level calls

`GraphApiClient` exposes the individual operations for hosts that run their own flow:
`GetApplicationCredentialsAsync`, `AddApplicationKeyAsync`, `RemoveApplicationKeyAsync`,
`AddApplicationPasswordAsync` and `RemoveApplicationPasswordAsync`. `GraphApplicationKeyProof.Create` signs a proof on
its own, and `GraphApplicationCredentialRotation.CreateSelfSignedCertificate` creates an exportable RSA certificate.

Sovereign clouds need a matching `GraphApplicationCredentialRotationOptions.AuthorityHost` and `Scopes`, and an
`HttpClient` whose `BaseAddress` points at that cloud's Graph endpoint.
