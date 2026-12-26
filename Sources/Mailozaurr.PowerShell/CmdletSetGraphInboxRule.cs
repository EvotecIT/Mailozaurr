using Mailozaurr;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Updates an existing inbox rule via Microsoft Graph.
/// </summary>
[Cmdlet(VerbsCommon.Set, "GraphInboxRule", SupportsShouldProcess = true)]
[OutputType(typeof(GraphInboxRule))]
public sealed class CmdletSetGraphInboxRule : AsyncPSCmdlet {
    /// <summary>
    /// User principal name owning the rule.
    /// </summary>
    [Parameter(Mandatory = true)]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// Identifier of the rule to update.
    /// </summary>
    [Parameter(Mandatory = true)]
    public string? RuleId { get; set; }

    /// <summary>
    /// Hashtable representing the rule properties.
    /// </summary>
    [Parameter]
    [ValidateNotNull]
    public Hashtable? Rule { get; set; }

    /// <summary>
    /// Existing rule object used for update.
    /// </summary>
    [Parameter]
    [ValidateNotNull]
    public GraphInboxRule? RuleObject { get; set; }

    /// <summary>
    /// Graph connection context used for the update.
    /// </summary>
    [Parameter(ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }

    /// <summary>
    /// Uses <c>Invoke-MgGraphRequest</c> with the sign-in of Connect-MgGraph. Use either this or -Connection, not both.
    /// </summary>
    [Parameter]
    public SwitchParameter MgGraphRequest { get; set; }

    /// <summary>
    /// Timeout in seconds for Graph operations.
    /// </summary>
    [Parameter]
    public int TimeoutSeconds { get; set; } = 100;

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
    /// Executes the cmdlet logic asynchronously.
    /// </summary>
    protected override Task ProcessRecordAsync() {
        if (GraphRequestRoute.UsesMgGraph(MgGraphRequest, Connection)) {
            ProcessMgGraph();
            return Task.CompletedTask;
        }

        var conn = DefaultSessions.RequireGraph(this, Connection);

        return ProcessGraphAsync(conn.Credential);
    }

    private async Task ProcessGraphAsync(GraphCredential cred) {
        var dryRun = !ShouldProcess(RuleId!, "Updating inbox rule");
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        GraphInboxRule obj = GetRule();
        if (dryRun) {
            await MicrosoftGraphUtils.UpdateRuleAsync(cred, UserPrincipalName!, RuleId!, obj, dryRun: true);
            return;
        }
        GraphInboxRule? res = null;
        if (!await this.TryRequestAsync(cred, GraphRepeat.Safe, RetryCount, RetryDelayMilliseconds, async signedIn => res = await MicrosoftGraphUtils.UpdateRuleAsync(signedIn, UserPrincipalName!, RuleId!, obj, dryRun: false))) return;
        WriteObject(res);
    }

    private GraphInboxRule GetRule() {
        if (RuleObject != null) return RuleObject;
        if (Rule == null) throw new PSArgumentException("Describe the change with -Rule or -RuleObject.");
        return JsonSerializer.Deserialize(HashtableJson.Convert(Rule), GraphJsonContext.Default.GraphInboxRule)!;
    }

    private void ProcessMgGraph() {
        if (!ShouldProcess(RuleId!, "Updating inbox rule")) {
            return;
        }
        var uri = MicrosoftGraphUtils.JoinUriQuery(
            GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath("users", UserPrincipalName!, "mailFolders", "inbox", "messageRules", RuleId!));
        var body = JsonSerializer.Serialize(GetRule(), GraphJsonContext.Default.GraphInboxRule);
        var ps = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
        ps.AddCommand("Invoke-MgGraphRequest")
            .AddParameter("Method", "PATCH")
            .AddParameter("Uri", GraphRequestRoute.ForMgGraph(uri))
            .AddParameter("Body", body)
            .AddParameter("ContentType", "application/json");
        var results = ps.Invoke();
        foreach (var res in results) WriteObject(res);
    }
}
