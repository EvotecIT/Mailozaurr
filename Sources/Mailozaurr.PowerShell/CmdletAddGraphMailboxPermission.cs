using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Text.Json;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Adds mailbox permissions via Microsoft Graph.
/// </summary>
[Cmdlet(VerbsCommon.Add, "GraphMailboxPermission", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
public class CmdletAddGraphMailboxPermission : AsyncPSCmdlet {
    /// <summary>
    /// User principal name of the mailbox owner.
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// Permission definitions when using the Graph parameter set.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "Graph")]
    [ValidateNotNullOrEmpty]
    public Hashtable[]? Permission { get; set; }

    /// <summary>
    /// Mailbox permission objects provided via the pipeline.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "Object", ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphMailboxPermission[]? MailboxPermission { get; set; }

    /// <summary>
    /// Path to a CSV file containing permission definitions.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "Csv")]
    [ValidateNotNullOrEmpty]
    public string? CsvPath { get; set; }

    /// <summary>
    /// Graph connection information.
    /// </summary>
    [Parameter(ParameterSetName = "Graph", ValueFromPipeline = true)]
    [Parameter(ParameterSetName = "Object", ValueFromPipeline = true)]
    [Parameter(ParameterSetName = "Csv", ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }

    /// <summary>
    /// Uses <c>Invoke-MgGraphRequest</c> with the sign-in of Connect-MgGraph. Use either this or -Connection, not both.
    /// </summary>
    [Parameter]
    public SwitchParameter MgGraphRequest { get; set; }

    /// <summary>
    /// Timeout for Graph requests in seconds.
    /// </summary>
    [Parameter]
    public int TimeoutSeconds { get; set; } = 100;

    /// <summary>
    /// <para type="description">Number of times to repeat the request when Microsoft Graph throttled it or could not be reached. After a server error (5xx) or a lost connection it is not repeated, because the permission could be added twice. Check the mailbox then. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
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
    protected override async Task ProcessRecordAsync() {
        if (GraphRequestRoute.UsesMgGraph(MgGraphRequest, Connection)) {
            ProcessMgGraph();
            return;
        }

        var conn = DefaultSessions.RequireGraph(this, Connection);

        if (ParameterSetName == "Csv") {
            await ProcessCsvAsync(conn.Credential);
            return;
        }

        if (ParameterSetName == "Object") {
            foreach (var perm in MailboxPermission!) {
                if (perm.UserPrincipalName == null)
                    perm.UserPrincipalName = UserPrincipalName;
                await ProcessGraphAsync(conn.Credential, perm);
            }
            return;
        }

        foreach (var ht in Permission!)
            await ProcessGraphAsync(conn.Credential, ht);
        return;
    }

    private async Task ProcessCsvAsync(GraphCredential cred) {
        var ps = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
        ps.AddCommand("Import-Csv").AddParameter("Path", CsvPath);
        var rows = ps.Invoke();
        foreach (var row in rows.OfType<PSObject>()) {
            var dict = row.Properties.ToDictionary(p => p.Name, p => (object?)p.Value!);
            await ProcessGraphAsync(cred, new Hashtable(dict));
        }
    }

    private async Task ProcessGraphAsync(GraphCredential cred, object permission) {
        var dryRun = !ShouldProcess(UserPrincipalName!, "Adding mailbox permission");
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        string body = permission switch {
            Hashtable ht => HashtableJson.Convert(ht).ToJsonString(),
            GraphMailboxPermission p => JsonSerializer.Serialize(p.ToDictionary(), MailozaurrJsonContext.Default.DictionaryStringObject),
            _ => JsonSerializer.Serialize(permission, MailozaurrJsonContext.Default.Object)
        };
        if (dryRun) {
            await MicrosoftGraphUtils.AddMailboxPermissionAsync(cred, UserPrincipalName!, body, dryRun: true);
            return;
        }
        await this.TryRequestAsync(cred, GraphRepeat.OnlyIfRefused, RetryCount, RetryDelayMilliseconds, signedIn => MicrosoftGraphUtils.AddMailboxPermissionAsync(signedIn, UserPrincipalName!, body, dryRun: false));
    }

    private void ProcessMgGraph() {
        if (!ShouldProcess(UserPrincipalName!, "Adding mailbox permission")) return;
        string body;
        if (CsvPath != null) {
            var psCsv = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
            psCsv.AddCommand("Import-Csv").AddParameter("Path", CsvPath);
            var rows = psCsv.Invoke();
            foreach (var row in rows.OfType<PSObject>()) {
                var dict = row.Properties.ToDictionary(p => p.Name, p => (object?)p.Value!);
                body = JsonSerializer.Serialize(dict, MailozaurrJsonContext.Default.DictionaryStringObject);
                InvokeMgGraph(body);
            }
        } else if (MailboxPermission != null) {
            foreach (var perm in MailboxPermission) {
                body = JsonSerializer.Serialize(perm.ToDictionary(), MailozaurrJsonContext.Default.DictionaryStringObject);
                InvokeMgGraph(body);
            }
        } else if (Permission != null) {
            foreach (var ht in Permission) {
                InvokeMgGraph(HashtableJson.Convert(ht).ToJsonString());
            }
        }
    }

    private void InvokeMgGraph(string body) {
        var uri = MicrosoftGraphUtils.BuildGraphUri(
            GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath("users", UserPrincipalName!, "permissions"));
        var ps = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
        ps.AddCommand("Invoke-MgGraphRequest")
            .AddParameter("Method", "POST")
            .AddParameter("Uri", GraphRequestRoute.ForMgGraph(uri))
            .AddParameter("Body", body)
            .AddParameter("ContentType", "application/json");
        ps.Invoke();
    }
}
