using Mailozaurr;
using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Creates a new calendar event via Microsoft Graph.
/// </summary>
[Cmdlet(VerbsCommon.New, "GraphEvent", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType(typeof(GraphEvent))]
public sealed class CmdletNewGraphEvent : AsyncPSCmdlet {
    /// <summary>
    /// User principal name owning the calendar.
    /// </summary>
    [Parameter(Mandatory = true)]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// Event object to create.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "Event")]
    [ValidateNotNull]
    public GraphEvent? Event { get; set; }

    /// <summary>
    /// Builder used to construct the event.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "Builder")]
    [ValidateNotNull]
    public GraphEventBuilder? EventBuilder { get; set; }

    /// <summary>
    /// Graph connection context for the request.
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
    /// <para type="description">Number of times to repeat the request when Microsoft Graph throttled it or could not be reached. After a server error (5xx) or a lost connection it is not repeated, because the event could exist twice and attendees be invited twice. Check the mailbox then.</para>
    /// </summary>
    [Parameter]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// <para type="description">Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead.</para>
    /// </summary>
    [Parameter]
    public int RetryDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// Creates the event using Microsoft Graph.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override Task ProcessRecordAsync() {
        var conn = DefaultSessions.RequireGraph(this, Connection);
        return ProcessGraphAsync(conn.Credential);
    }

    private async Task ProcessGraphAsync(GraphCredential cred) {
        var dryRun = !ShouldProcess(UserPrincipalName!, "Creating Graph event");
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        GraphEvent toCreate = ParameterSetName == "Builder" ? EventBuilder! : Event!;
        if (dryRun) {
            await MicrosoftGraphUtils.NewEventAsync(cred, UserPrincipalName!, toCreate, dryRun: true);
            return;
        }
        GraphEvent? result = null;
        if (!await this.TryRequestAsync(cred, GraphRepeat.OnlyIfRefused, RetryCount, RetryDelayMilliseconds, async signedIn => result = await MicrosoftGraphUtils.NewEventAsync(signedIn, UserPrincipalName!, toCreate, dryRun: false))) return;
        WriteObject(result);
    }
}