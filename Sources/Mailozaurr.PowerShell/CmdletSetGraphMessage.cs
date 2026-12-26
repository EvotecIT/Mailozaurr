using Mailozaurr;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Text.Json;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// <para type="synopsis">Marks a Microsoft Graph message as read or unread.</para>
/// <para type="description">The <c>Set-GraphMessage</c> cmdlet changes the read state of one message. Give <c>-Read</c> to mark it as read or <c>-Read:$false</c> to mark it as unread.</para>
/// </summary>
/// <example>
///   <summary>Mark a message as read</summary>
///   <code>Set-GraphMessage -UserPrincipalName 'user@example.com' -MessageId $message.Id -Read</code>
/// </example>
/// <example>
///   <summary>Mark a message as unread</summary>
///   <code>Set-GraphMessage -UserPrincipalName 'user@example.com' -MessageId $message.Id -Read:$false</code>
/// </example>
[Cmdlet(VerbsCommon.Set, "GraphMessage", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
public class CmdletSetGraphMessage : AsyncPSCmdlet {
    /// <summary>
    /// UPN of the mailbox owner containing the message.
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// Identifier of the message to modify.
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? MessageId { get; set; }

    /// <summary>
    /// Marks the message as read. Use -Read:$false to mark it as unread. Without this parameter the command stops with an error and changes nothing.
    /// </summary>
    [Parameter]
    public SwitchParameter Read { get; set; }

    /// <summary>
    /// Optional Graph connection used when updating the message.
    /// </summary>
    [Parameter(ParameterSetName = "Graph")]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }


    /// <summary>
    /// Indicates that the message should be updated using Invoke-MgGraphRequest.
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
    /// Processes the cmdlet invocation.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override Task ProcessRecordAsync() {
        if (!MyInvocation.BoundParameters.ContainsKey(nameof(Read))) {
            ThrowTerminatingError(new ErrorRecord(
                new PSArgumentException("Nothing to change. Use -Read to mark the message as read or -Read:$false to mark it as unread."),
                "NothingToChange",
                ErrorCategory.InvalidArgument,
                MessageId));
        }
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
    /// Executes the update operation using the Graph SDK.
    /// </summary>
    /// <param name="cred">Credential used to access Graph.</param>
    private async Task ProcessGraphAsync(GraphCredential cred) {
        var dryRun = !ShouldProcess(MessageId!, "Updating message via Graph");
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        MicrosoftGraphUtils.MaxConcurrentRequests = MaxConcurrentRequests;
        if (dryRun) {
            await MicrosoftGraphUtils.SetMailMessageAsync(cred, UserPrincipalName!, MessageId!, Read.IsPresent, dryRun: true);
            return;
        }
        await this.TryRequestAsync(cred, GraphRepeat.Safe, RetryCount, RetryDelayMilliseconds, signedIn => MicrosoftGraphUtils.SetMailMessageAsync(signedIn, UserPrincipalName!, MessageId!, Read.IsPresent, dryRun: false));
    }

    /// <summary>
    /// Executes the update operation using the <c>Invoke-MgGraphRequest</c> cmdlet.
    /// </summary>
    private void ProcessMgGraph() {
        if (!ShouldProcess(MessageId!, "Updating message via Graph")) {
            return;
        }
        var uri = MicrosoftGraphUtils.BuildGraphUri(
            GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath("users", UserPrincipalName!, "messages", MessageId!));
        var body = JsonSerializer.Serialize(new GraphMarkReadRequest { IsRead = Read.IsPresent }, GraphJsonContext.Default.GraphMarkReadRequest);
        var ps = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
        ps.AddCommand("Invoke-MgGraphRequest")
            .AddParameter("Method", "PATCH")
            .AddParameter("Uri", GraphRequestRoute.ForMgGraph(uri))
            .AddParameter("Body", body)
            .AddParameter("ContentType", "application/json");
        ps.Invoke();
    }
}
