using Mailozaurr;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// <para type="synopsis">Retrieves attachments for a specific mail message via Microsoft Graph API.</para>
/// <para type="description">The <c>Get-EmailGraphMessageAttachment</c> cmdlet retrieves attachments for the specified mail message ID and user principal name using Microsoft Graph API. Provide a <see cref="GraphConnectionInfo"/> object created with <c>Connect-EmailGraph</c> or authenticate via <c>Connect-MgGraph</c>.</para>
/// <example>
///   <summary>Get attachments for a mail message</summary>
///   <code>$graph = Connect-EmailGraph -ClientId "id" -DirectoryId "tenant" -ClientSecretSecretName "graph-client-secret" -ClientSecretVaultName "MailSecrets"
///   Get-EmailGraphMessageAttachment -UserPrincipalName "user@domain.com" -MessageId "AAMk..." -Connection $graph</code>
/// </example>
/// <remarks>
/// Use this cmdlet to enumerate attachments for mailbox management, reporting, or migration scenarios.
/// </remarks>
/// <seealso href="https://github.com/EvotecIT/Mailozaurr">Mailozaurr Documentation</seealso>
/// </summary>
[Cmdlet(VerbsCommon.Get, "EmailGraphMessageAttachment")]
[OutputType(typeof(Attachment))]
public class CmdletGetEmailGraphMessageAttachment : AsyncPSCmdlet {
    /// <summary>
    /// <para type="description">Specifies the user principal name (email address) whose mail message attachments will be retrieved.</para>
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? UserPrincipalName { get; set; }
    /// <summary>
    /// <para type="description">Specifies the message ID for which attachments will be retrieved.</para>
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? MessageId { get; set; }
    /// <summary>
    /// Graph connection information.
    /// </summary>
    [Parameter(ParameterSetName = "Graph", ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }


    /// <summary>
    /// Executes the request via Invoke-MgGraphRequest when set.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "MgGraphRequest")]
    public SwitchParameter MgGraphRequest { get; set; }

    /// <summary>
    /// Request timeout in seconds.
    /// </summary>
    [Parameter]
    public int TimeoutSeconds { get; set; } = 100;

    /// <summary>
    /// Maximum number of concurrent Graph requests.
    /// </summary>
    [Parameter]
    public int MaxConcurrentRequests { get; set; } = 5;

    /// <summary>
    /// <para type="description">Number of times to repeat the request after throttling, a server error (5xx) or a lost connection. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
    /// </summary>
    [Parameter]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// <para type="description">Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
    /// </summary>
    [Parameter]
    public int RetryDelayMilliseconds { get; set; } = 0;
    /// <summary>
    /// <para type="description">Specifies the properties to retrieve for each attachment.</para>
    /// </summary>
    [Parameter(ParameterSetName = "Graph")]
    [Parameter(ParameterSetName = "MgGraphRequest")]
    public string[]? Property { get; set; }

    /// <summary>
    /// Retrieves attachments for the specified mail message via Microsoft Graph API.
    /// </summary>
    protected override async Task ProcessRecordAsync() {
        if (ParameterSetName == "Graph") {
            var conn = DefaultSessions.RequireGraph(this, Connection);
            MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
            MicrosoftGraphUtils.MaxConcurrentRequests = MaxConcurrentRequests;
            List<Attachment> attachments = new();
            if (!await this.TryRequestAsync(conn.Credential, GraphRepeat.Safe, RetryCount, RetryDelayMilliseconds, async _ => attachments = await MicrosoftGraphUtils.GetMailMessageAttachmentsAsync(conn.Credential, UserPrincipalName!, MessageId!, Property))) return;
            foreach (var att in attachments) {
                WriteObject(att);
            }
        } else {
            var query = new Dictionary<string, object>();
            if (Property != null && Property.Length > 0) query["$select"] = string.Join(",", Property);
            var uri = MicrosoftGraphUtils.JoinUriQuery(
                GraphEndpoint.V1,
                MicrosoftGraphUtils.BuildGraphPath("users", UserPrincipalName!, "messages", MessageId!, "attachments"),
                query);
            var ps = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
            ps.AddCommand("Invoke-MgGraphRequest").AddParameter("Method", "GET").AddParameter("Uri", GraphRequestRoute.ForMgGraph(uri));
            var results = ps.Invoke();
            foreach (var res in results) WriteObject(res);
        }
    }
}
