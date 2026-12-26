namespace Mailozaurr.PowerShell;

using System.Management.Automation;
using System.Security;

/// <summary>
/// <para type="synopsis">Creates a PSCredential object for Microsoft Graph authentication from client ID, secret, and directory ID.</para>
/// </summary>
/// <remarks>
/// <para type="description">The <c>ConvertTo-GraphCredential</c> cmdlet creates a <see cref="PSCredential"/> object suitable for Microsoft Graph authentication, using the provided client ID, client secret, and directory (tenant) ID. The resulting credential can be used with cmdlets that require Graph authentication.</para>
/// <para type="description">For new scripts, prefer <c>-ClientSecretSecureString</c> or <c>-SecretName</c> instead of passing the client secret in plain text.</para>
/// <seealso href="https://github.com/EvotecIT/Mailozaurr">Mailozaurr Documentation</seealso>
/// <para type="description">Use this cmdlet to prepare credentials for use with Microsoft Graph cmdlets in automation scenarios. The vault example requires a <c>Get-Secret</c> implementation such as Microsoft.PowerShell.SecretManagement.</para>
/// </remarks>
/// <example>
///   <summary>Create a Graph credential from a SecureString secret</summary>
///   <code>$secret = Read-Host "Graph client secret" -AsSecureString
/// ConvertTo-GraphCredential -ClientId "id" -ClientSecretSecureString $secret -DirectoryId "tenant"</code>
/// </example>
/// <example>
///   <summary>Create a Graph credential from a vault secret</summary>
///   <code>ConvertTo-GraphCredential -ClientId "id" -SecretName "graph-client-secret" -VaultName "MailSecrets" -DirectoryId "tenant"</code>
/// </example>
/// <example>
///   <summary>Send with the managed identity of the Azure resource the script runs on</summary>
///   <code>$credential = ConvertTo-GraphCredential -ManagedIdentity
/// Send-EmailMessage -Graph -Credential $credential -From "alerts@contoso.com" -To "ops@contoso.com" -Subject "Backup" -Text "Done"</code>
/// </example>
/// <example>
///   <summary>Send from a mailbox in the US Government GCC High cloud</summary>
///   <code>$credential = ConvertTo-GraphCredential -ClientId "id" -SecretName "graph-client-secret" -DirectoryId "tenant" -Cloud USGov
/// Send-EmailMessage -Graph -Credential $credential -From "alerts@contoso.us" -To "ops@contoso.us" -Subject "Backup" -Text "Done"</code>
/// </example>
[Cmdlet(VerbsData.ConvertTo, "GraphCredential", DefaultParameterSetName = "ClearText")]
[OutputType(typeof(PSCredential))]
public class CmdletConvertToGraphCredential : PSCmdlet {
    /// <summary>
    /// <para type="description">Creates a credential for the managed identity of the Azure resource the script runs on. It holds no secret; the token is requested when the credential is used.</para>
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "ManagedIdentity")]
    public SwitchParameter ManagedIdentity { get; set; }

    /// <summary>
    /// <para type="description">Specifies the client ID for Microsoft Graph authentication. With -ManagedIdentity, the client ID of a user-assigned identity.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "ManagedIdentity")]
    [Parameter(Mandatory = true, ParameterSetName = "ClearText")]
    [Parameter(Mandatory = true, ParameterSetName = "Encrypted")]
    [Parameter(Mandatory = true, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = true, ParameterSetName = "SecretManagement")]
    [ValidateNotNullOrEmpty]
    public string? ClientId { get; set; }

    /// <summary>
    /// <para type="description">Specifies the client secret in clear text. Use only with the ClearText parameter set.</para>
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "ClearText")]
    [ValidateNotNullOrEmpty]
    public string? ClientSecret { get; set; }

    /// <summary>
    /// <para type="description">Specifies the client secret in encrypted form. Use only with the Encrypted parameter set.</para>
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "Encrypted")]
    [ValidateNotNullOrEmpty]
    public string? ClientSecretEncrypted { get; set; }

    /// <summary>
    /// <para type="description">Specifies the client secret as a SecureString. Use only with the SecureString parameter set.</para>
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "SecureString")]
    [ValidateNotNull]
    public SecureString? ClientSecretSecureString { get; set; }

    /// <summary>
    /// <para type="description">Specifies the name of a secret to resolve using Get-Secret. Use only with the SecretManagement parameter set.</para>
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "SecretManagement")]
    [ValidateNotNullOrEmpty]
    public string? SecretName { get; set; }

    /// <summary>
    /// <para type="description">Optional vault name used with Get-Secret. Use only with the SecretManagement parameter set.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "SecretManagement")]
    public string? VaultName { get; set; }

    /// <summary>
    /// <para type="description">Specifies the directory (tenant) ID for Microsoft Graph authentication.</para>
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "ClearText")]
    [Parameter(Mandatory = true, ParameterSetName = "Encrypted")]
    [Parameter(Mandatory = true, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = true, ParameterSetName = "SecretManagement")]
    [ValidateNotNullOrEmpty]
    public string? DirectoryId { get; set; }

    /// <summary>
    /// <para type="description">Microsoft 365 cloud of the tenant: Global, USGov (GCC High), USGovDoD or China (21Vianet). The names are the ones Connect-MgGraph uses. GCC tenants use Global. The credential carries it, so Send-EmailMessage and Connect-EmailGraph need nothing else.</para>
    /// </summary>
    [Parameter]
    [Alias("Environment")]
    public MicrosoftCloud Cloud { get; set; } = MicrosoftCloud.Global;

    /// <summary>
    /// Creates a PSCredential object for Microsoft Graph authentication.
    /// </summary>
    protected override void ProcessRecord() {
        if (ParameterSetName == "ManagedIdentity") {
            if (!ManagedIdentity) throw new PSArgumentException("Use -ManagedIdentity without a value, or leave it out.", nameof(ManagedIdentity));
            // Cmdlets that take the credential expect a password, so it carries a placeholder.
            WriteObject(new PSCredential(GraphCredential.AddCloud(GraphCredential.GetManagedIdentityUserName(ClientId), Cloud), CredentialHelpers.ToSecureString(GraphCredential.ManagedIdentityDirectory)));
            return;
        }
        SecureString secret = this.ParameterSetName == "Encrypted"
            ? CredentialHelpers.ToSecureStringFromEncryptedString(ClientSecretEncrypted)
            : this.ParameterSetName == "SecureString"
                ? ClientSecretSecureString!
                : this.ParameterSetName == "SecretManagement"
                    ? CredentialHelpers.ResolveSecretFromVault(SecretName!, VaultName)
                : CredentialHelpers.ToSecureString(ClientSecret);
        var username = GraphCredential.AddCloud($"{ClientId}@{DirectoryId}", Cloud);
        var credential = new PSCredential(username, secret);
        WriteObject(credential);
    }
}
