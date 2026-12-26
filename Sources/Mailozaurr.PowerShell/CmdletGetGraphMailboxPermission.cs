using System.Collections.Generic;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Retrieves mailbox permissions for a user via Microsoft Graph.
/// </summary>
[Cmdlet(VerbsCommon.Get, "GraphMailboxPermission")]
[OutputType(typeof(GraphMailboxPermission))]
public class CmdletGetGraphMailboxPermission : AsyncPSCmdlet {
    /// <summary>User principal name owning the mailbox.</summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? UserPrincipalName { get; set; }

    /// <summary>Connection to Microsoft Graph.</summary>
    [Parameter(ParameterSetName = "Graph", ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }

    /// <summary>Use Invoke-MgGraphRequest instead of built-in logic.</summary>
    [Parameter(Mandatory = true, ParameterSetName = "MgGraphRequest")]
    public SwitchParameter MgGraphRequest { get; set; }

    /// <summary>
    /// Request timeout in seconds.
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

    /// <inheritdoc />
    protected override Task ProcessRecordAsync() {
        if (ParameterSetName == "MgGraphRequest") {
            ProcessMgGraph();
            return Task.CompletedTask;
        }

        var conn = DefaultSessions.RequireGraph(this, Connection);

        return ProcessGraphAsync(conn.Credential);
    }

    private async Task ProcessGraphAsync(GraphCredential cred) {
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        List<GraphMailboxPermission> perms = new();
        if (!await this.TryRequestAsync(cred, GraphRepeat.Safe, RetryCount, RetryDelayMilliseconds, async signedIn => perms = await MicrosoftGraphUtils.GetMailboxPermissionsAsync(signedIn, UserPrincipalName!))) return;
        foreach (var p in perms) WriteObject(p);
    }

    private void ProcessMgGraph() {
        var uri = MicrosoftGraphUtils.BuildGraphUri(
            GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath("users", UserPrincipalName!, "permissions"));
        var ps = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
        ps.AddCommand("Invoke-MgGraphRequest")
            .AddParameter("Method", "GET")
            .AddParameter("Uri", GraphRequestRoute.ForMgGraph(uri));
        var results = ps.Invoke();
        foreach (var res in results) WriteObject(res);
    }
}
