# OAuth authentication flows

Mailozaurr can sign in as a user, as an app registration or with an Azure managed identity.

## Microsoft 365 without a user password

Scripts and services can use Microsoft 365 mail without a user's password. Pick the first row that fits.

| Where the script runs | Transport | Sign-in |
| --- | --- | --- |
| Azure virtual machine, App Service, Functions, Container Apps, Automation account, Azure Arc-enabled server | Microsoft Graph | Managed identity. There is no secret to store or renew. |
| Anywhere | Microsoft Graph | App registration with a certificate or client secret |
| Anywhere | SMTP, IMAP or POP3 | App registration with a certificate or client secret |

Microsoft documents app sign-in to SMTP, IMAP and POP3 for app registrations only, so Mailozaurr offers a managed
identity for Graph only. Azure Cloud Shell, Azure Machine Learning and Service Fabric have another identity service
and are refused.

### Managed identity with Microsoft Graph

1. Turn on the system-assigned identity of the Azure resource, or assign a user-assigned identity to it.
2. Give the identity the Graph application permissions it needs, such as `Mail.Send` or `Mail.Read`. The portal has no
   page for this. Use Microsoft Graph PowerShell with an account that can grant application permissions:

   ```powershell
   Connect-MgGraph -Scopes 'Application.Read.All', 'AppRoleAssignment.ReadWrite.All'
   $identity = Get-MgServicePrincipal -Filter "displayName eq '<name of the Azure resource>'"
   $graph = Get-MgServicePrincipal -Filter "appId eq '00000003-0000-0000-c000-000000000000'"
   $role = $graph.AppRoles | Where-Object Value -EQ 'Mail.Send'
   New-MgServicePrincipalAppRoleAssignment -ServicePrincipalId $identity.Id -PrincipalId $identity.Id -ResourceId $graph.Id -AppRoleId $role.Id
   ```

3. These permissions cover every mailbox. To limit them, use
   [role-based access control for applications in Exchange Online](https://learn.microsoft.com/exchange/permissions-exo/application-rbac)
   instead of the Graph permission.

```powershell
$credential = ConvertTo-GraphCredential -ManagedIdentity
Send-EmailMessage -Graph -Credential $credential -From 'alerts@contoso.com' -To 'ops@contoso.com' -Subject 'Backup' -Text 'Done'

Connect-EmailGraph -ManagedIdentity
Get-EmailGraphMessage -UserPrincipalName 'invoices@contoso.com' -Limit 10
```

In .NET, set `GraphCredential.UseManagedIdentity` and pass the credential to the methods of `MicrosoftGraphUtils`. When you
get the token yourself with `ConnectO365GraphAsync`, set `resource` to `https://graph.microsoft.com`, or to the Graph host of your cloud; its default is another
API and is refused for a managed identity. `GraphAuthenticationClient` signs in app registrations only.

Add `-ClientId` with the client ID of a user-assigned identity. Azure can take up to a day to apply a changed permission,
because it caches the tokens of managed identities. On an Azure Arc-enabled server, run the script as an administrator or
a member of `Hybrid agent extension applications` on Windows, or of the `himds` group on Linux.

### App registration with SMTP, IMAP or POP3

1. In the Microsoft Entra admin center, create an app registration and add a certificate or client secret.
2. Under **API permissions**, choose **APIs my organization uses**, **Office 365 Exchange Online** and **Application permissions**.
   Add `SMTP.SendAsApp`, `IMAP.AccessAsApp` or `POP.AccessAsApp`, then grant admin consent.
3. Register the app in Exchange Online and give it access to the mailbox. Copy the object ID from **Enterprise
   applications**. The app registration page shows another object ID, and sign-in fails with that one.

   ```powershell
   Connect-ExchangeOnline
   $app = New-ServicePrincipal -AppId '<application id>' -ObjectId '<object id from Enterprise applications>'
   Add-MailboxPermission -Identity 'alerts@contoso.com' -User $app.Identity -AccessRights FullAccess
   ```

4. Check that the protocol is allowed for the mailbox. SMTP AUTH also has to be on for app sign-in:
   `Set-CASMailbox 'alerts@contoso.com' -SmtpClientAuthenticationDisabled $false`.
   Microsoft Entra security defaults turn SMTP AUTH off for the whole tenant.
5. To send from another address than the mailbox that signs in, also run
   `Add-RecipientPermission '<address>' -Trustee $app.Identity -AccessRights SendAs`.

Microsoft describes the setup in
[Authenticate an IMAP, POP or SMTP connection using OAuth](https://learn.microsoft.com/exchange/client-developer/legacy-protocols/how-to-authenticate-an-imap-pop-smtp-application-by-using-oauth).

```powershell
$app = @{
    Login                         = 'alerts@contoso.com'   # the mailbox
    ClientID                      = '<application id>'
    TenantID                      = '<tenant id>'
    CertificatePath               = 'C:\Certificates\mail.pfx'
    CertificatePasswordSecretName = 'mail-certificate'
}
$credential = Connect-OAuthO365 @app
Send-EmailMessage -Server 'smtp.office365.com' -Port 587 -SecureSocketOptions StartTls -OAuth2 -Credential $credential `
    -From 'alerts@contoso.com' -To 'ops@contoso.com' -Subject 'Backup' -Text 'Done'
$imap = Connect-IMAP -Server 'outlook.office365.com' -OAuth2 -Credential $credential
```

`-ClientSecretSecretName` or `-ClientSecretSecureString` signs in with a client secret instead. The token lasts about an
hour. Call `Connect-OAuthO365` again before each connection in a long-running script; it returns the same token until
shortly before that expires.

In .NET, `OAuthHelpers.AcquireO365AppOnlyTokenAsync` does the same.

### Profiles

Set `authFlow` once and the profile gets a new token whenever it needs one, in PowerShell, the CLI, MCP and the delivery engine.

| `authFlow` | Profile kinds | Settings | Secret |
| --- | --- | --- | --- |
| `managedIdentity` | `graph` | optional `clientId` of a user-assigned identity | none |
| `appOnly` | `graph`, `smtp`, `imap`, `pop3` | `clientId`, `tenantId`, optional `certificatePath` | `clientSecret`, or `certificatePassword` if the certificate has one |

See [Configuration and Usage](Configuration-and-Usage.md#microsoft-365-profiles-without-a-user) for the commands.

An SMTP, IMAP or POP3 profile that has stored secrets can't change `authMode`, `clientId`, `tenantId`, `cloud`, or switch
`authFlow` to or from `appOnly`. To move from a password to app sign-in, create a new profile, or remove the stored
secrets first.

Failed SMTP messages can't be queued when the connection uses an access token, because the SMTP queue signs in with a
password. Graph profiles can queue messages.

### When it doesn't work

| Message | What to check |
| --- | --- |
| No managed identity is available here | The script does not run on one of the supported Azure resources. |
| Turn on the system-assigned identity, or check the user-assigned identity | The identity is not assigned to this resource. |
| Graph answers 403 | The identity or app lacks the Graph permission, or the permission is new. |
| `AADSTS7000215`, `AADSTS7000222` | The client secret is wrong or has expired. Use its value, not its ID. |
| The server rejects the token (SMTP, IMAP, POP3) | The Exchange permission and consent, the object ID used for `New-ServicePrincipal`, the mailbox permission, and whether the protocol is on for the mailbox. |
| The connection is not encrypted | Mailozaurr doesn't send an access token in clear text. Use SSL/TLS or STARTTLS. |

## US Government and China clouds

Tenants in GCC High, DoD and China (21Vianet) have their own sign-in and mail servers. Name the cloud when you sign in.
The connection or credential carries it, so later commands need nothing. GCC tenants use the worldwide cloud, which is
the default.

| `-Cloud` | Microsoft Graph | Sign-in | IMAP and POP3 | SMTP |
| --- | --- | --- | --- | --- |
| `Global` | `graph.microsoft.com` | `login.microsoftonline.com` | `outlook.office365.com` | `smtp.office365.com` |
| `USGov` (GCC High) | `graph.microsoft.us` | `login.microsoftonline.us` | `outlook.office365.us` | `outlook.office365.us` |
| `USGovDoD` | `dod-graph.microsoft.us` | `login.microsoftonline.us` | `outlook-dod.office365.us` | `outlook-dod.office365.us` |
| `China` | `microsoftgraph.chinacloudapi.cn` | `login.partner.microsoftonline.cn` | `partner.outlook.cn` | `smtp.partner.outlook.cn` |

```powershell
Connect-EmailGraph -ClientId '<app id>' -DirectoryId '<tenant id>' -ClientSecretSecretName 'graph' -Cloud USGov
Get-EmailGraphMessage -UserPrincipalName 'invoices@contoso.us' -Limit 10

$credential = ConvertTo-GraphCredential -ClientId '<app id>' -DirectoryId '<tenant id>' -SecretName 'graph' -Cloud USGov
Send-EmailMessage -Graph -Credential $credential -From 'alerts@contoso.us' -To 'ops@contoso.us' -Subject 'Backup' -Text 'Done'

$mail = Connect-OAuthO365 -Login 'alerts@contoso.us' -ClientID '<app id>' -TenantID '<tenant id>' -ClientSecretSecretName 'mail' -Cloud USGov
$imap = Connect-IMAP -Server 'outlook.office365.us' -OAuth2 -Credential $mail
```

- `ConvertTo-GraphCredential` writes the cloud after the tenant ID in the user name, as in `<app id>@<tenant id>|USGov`.
  A credential you make yourself can do the same.
- The credential from `Connect-OAuthO365` holds only the mailbox and its token, so name the mail server of the same cloud.
- `-MgGraphRequest` uses the cloud of `Connect-MgGraph -Environment`.
- Profiles take the setting `cloud`. `mailozaurr profile graph-bootstrap` and `graph-login` have `--cloud`. Profiles
  without the setting use the worldwide cloud. The cloud of a profile with stored secrets can't be changed.
- In .NET, set `GraphCredential.Cloud` or `OAuthCredential.Cloud`. `MicrosoftCloudEndpoints.For` returns the hosts.

Microsoft Graph requests stay in their cloud. Mailozaurr refuses page links, change cursors and upload addresses that
lead elsewhere, and doesn't follow redirects. `Connect-IMAP`, `Connect-POP3` and `Send-EmailMessage -Server` send the token
to the server you name, so check that name. SMTP, IMAP and POP3 profiles with `authFlow=appOnly` or a `cloud` setting are
checked before they sign in.

Earlier versions don't know the `cloud` setting and use the worldwide cloud. When several computers or programs share
profiles or a message queue, update all of them before you add a tenant in another cloud.

Microsoft lists the hosts under [national cloud deployments](https://learn.microsoft.com/graph/deployments) and
[Microsoft Entra authentication and national clouds](https://learn.microsoft.com/entra/identity-platform/authentication-national-cloud).
The mail servers of the US Government clouds come from its endpoint lists for
[GCC High](https://learn.microsoft.com/microsoft-365/enterprise/microsoft-365-u-s-government-gcc-high-endpoints) and
[DoD](https://learn.microsoft.com/microsoft-365/enterprise/microsoft-365-u-s-government-dod-endpoints), which name one host
for IMAP, POP3 and SMTP, including port 587. They don't list `smtp.office365.us`, but you can use that name with GCC High
if your administrator gives it to you. Microsoft's guide for sending from devices and applications names only
`smtp.office365.com`, the server of the worldwide cloud.

Microsoft documents OAuth scopes for IMAP, POP3 and SMTP only for the worldwide cloud. For the other clouds Mailozaurr asks for
the same permissions on their Exchange Online host; `-Scopes` of `Connect-OAuthO365` replaces them when a user signs in.

## Device code authentication

Use `Connect-EmailGraph` with the `-DeviceCode` switch to sign in with a device code. Provide the application ID, tenant ID and scopes.

```powershell
$scopes = @('Mail.ReadWrite','Mail.Send')
$graph = Connect-EmailGraph -ClientId '<app id>' -DirectoryId '<tenant id>' -DeviceCode -Scopes $scopes
```

Follow the instructions printed on the console to complete authentication.

## On-behalf-of token exchange

If you already have a user access token, exchange it for Microsoft Graph scopes using `-OnBehalfOfToken`.

```powershell
$token = Get-Content -Raw '.\UserToken.txt'
$graph = Connect-EmailGraph -ClientId '<app id>' -ClientSecret '<secret>' -DirectoryId '<tenant id>' `
    -OnBehalfOfToken $token -Scopes $scopes
```

Both methods return a `GraphConnectionInfo` object with the OAuth credential available in the `OAuthCredential` property.

## Application authentication in .NET

`GraphAuthenticationClient` uses MSAL to sign in with a client secret or certificate and keeps tokens in memory for the
client's lifetime. It accepts a caller-owned `X509Certificate2`, including a Windows-store certificate whose private key
cannot be exported. The key stays with its provider; Mailozaurr does not export or reimport it.

```csharp
using Mailozaurr;
using System.Security.Cryptography.X509Certificates;

using var certificate = GraphCertificateStore.Load(
    thumbprint, StoreLocation.LocalMachine, StoreName.My);
using var authentication = new GraphAuthenticationClient(new GraphCredential {
    ClientId = clientId,
    DirectoryId = tenantId,
    Certificate = certificate
});
GraphAuthorization authorization = await authentication.GetAuthorizationAsync(cancellationToken);
```

Alternatively, set `CertificateThumbprint`, `CertificateStoreLocation` and `CertificateStoreName` on `GraphCredential`;
the client then resolves and disposes the certificate itself. `CertificatePath` plus `CertificatePassword`,
`CertificateBytes` plus `CertificatePassword`, and `CertificatePemPath` remain available. PEM loading requires .NET 5 or
later. A supplied certificate takes precedence over the store, file, bytes and PEM options, which take precedence over
`ClientSecret`. A configured certificate that cannot be used fails authentication instead of falling back to a secret.

An optional HTTPS authority and HTTP request factory pipeline let services keep their own HTTP retry policies. Each
factory invocation returns a fresh request. Cancellation reaches both token acquisition and the pipeline; authentication
failures expose a generic message without provider response bodies, credentials or inner exceptions. Dispose the client
after its requests complete. It leaves supplied certificates and transports owned by the caller.

For a single acquisition, `OAuthHelpers.AcquireGraphCertificateTokenAsync` also accepts an `X509Certificate2` and a
cancellation token. Keep a `GraphAuthenticationClient` when repeated calls should reuse its memory cache.

To renew the certificate or client secret an application signs in with, see
[Graph credential rotation](GraphCredentialRotation.md).
