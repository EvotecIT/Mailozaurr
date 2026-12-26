using Mailozaurr;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Text.Json;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Moves a Microsoft Graph mail folder.
/// </summary>
[Cmdlet(VerbsCommon.Move, "GraphFolder", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
public class CmdletMoveGraphFolder : AsyncPSCmdlet {
    private const string ParentParameterSet = "Parent";
    private const string RootParameterSet = "Root";
    /// <summary>User principal name owning the folder.</summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? UserPrincipalName { get; set; }

    /// <summary>Identifier of the folder to move.</summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? FolderId { get; set; }

    /// <summary>Identifier of the destination folder.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ParentParameterSet)]
    [ValidateNotNullOrEmpty]
    public string? DestinationFolderId { get; set; }

    /// <summary>Move folder to the root.</summary>
    [Parameter(Mandatory = true, ParameterSetName = RootParameterSet)]
    public SwitchParameter Root { get; set; }

    /// <summary>Connection information for Microsoft Graph.</summary>
    [Parameter]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }

    /// <summary>Uses <c>Invoke-MgGraphRequest</c> with the sign-in of Connect-MgGraph. Use either this or -Connection, not both.</summary>
    [Parameter]
    public SwitchParameter MgGraphRequest { get; set; }

    /// <summary>Request timeout in seconds.</summary>
    [Parameter]
    public int TimeoutSeconds { get; set; } = 100;

    /// <summary>
    /// Maximum number of concurrent requests during the move operation.
    /// </summary>
    [Parameter]
    public int MaxConcurrentRequests { get; set; } = 5;

    /// <summary>
    /// <para type="description">Number of times to repeat the request when Microsoft Graph throttled it or could not be reached. After a server error (5xx) or a lost connection it is not repeated, because the folder may have been moved already. Check the mailbox then. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
    /// </summary>
    [Parameter]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// <para type="description">Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
    /// </summary>
    [Parameter]
    public int RetryDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// Moves a folder within a mailbox using Microsoft Graph.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override Task ProcessRecordAsync() {
        if (GraphRequestRoute.UsesMgGraph(MgGraphRequest, Connection)) {
            ProcessMgGraph();
            return Task.CompletedTask;
        }
        var conn = DefaultSessions.RequireGraph(this, Connection);
        return ProcessGraphAsync(conn.Credential);
    }

    private async Task ProcessGraphAsync(GraphCredential cred) {
        var dryRun = !ShouldProcess(FolderId!, "Moving Graph folder");
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        MicrosoftGraphUtils.MaxConcurrentRequests = MaxConcurrentRequests;
        var dest = ParameterSetName == RootParameterSet ? "msgfolderroot" : DestinationFolderId!;
        if (dryRun) {
            await MicrosoftGraphUtils.MoveFolderAsync(cred, UserPrincipalName!, FolderId!, dest, dryRun: true);
            return;
        }
        await this.TryRequestAsync(cred, GraphRepeat.OnlyIfRefused, RetryCount, RetryDelayMilliseconds, signedIn => MicrosoftGraphUtils.MoveFolderAsync(signedIn, UserPrincipalName!, FolderId!, dest, dryRun: false));
    }

    private void ProcessMgGraph() {
        if (!ShouldProcess(FolderId!, "Moving Graph folder")) {
            return;
        }
        var dest = ParameterSetName == RootParameterSet ? "msgfolderroot" : DestinationFolderId;
        var uri = MicrosoftGraphUtils.BuildGraphUri(
            GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath("users", UserPrincipalName!, "mailFolders", FolderId!, "move"));
        var body = JsonSerializer.Serialize(new GraphDestinationRequest { DestinationId = dest }, GraphJsonContext.Default.GraphDestinationRequest);
        var ps = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
        ps.AddCommand("Invoke-MgGraphRequest")
            .AddParameter("Method", "POST")
            .AddParameter("Uri", GraphRequestRoute.ForMgGraph(uri))
            .AddParameter("Body", body)
            .AddParameter("ContentType", "application/json");
        ps.Invoke();
    }
}
