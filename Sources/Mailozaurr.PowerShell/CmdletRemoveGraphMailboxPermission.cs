using System;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Removes mailbox permissions via Microsoft Graph.
/// </summary>
[Cmdlet(VerbsCommon.Remove, "GraphMailboxPermission", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.High)]
public class CmdletRemoveGraphMailboxPermission : AsyncPSCmdlet {
    /// <summary>
    /// Mailbox owner user principal name.
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// Identifier of permissions to remove.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "Graph")]
    [ValidateNotNullOrEmpty]
    public string[]? PermissionId { get; set; }

    /// <summary>
    /// Mailbox permission objects to remove.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "Object", ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphMailboxPermission[]? MailboxPermission { get; set; }

    /// <summary>
    /// Filters permissions by mailbox role.
    /// </summary>
    [Parameter(ParameterSetName = "Filter")]
    public GraphMailboxRole[]? Role { get; set; }

    /// <summary>
    /// Filters permissions by assigned users.
    /// </summary>
    [Parameter(ParameterSetName = "Filter")]
    public string[]? GrantedToUser { get; set; }

    /// <summary>
    /// Path to CSV file containing permission entries.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "Csv")]
    [ValidateNotNullOrEmpty]
    public string? CsvPath { get; set; }

    /// <summary>
    /// Graph connection to use for the request.
    /// </summary>
    [Parameter(ParameterSetName = "Graph", ValueFromPipeline = true)]
    [Parameter(ParameterSetName = "Object", ValueFromPipeline = true)]
    [Parameter(ParameterSetName = "Csv", ValueFromPipeline = true)]
    [Parameter(ParameterSetName = "Filter", ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }

    /// <summary>
    /// Switch to use <c>Invoke-MgGraphRequest</c> instead of built-in logic.
    /// </summary>
    [Parameter(ParameterSetName = "Graph")]
    [Parameter(ParameterSetName = "Object")]
    [Parameter(ParameterSetName = "Csv")]
    public SwitchParameter MgGraphRequest { get; set; }

    /// <summary>
    /// Request timeout in seconds.
    /// </summary>
    [Parameter]
    public int TimeoutSeconds { get; set; } = 100;

    /// <summary>
    /// Number of retry attempts on failure.
    /// </summary>
    [Parameter]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// Delay between retries in milliseconds.
    /// </summary>
    [Parameter]
    public int RetryDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// Removes mailbox permissions based on the provided input.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override async Task ProcessRecordAsync() {
        bool filter = ParameterSetName == "Filter";
        // Without a filter, this would remove every permission of the mailbox.
        if (filter && !(Role?.Length > 0) && !(GrantedToUser?.Length > 0)) {
            throw new PSArgumentException("Choose the permissions to remove with -PermissionId, -MailboxPermission, -CsvPath, -Role or -GrantedToUser.");
        }
        if (GraphRequestRoute.UsesMgGraph(MgGraphRequest, Connection)) {
            foreach (string id in GetPermissionIds()) {
                if (ShouldProcess(id, "Removing mailbox permission")) InvokeMgGraph(id);
            }
            return;
        }

        var conn = Connection ?? DefaultSessions.GraphSession;
        if (conn == null) {
            WriteWarning("Remove-GraphMailboxPermission - Connection not provided and no default session available.");
            return;
        }
        if (filter) {
            await ProcessFilterAsync(conn.Credential);
            return;
        }
        foreach (string id in GetPermissionIds()) await ProcessGraphAsync(conn.Credential, id);
    }

    /// <summary>Ids from the parameters or the CSV file. An entry without an id writes an error.</summary>
    private List<string> GetPermissionIds() {
        IEnumerable<string?> ids;
        if (CsvPath != null) {
            using var ps = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
            ids = ps.AddCommand("Import-Csv").AddParameter("Path", CsvPath).Invoke().Select(row => row.Properties["PermissionId"]?.Value?.ToString()).ToArray();
        } else {
            ids = MailboxPermission != null ? MailboxPermission.Select(permission => permission?.Id) : PermissionId!;
        }
        var result = new List<string>();
        foreach (string? id in ids) {
            if (!string.IsNullOrWhiteSpace(id)) result.Add(id!);
            else WriteError(new ErrorRecord(new PSArgumentException("The permission has no id, so it can't be removed."), "PermissionIdMissing", ErrorCategory.InvalidData, UserPrincipalName));
        }
        return result;
    }

    private async Task ProcessFilterAsync(GraphCredential cred) {
        var perms = await MicrosoftGraphUtils.GetMailboxPermissionsAsync(cred, UserPrincipalName!);
        var filtered = perms.AsEnumerable();
        if (Role != null && Role.Length > 0)
            filtered = filtered.Where(p => p.Roles != null && p.Roles.Intersect(Role).Any());
        if (GrantedToUser != null && GrantedToUser.Length > 0)
            filtered = filtered.Where(p => p.GrantedTo?.User != null && GrantedToUser.Contains(p.GrantedTo.User, StringComparer.OrdinalIgnoreCase));
        foreach (var p in filtered)
            if (p.Id != null) await ProcessGraphAsync(cred, p.Id);
    }

    private async Task ProcessGraphAsync(GraphCredential cred, string id) {
        var dryRun = !ShouldProcess(id, "Removing mailbox permission");
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        if (dryRun) {
            await MicrosoftGraphUtils.RemoveMailboxPermissionAsync(cred, UserPrincipalName!, id, dryRun: true);
            return;
        }
        int attempts = 0;
        Exception? lastException = null;
        do {
            try {
                await MicrosoftGraphUtils.RemoveMailboxPermissionAsync(cred, UserPrincipalName!, id, dryRun: false);
                return;
            } catch (Exception ex) {
                lastException = ex;
                WriteWarning($"Remove-GraphMailboxPermission - {ex.Message}");
                if (!Helpers.IsTransient(ex) || attempts >= RetryCount) {
                    if (ex is GraphApiException gex)
                        WriteError(new ErrorRecord(gex, "GraphApiError", ErrorCategory.InvalidOperation, null));
                    else
                        WriteError(new ErrorRecord(ex, "GraphError", ErrorCategory.InvalidOperation, null));
                    return;
                }
                if (RetryDelayMilliseconds > 0) await Task.Delay(RetryDelayMilliseconds);
            }
            attempts++;
        } while (attempts <= RetryCount);
        if (lastException is not null)
            WriteError(new ErrorRecord(lastException, "GraphError", ErrorCategory.InvalidOperation, null));
    }

    private void InvokeMgGraph(string id) {
        var uri = MicrosoftGraphUtils.BuildGraphUri(
            GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath("users", UserPrincipalName!, "permissions", id));
        var ps = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
        ps.AddCommand("Invoke-MgGraphRequest")
            .AddParameter("Method", "DELETE")
            .AddParameter("Uri", uri)
            .AddParameter("ContentType", "application/json");
        ps.Invoke();
    }
}
