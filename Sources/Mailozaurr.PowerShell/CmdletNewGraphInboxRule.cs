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
/// Creates a new inbox rule via Microsoft Graph.
/// </summary>
[Cmdlet(VerbsCommon.New, "GraphInboxRule", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType(typeof(GraphInboxRule))]
public sealed class CmdletNewGraphInboxRule : AsyncPSCmdlet {
    /// <summary>
    /// User principal name owning the mailbox.
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// Hashtable definition of the rule.
    /// </summary>
    [Parameter(ParameterSetName = "Graph")]
    [ValidateNotNull]
    public Hashtable? Rule { get; set; }

    /// <summary>
    /// Rule object describing the inbox rule.
    /// </summary>
    [Parameter(ParameterSetName = "Graph")]
    [ValidateNotNull]
    public GraphInboxRule? RuleObject { get; set; }

    /// <summary>
    /// Builder used to create a rule object.
    /// </summary>
    [Parameter(ParameterSetName = "Graph")]
    [ValidateNotNull]
    public GraphInboxRuleBuilder? RuleBuilder { get; set; }

    /// <summary>
    /// Display name for the new rule.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "Params")]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Order in which the rule is processed.
    /// </summary>
    [Parameter(ParameterSetName = "Params")]
    public int Sequence { get; set; }

    /// <summary>
    /// Determines if the rule is enabled.
    /// </summary>
    [Parameter(ParameterSetName = "Params")]
    public SwitchParameter Enabled { get; set; }

    /// <summary>
    /// Destination folder to move messages to.
    /// </summary>
    [Parameter(ParameterSetName = "Params")]
    public string? MoveToFolder { get; set; }

    /// <summary>
    /// Destination folder to copy messages to.
    /// </summary>
    [Parameter(ParameterSetName = "Params")]
    public string? CopyToFolder { get; set; }

    /// <summary>
    /// Deletes messages matching the rule.
    /// </summary>
    [Parameter(ParameterSetName = "Params")]
    public SwitchParameter Delete { get; set; }

    /// <summary>
    /// Addresses to forward matching messages to.
    /// </summary>
    [Parameter(ParameterSetName = "Params")]
    public string[]? ForwardTo { get; set; }

    /// <summary>
    /// Stops processing additional rules when this rule matches.
    /// </summary>
    [Parameter(ParameterSetName = "Params")]
    public new SwitchParameter StopProcessing { get; set; }

    /// <summary>
    /// Sender addresses that trigger the rule.
    /// </summary>
    [Parameter(ParameterSetName = "Params")]
    public string[]? SenderContains { get; set; }

    /// <summary>
    /// Recipients that trigger the rule.
    /// </summary>
    [Parameter(ParameterSetName = "Params")]
    public string[]? RecipientContains { get; set; }

    /// <summary>
    /// Strings that must appear in the subject.
    /// </summary>
    [Parameter(ParameterSetName = "Params")]
    public string[]? SubjectContains { get; set; }

    /// <summary>
    /// Strings that must appear in the body.
    /// </summary>
    [Parameter(ParameterSetName = "Params")]
    public string[]? BodyContains { get; set; }

    /// <summary>
    /// Message importance level to match.
    /// </summary>
    [Parameter(ParameterSetName = "Params")]
    public string? Importance { get; set; }

    /// <summary>
    /// Connection information for Microsoft Graph.
    /// </summary>
    [Parameter(ParameterSetName = "Graph", ValueFromPipeline = true)]
    [Parameter(ParameterSetName = "Params", ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }

    /// <summary>
    /// Uses <c>Invoke-MgGraphRequest</c> with the sign-in of Connect-MgGraph. Use either this or -Connection, not both.
    /// </summary>
    [Parameter]
    public SwitchParameter MgGraphRequest { get; set; }

    /// <summary>
    /// Request timeout in seconds.
    /// </summary>
    [Parameter]
    public int TimeoutSeconds { get; set; } = 100;

    /// <summary>
    /// <para type="description">Number of times to repeat the request when Microsoft Graph throttled it or could not be reached. After a server error (5xx) or a lost connection it is not repeated, because the rule could exist twice. Check the mailbox then. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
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
        var dryRun = !ShouldProcess(UserPrincipalName!, "Creating inbox rule via Graph");
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        GraphInboxRule obj = GetRule();
        if (dryRun) {
            await MicrosoftGraphUtils.NewRuleAsync(cred, UserPrincipalName!, obj, dryRun: true);
            return;
        }
        GraphInboxRule? res = null;
        if (!await this.TryRequestAsync(cred, GraphRepeat.OnlyIfRefused, RetryCount, RetryDelayMilliseconds, async signedIn => res = await MicrosoftGraphUtils.NewRuleAsync(signedIn, UserPrincipalName!, obj, dryRun: false))) return;
        WriteObject(res);
    }

    private GraphInboxRule GetRule() {
        if (ParameterSetName == "Params") return BuildFromParams();
        if (RuleBuilder != null) return RuleBuilder.Build();
        if (RuleObject != null) return RuleObject;
        if (Rule == null) throw new PSArgumentException("Describe the rule with -Rule, -RuleObject, -RuleBuilder or -DisplayName.");
        return JsonSerializer.Deserialize(HashtableJson.Convert(Rule), GraphJsonContext.Default.GraphInboxRule)!;
    }

    private void ProcessMgGraph() {
        if (!ShouldProcess(UserPrincipalName!, "Creating inbox rule via Graph")) {
            return;
        }
        var uri = MicrosoftGraphUtils.JoinUriQuery(
            GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath("users", UserPrincipalName!, "mailFolders", "inbox", "messageRules"));
        var body = JsonSerializer.Serialize(GetRule(), GraphJsonContext.Default.GraphInboxRule);
        var ps = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
        ps.AddCommand("Invoke-MgGraphRequest")
            .AddParameter("Method", "POST")
            .AddParameter("Uri", GraphRequestRoute.ForMgGraph(uri))
            .AddParameter("Body", body)
            .AddParameter("ContentType", "application/json");
        var results = ps.Invoke();
        foreach (var res in results) WriteObject(res);
    }

    private GraphInboxRule BuildFromParams() {
        var rule = new GraphInboxRule {
            DisplayName = DisplayName,
            Sequence = Sequence,
            IsEnabled = Enabled.IsPresent
        };

        if (SenderContains != null || RecipientContains != null || SubjectContains != null || BodyContains != null || Importance != null) {
            rule.Conditions = new GraphInboxRulePredicates {
                SenderContains = SenderContains != null ? new List<string>(SenderContains) : null,
                RecipientContains = RecipientContains != null ? new List<string>(RecipientContains) : null,
                SubjectContains = SubjectContains != null ? new List<string>(SubjectContains) : null,
                BodyContains = BodyContains != null ? new List<string>(BodyContains) : null,
                Importance = Importance
            };
        }

        if (!string.IsNullOrEmpty(MoveToFolder) || !string.IsNullOrEmpty(CopyToFolder) || Delete.IsPresent || ForwardTo != null || StopProcessing.IsPresent) {
            rule.Actions = new GraphInboxRuleActions {
                MoveToFolder = MoveToFolder,
                CopyToFolder = CopyToFolder,
                Delete = Delete.IsPresent ? true : null,
                ForwardTo = ForwardTo != null ? new List<GraphEmailAddress>(ForwardTo.Select(a => new GraphEmailAddress { Email = new GraphEmail { Address = a } })) : null,
                StopProcessingRules = StopProcessing.IsPresent ? true : null
            };
        }

        return rule;
    }
}
