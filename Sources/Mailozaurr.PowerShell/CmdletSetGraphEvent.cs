using Mailozaurr;
using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Updates an existing calendar event via Microsoft Graph.
/// </summary>
[Cmdlet(VerbsCommon.Set, "GraphEvent", SupportsShouldProcess = true)]
[OutputType(typeof(GraphEvent))]
public sealed class CmdletSetGraphEvent : AsyncPSCmdlet {
    /// <summary>
    /// User principal name owning the event.
    /// </summary>
    [Parameter(Mandatory = true)]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// Identifier of the event to update.
    /// </summary>
    [Parameter(Mandatory = true)]
    public string? EventId { get; set; }

    /// <summary>
    /// Updated event object.
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNull]
    public GraphEvent? Event { get; set; }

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
    /// <para type="description">Number of times to repeat the request when Microsoft Graph throttled it or could not be reached. After a server error (5xx) or a lost connection it is not repeated, because attendees could be notified twice. Check the mailbox then.</para>
    /// </summary>
    [Parameter]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// <para type="description">Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead.</para>
    /// </summary>
    [Parameter]
    public int RetryDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// Updates the specified event via Microsoft Graph.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override Task ProcessRecordAsync() {
        var conn = DefaultSessions.RequireGraph(this, Connection);
        return ProcessGraphAsync(conn.Credential);
    }

    private async Task ProcessGraphAsync(GraphCredential cred) {
        var dryRun = !ShouldProcess(EventId!, "Updating event");
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        if (dryRun) {
            await MicrosoftGraphUtils.UpdateEventAsync(cred, UserPrincipalName!, EventId!, Event!, dryRun: true);
            return;
        }
        GraphEvent? result = null;
        if (!await this.TryRequestAsync(cred, GraphRepeat.OnlyIfRefused, RetryCount, RetryDelayMilliseconds, async signedIn => result = await MicrosoftGraphUtils.UpdateEventAsync(signedIn, UserPrincipalName!, EventId!, Event!, dryRun: false))) return;
        WriteObject(result);
    }
}