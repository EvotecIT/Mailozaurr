using Mailozaurr;
using System.Collections.Generic;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Removes an inbox rule via Microsoft Graph.
/// </summary>
[Cmdlet(VerbsCommon.Remove, "GraphInboxRule", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.High)]
public sealed class CmdletRemoveGraphInboxRule : AsyncPSCmdlet {
    /// <summary>
    /// User principal name owning the inbox rule.
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// Identifier of the rule to remove.
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? RuleId { get; set; }

    /// <summary>
    /// Graph connection context.
    /// </summary>
    [Parameter(ParameterSetName = "Graph", ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }

    /// <summary>
    /// Use <c>Invoke-MgGraphRequest</c> instead of built-in logic.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "MgGraphRequest")]
    public SwitchParameter MgGraphRequest { get; set; }

    /// <summary>
    /// Request timeout in seconds.
    /// </summary>
    [Parameter]
    public int TimeoutSeconds { get; set; } = 100;

    /// <summary>
    /// <para type="description">Number of times to repeat the deletion after throttling, a server error (5xx) or a lost connection. When an earlier request got no clear answer and the item is gone by then, it counts as deleted. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
    /// </summary>
    [Parameter]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// <para type="description">Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
    /// </summary>
    [Parameter]
    public int RetryDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// Executes the cmdlet logic asynchronously.
    /// </summary>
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

    private async Task ProcessGraphAsync(GraphCredential cred) {
        var dryRun = !ShouldProcess(RuleId!, "Removing inbox rule");
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        if (dryRun) {
            await MicrosoftGraphUtils.RemoveRuleAsync(cred, UserPrincipalName!, RuleId!, dryRun: true);
            return;
        }
        await this.TryRequestAsync(cred, GraphRepeat.Deletion, RetryCount, RetryDelayMilliseconds, signedIn => MicrosoftGraphUtils.RemoveRuleAsync(signedIn, UserPrincipalName!, RuleId!, dryRun: false));
    }

    private void ProcessMgGraph() {
        if (!ShouldProcess(RuleId!, "Removing inbox rule")) {
            return;
        }
        var uri = MicrosoftGraphUtils.JoinUriQuery(
            GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath("users", UserPrincipalName!, "mailFolders", "inbox", "messageRules", RuleId!));
        var ps = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
        ps.AddCommand("Invoke-MgGraphRequest")
            .AddParameter("Method", "DELETE")
            .AddParameter("Uri", GraphRequestRoute.ForMgGraph(uri))
            .AddParameter("ContentType", "application/json");
        ps.Invoke();
    }
}
