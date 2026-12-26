using Mailozaurr;
using System.Collections.Generic;
using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Retrieves calendar events using Microsoft Graph.
/// </summary>
[Cmdlet(VerbsCommon.Get, "GraphEvent")]
[OutputType(typeof(Dictionary<string, object>))]
public sealed class CmdletGetGraphEvent : AsyncPSCmdlet {
    /// <summary>
    /// User principal name whose calendar events are retrieved.
    /// </summary>
    [Parameter(Mandatory = true)]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// Graph connection information to use for the request.
    /// </summary>
    [Parameter(ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }

    /// <summary>
    /// Additional event properties to select.
    /// </summary>
    [Parameter]
    public string[]? Property { get; set; }

    /// <summary>
    /// OData filter string applied to the query.
    /// </summary>
    [Parameter]
    public string? Filter { get; set; }

    /// <summary>
    /// Maximum number of events to return.
    /// </summary>
    [Parameter]
    public int? Limit { get; set; }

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
    /// Retrieves events for the specified user.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override Task ProcessRecordAsync() {
        var conn = DefaultSessions.RequireGraph(this, Connection);
        return ProcessGraphAsync(conn.Credential);
    }

    private async Task ProcessGraphAsync(GraphCredential cred) {
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        List<Dictionary<string, object>> events = new();
        if (!await this.TryRequestAsync(cred, GraphRepeat.Safe, RetryCount, RetryDelayMilliseconds, async signedIn => events = await MicrosoftGraphUtils.GetEventsAsync(signedIn, UserPrincipalName!, Property, Filter, Limit))) return;
        foreach (var ev in events) WriteObject(ev);
    }
}