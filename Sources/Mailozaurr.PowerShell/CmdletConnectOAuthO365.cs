using System.Collections.Generic;
using System.Management.Automation;
using System.Security;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// <para type="synopsis">Obtains an OAuth2 access token for a Microsoft 365 mailbox for use with IMAP, POP3 or SMTP.</para>
/// </summary>
/// <remarks>
/// <para type="description">The <c>Connect-OAuthO365</c> cmdlet returns a <see cref="PSCredential"/> object that holds the access token. Use it with <c>Connect-IMAP -OAuth2</c>, <c>Connect-POP3 -OAuth2</c> or <c>Send-EmailMessage -OAuth2</c>.</para>
/// <para type="description">Without a client secret or certificate, a user signs in through the browser. With one, the app registration signs in on its own, which suits scheduled scripts and services.</para>
/// <seealso cref="CmdletConnectIMAP"/>
/// <seealso href="https://github.com/EvotecIT/Mailozaurr">Mailozaurr Documentation</seealso>
/// <para type="description">The token lasts about an hour. Run the cmdlet again before each connection in long-running scripts; a token that is still valid is reused. App sign-in needs the application permission SMTP.SendAsApp, IMAP.AccessAsApp or POP.AccessAsApp, and the app's service principal registered in Exchange Online with access to the mailbox.</para>
/// </remarks>
/// <example>
///   <summary>Sign in as a user</summary>
///   <code>Connect-OAuthO365 -Login "user@tenant.onmicrosoft.com" -ClientID "id" -TenantID "tenant"</code>
/// </example>
/// <example>
///   <summary>Send through SMTP as an app, with a certificate and no user</summary>
///   <code>$credential = Connect-OAuthO365 -Login "alerts@contoso.com" -ClientID "id" -TenantID "tenant" -CertificatePath "C:\Certificates\mail.pfx" -CertificatePasswordSecretName "mail-certificate"
/// Send-EmailMessage -Server "smtp.office365.com" -Port 587 -SecureSocketOptions StartTls -OAuth2 -Credential $credential -From "alerts@contoso.com" -To "ops@contoso.com" -Subject "Backup" -Text "Done"</code>
/// </example>
/// <example>
///   <summary>Read a mailbox through IMAP as an app, with a client secret from a vault</summary>
///   <code>$credential = Connect-OAuthO365 -Login "invoices@contoso.com" -ClientID "id" -TenantID "tenant" -ClientSecretSecretName "mail-app"
/// Connect-IMAP -Server "outlook.office365.com" -OAuth2 -Credential $credential</code>
/// </example>
/// <example>
///   <summary>Read a mailbox in the US Government GCC High cloud</summary>
///   <code>$credential = Connect-OAuthO365 -Login "invoices@contoso.us" -ClientID "id" -TenantID "tenant" -ClientSecretSecretName "mail-app" -Cloud USGov
/// Connect-IMAP -Server "outlook.office365.us" -OAuth2 -Credential $credential</code>
/// </example>
[Cmdlet(VerbsCommunications.Connect, "OAuthO365", DefaultParameterSetName = InteractiveSet)]
[OutputType(typeof(PSCredential))]
public class CmdletConnectOAuthO365 : AsyncPSCmdlet {
    private const string InteractiveSet = "Interactive";
    private const string SecretSet = "ClientSecret";
    private const string SecretVaultSet = "ClientSecretSecretManagement";
    private const string CertificateSet = "Certificate";
    private const string CertificateVaultSet = "CertificateSecretManagement";
    private const string CertificatePemSet = "CertificatePem";

    /// <summary>
    /// <para type="description">Specifies the login (user principal name) for the Office 365 account. Optional for a user: without it, the first account that already signed in on this computer is used, or the browser asks for one. Name the account to be sure which mailbox you connect to. Required for an app: the mailbox to open or send from.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = InteractiveSet)]
    [Parameter(Mandatory = true, ParameterSetName = SecretSet)]
    [Parameter(Mandatory = true, ParameterSetName = SecretVaultSet)]
    [Parameter(Mandatory = true, ParameterSetName = CertificateSet)]
    [Parameter(Mandatory = true, ParameterSetName = CertificateVaultSet)]
    [Parameter(Mandatory = true, ParameterSetName = CertificatePemSet)]
    public string? Login { get; set; }

    /// <summary>
    /// <para type="description">Specifies the OAuth2 client ID from the Microsoft Entra app registration.</para>
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? ClientID { get; set; }

    /// <summary>
    /// <para type="description">Specifies the Microsoft Entra tenant ID (Directory ID).</para>
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? TenantID { get; set; }

    /// <summary>
    /// <para type="description">Signs in as the app with this client secret instead of a user.</para>
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = SecretSet)]
    [ValidateNotNull]
    public SecureString? ClientSecretSecureString { get; set; }

    /// <summary>
    /// <para type="description">Signs in as the app with a client secret that Get-Secret returns for this name.</para>
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = SecretVaultSet)]
    [ValidateNotNullOrEmpty]
    public string? ClientSecretSecretName { get; set; }

    /// <summary>
    /// <para type="description">Optional vault name used with Get-Secret for the client secret.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = SecretVaultSet)]
    public string? ClientSecretVaultName { get; set; }

    /// <summary>
    /// <para type="description">Signs in as the app with this PFX certificate instead of a user.</para>
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = CertificateSet)]
    [Parameter(Mandatory = true, ParameterSetName = CertificateVaultSet)]
    [ValidateNotNullOrEmpty]
    public string? CertificatePath { get; set; }

    /// <summary>
    /// <para type="description">Password of the PFX file, when it has one.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = CertificateSet)]
    public SecureString? CertificatePasswordSecureString { get; set; }

    /// <summary>
    /// <para type="description">Name of the PFX password to read with Get-Secret.</para>
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = CertificateVaultSet)]
    [ValidateNotNullOrEmpty]
    public string? CertificatePasswordSecretName { get; set; }

    /// <summary>
    /// <para type="description">Optional vault name used with Get-Secret for the PFX password.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = CertificateVaultSet)]
    public string? CertificatePasswordVaultName { get; set; }

    /// <summary>
    /// <para type="description">Signs in as the app with a PEM file that holds the certificate and its private key. Needs PowerShell 7.</para>
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = CertificatePemSet)]
    [ValidateNotNullOrEmpty]
    public string? CertificatePemPath { get; set; }

    /// <summary>
    /// <para type="description">Specifies the redirect URI for the OAuth2 flow. Default is the recommended Microsoft URI of the cloud.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = InteractiveSet)]
    public string? RedirectUri { get; set; }

    /// <summary>
    /// <para type="description">Specifies the OAuth2 scopes to request. Default includes the IMAP, POP, and SMTP permissions of the cloud.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = InteractiveSet)]
    public string[]? Scopes { get; set; }

    /// <summary>
    /// <para type="description">Microsoft 365 cloud of the tenant: Global, USGov (GCC High), USGovDoD or China (21Vianet). The names are the ones Connect-MgGraph uses. GCC tenants use Global. It decides where to sign in. Connect to the mail server of the same cloud: outlook.office365.us, outlook-dod.office365.us, or partner.outlook.cn and smtp.partner.outlook.cn.</para>
    /// </summary>
    [Parameter]
    [Alias("Environment")]
    public MicrosoftCloud Cloud { get; set; } = MicrosoftCloud.Global;

    /// <summary>
    /// Signs in and returns a PSCredential with the access token.
    /// </summary>
    protected override async Task ProcessRecordAsync() {
        MicrosoftCloudEndpoints endpoints = MicrosoftCloudEndpoints.For(Cloud);
        string? redirectUri = MyInvocation.BoundParameters.ContainsKey(nameof(RedirectUri)) ? RedirectUri : endpoints.NativeClientRedirectUri;
        IReadOnlyList<string>? scopes = MyInvocation.BoundParameters.ContainsKey(nameof(Scopes)) ? Scopes : endpoints.MailScopes;
        if (ClientID is null || TenantID is null || redirectUri is null || scopes is null) {
            WriteError(new ErrorRecord(new PSArgumentNullException("ClientID"), "OAuthO365InvalidParameters", ErrorCategory.InvalidArgument, null));
            return;
        }

        // Vault lookups use the runspace, so the credential is built before anything is awaited.
        GraphCredential? app = CreateAppCredential();
        Mailozaurr.OAuthCredential? cred = null;
        try {
            cred = app == null
                ? await Mailozaurr.OAuthHelpers.AcquireO365TokenCachedAsync(Cloud, Login, ClientID, TenantID, redirectUri, scopes)
                : await Mailozaurr.OAuthHelpers.AcquireO365AppOnlyTokenAsync(Login!, app, CancelToken);
        } catch (System.Exception ex) {
            WriteError(new ErrorRecord(ex, "OAuthO365AuthFailed", ErrorCategory.AuthenticationError, null));
            return;
        }

        if (cred != null) {
            var secure = CredentialHelpers.ToSecureString(cred.AccessToken);
            var psCred = new PSCredential(cred.UserName, secure);
            WriteObject(psCred);
        }
    }

    private GraphCredential? CreateAppCredential() {
        if (ParameterSetName == InteractiveSet) return null;
        var credential = new GraphCredential { ClientId = ClientID!.Trim(), DirectoryId = TenantID!.Trim(), Cloud = Cloud };
        switch (ParameterSetName) {
            case SecretSet:
                credential.ClientSecret = CredentialHelpers.ToPlainText(ClientSecretSecureString);
                break;
            case SecretVaultSet:
                credential.ClientSecret = CredentialHelpers.ToPlainText(CredentialHelpers.ResolveSecretFromVault(ClientSecretSecretName!, ClientSecretVaultName));
                break;
            case CertificatePemSet:
                credential.CertificatePemPath = PowerShellFileSystemPath.Resolve(SessionState, CertificatePemPath!);
                break;
            default:
                credential.CertificatePath = PowerShellFileSystemPath.Resolve(SessionState, CertificatePath!);
                credential.CertificatePassword = CredentialHelpers.ToPlainText(ParameterSetName == CertificateVaultSet
                    ? CredentialHelpers.ResolveSecretFromVault(CertificatePasswordSecretName!, CertificatePasswordVaultName)
                    : CertificatePasswordSecureString);
                break;
        }
        return credential;
    }
}
