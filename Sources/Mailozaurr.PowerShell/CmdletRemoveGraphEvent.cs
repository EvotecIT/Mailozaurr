using Mailozaurr;
using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Removes a calendar event via Microsoft Graph.
/// </summary>
[Cmdlet(VerbsCommon.Remove, "GraphEvent", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.High)]
public sealed class CmdletRemoveGraphEvent : AsyncPSCmdlet {
    /// <summary>
    /// User principal name owning the event.
    /// </summary>
    [Parameter(Mandatory = true)]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// Identifier of the event to remove.
    /// </summary>
    [Parameter(Mandatory = true)]
    public string? EventId { get; set; }

    /// <summary>
    /// Graph connection context.
    /// </summary>
    [Parameter(ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }

    /// <summary>
    /// Request timeout in seconds.
    /// </summary>
    [Parameter]
    public int TimeoutSeconds { get; set; } = 100;

    /// <summary>
    /// <para type="description">Number of times to repeat the deletion after throttling, a server error (5xx) or a lost connection. When an earlier request got no clear answer and the item is gone by then, it counts as deleted.</para>
    /// </summary>
    [Parameter]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// <para type="description">Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead.</para>
    /// </summary>
    [Parameter]
    public int RetryDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// Removes the specified event via Microsoft Graph.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override Task ProcessRecordAsync() {
        var conn = DefaultSessions.RequireGraph(this, Connection);
        return ProcessGraphAsync(conn.Credential);
    }

    private async Task ProcessGraphAsync(GraphCredential cred) {
        var dryRun = !ShouldProcess(EventId!, "Removing event");
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        if (dryRun) {
            await MicrosoftGraphUtils.RemoveEventAsync(cred, UserPrincipalName!, EventId!, dryRun: true);
            return;
        }
        await this.TryRequestAsync(cred, GraphRepeat.Deletion, RetryCount, RetryDelayMilliseconds, signedIn => MicrosoftGraphUtils.RemoveEventAsync(signedIn, UserPrincipalName!, EventId!, dryRun: false));
    }
}