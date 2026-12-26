using Mailozaurr;
using System;
using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Retrieves detailed mailbox statistics via Microsoft Graph, including
/// message and folder counts as well as attachment sizes.
/// </summary>
[Cmdlet(VerbsCommon.Get, "GraphMailboxStatistics")]
[OutputType(typeof(GraphMailboxStatistics))]
public class CmdletGetGraphMailboxStatistics : AsyncPSCmdlet {
    /// <summary>
    /// User principal name for the mailbox being queried.
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// Existing Graph connection to use for requests.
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
    /// <para type="description">Number of times to repeat the request after throttling, a server error (5xx) or a lost connection.</para>
    /// </summary>
    [Parameter]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// <para type="description">Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead.</para>
    /// </summary>
    [Parameter]
    public int RetryDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// Retrieves mailbox statistics for the specified user.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override Task ProcessRecordAsync() {
        var conn = DefaultSessions.RequireGraph(this, Connection);

        return ProcessGraphAsync(conn.Credential);
    }

    private async Task ProcessGraphAsync(GraphCredential cred) {
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        GraphMailboxStatistics? stats = null;
        if (!await this.TryRequestAsync(cred, GraphRepeat.Safe, RetryCount, RetryDelayMilliseconds, async signedIn => stats = await MicrosoftGraphUtils.GetMailboxStatisticsAsync(signedIn, UserPrincipalName!))) return;
        WriteObject(stats);
    }
}