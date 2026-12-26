using Mailozaurr;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Text.Json;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Moves a Microsoft Graph message to a different folder.
/// </summary>
[Cmdlet(VerbsCommon.Move, "GraphMessage", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
public class CmdletMoveGraphMessage : AsyncPSCmdlet {
    /// <summary>
    /// UPN of the mailbox owner containing the message.
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// Identifier of the message to move.
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? MessageId { get; set; }

    /// <summary>
    /// Target folder identifier where the message will be moved.
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? DestinationFolderId { get; set; }

    /// <summary>
    /// Optional Graph connection used when moving the message.
    /// </summary>
    [Parameter(ParameterSetName = "Graph")]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }


    /// <summary>
    /// Indicates that the message should be moved using Invoke-MgGraphRequest.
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
    /// <para type="description">Number of times to repeat the request when Microsoft Graph throttled it or could not be reached. After a server error (5xx) or a lost connection it is not repeated, because the message could exist twice. Check the mailbox then. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
    /// </summary>
    [Parameter]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// <para type="description">Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
    /// </summary>
    [Parameter]
    public int RetryDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// Processes the cmdlet invocation.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override Task ProcessRecordAsync() {
        switch (ParameterSetName) {
            case "Graph":
                var conn = DefaultSessions.RequireGraph(this, Connection);
                return ProcessGraphAsync(conn.Credential);
            case "MgGraphRequest":
                ProcessMgGraph();
                return Task.CompletedTask;
            default:
                return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Executes the move operation using the Graph SDK.
    /// </summary>
    /// <param name="cred">Credential used to access Graph.</param>
    private async Task ProcessGraphAsync(GraphCredential cred) {
        var dryRun = !ShouldProcess(MessageId!, "Moving Graph message");
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        MicrosoftGraphUtils.MaxConcurrentRequests = MaxConcurrentRequests;
        if (dryRun) {
            await MicrosoftGraphUtils.MoveMailMessageAsync(cred, UserPrincipalName!, MessageId!, DestinationFolderId!, dryRun: true);
            return;
        }
        await this.TryRequestAsync(cred, GraphRepeat.OnlyIfRefused, RetryCount, RetryDelayMilliseconds, signedIn => MicrosoftGraphUtils.MoveMailMessageAsync(signedIn, UserPrincipalName!, MessageId!, DestinationFolderId!, dryRun: false));
    }

    /// <summary>
    /// Executes the move operation using the <c>Invoke-MgGraphRequest</c> cmdlet.
    /// </summary>
    private void ProcessMgGraph() {
        if (!ShouldProcess(MessageId!, "Moving Graph message")) {
            return;
        }
        var uri = MicrosoftGraphUtils.BuildGraphUri(
            GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath("users", UserPrincipalName!, "messages", MessageId!, "move"));
        var body = JsonSerializer.Serialize(new GraphDestinationRequest { DestinationId = DestinationFolderId }, GraphJsonContext.Default.GraphDestinationRequest);
        var ps = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
        ps.AddCommand("Invoke-MgGraphRequest")
            .AddParameter("Method", "POST")
            .AddParameter("Uri", GraphRequestRoute.ForMgGraph(uri))
            .AddParameter("Body", body)
            .AddParameter("ContentType", "application/json");
        ps.Invoke();
    }
}
