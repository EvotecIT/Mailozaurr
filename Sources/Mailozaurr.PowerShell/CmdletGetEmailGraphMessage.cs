using Mailozaurr;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// <para type="synopsis">Retrieves mail messages for a user via Microsoft Graph.</para>
/// <para type="description">The <c>Get-EmailGraphMessage</c> cmdlet fetches messages for the specified user principal name using Microsoft Graph. It supports optional filters like subject, sender, recipient, priority and date range. Results can be limited and optionally deleted.</para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "EmailGraphMessage", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.High)]
[OutputType(typeof(GraphMessageInfo))]
public sealed class CmdletGetEmailGraphMessage : AsyncPSCmdlet {
    /// <summary>
    /// User principal name whose mailbox is queried.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "Graph")]
    [Parameter(Mandatory = true, ParameterSetName = "MgGraphRequest")]
    [ValidateNotNullOrEmpty]
    public string UserPrincipalName { get; set; } = string.Empty;

    /// <summary>
    /// Graph connection information.
    /// </summary>
    [Parameter(ParameterSetName = "Graph", ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }

    /// <summary>
    /// Message properties to select.
    /// </summary>
    [Parameter(ParameterSetName = "Graph")]
    [Parameter(ParameterSetName = "MgGraphRequest")]
    public string[]? Property { get; set; }

    /// <summary>
    /// <para type="description">Raw OData filter passed directly to Microsoft Graph.</para>
    /// </summary>
    [Parameter(ParameterSetName = "Graph")]
    [Parameter(ParameterSetName = "MgGraphRequest")]
    [Alias("ODataFilter")]
    public string? Filter { get; set; }

    /// <summary>
    /// Limits the number of returned messages.
    /// </summary>
    [Parameter(ParameterSetName = "Graph")]
    [Parameter(ParameterSetName = "MgGraphRequest")]
    public int? Limit { get; set; }

    /// <summary>
    /// Filters messages by subject text.
    /// </summary>
    [Parameter]
    public string? Subject { get; set; }

    /// <summary>
    /// Filters messages where the sender contains this value.
    /// </summary>
    [Parameter]
    public string? FromContains { get; set; }

    /// <summary>
    /// Filters messages where the recipient contains this value.
    /// </summary>
    [Parameter]
    public string? ToContains { get; set; }

    /// <summary>
    /// Filters messages by importance.
    /// </summary>
    [Parameter]
    public MessagePriority? Priority { get; set; }

    /// <summary>
    /// Retrieves messages received since this date.
    /// </summary>
    [Parameter]
    public DateTime? Since { get; set; }

    /// <summary>
    /// Retrieves messages received before this date.
    /// </summary>
    [Parameter]
    public DateTime? Before { get; set; }

    /// <summary>
    /// Filters messages that have attachments.
    /// </summary>
    [Parameter]
    public SwitchParameter HasAttachment { get; set; }

    /// <summary>
    /// Ignores -Subject, -FromContains, -ToContains, -Priority, -Since and -Before. Giving one of them writes a warning, and together with -Delete it is refused. -Filter, -HasAttachment and -Limit still apply.
    /// </summary>
    [Parameter]
    public SwitchParameter All { get; set; }

    /// <summary>
    /// Deletes every message that is returned. With -MgGraphRequest too, where the messages are then returned the same way as with a connection. The command stops before the first request when a filter has no value or would be ignored.
    /// </summary>
    [Parameter]
    public SwitchParameter Delete { get; set; }

    /// <summary>
    /// When specified, uses Invoke-MgGraphRequest for the operation.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "MgGraphRequest")]
    public SwitchParameter MgGraphRequest { get; set; }

    /// <summary>
    /// Request timeout in seconds.
    /// </summary>
    [Parameter]
    public int TimeoutSeconds { get; set; } = 100;

    /// <summary>
    /// Maximum number of concurrent Graph requests.
    /// </summary>
    [Parameter]
    public int MaxConcurrentRequests { get; set; } = 5;

    /// <summary>
    /// <para type="description">Number of times to repeat the request after throttling, a server error (5xx) or a lost connection. It applies to -Delete too: when an earlier deletion got no clear answer and the message is gone by then, it counts as deleted. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
    /// </summary>
    [Parameter]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// <para type="description">Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
    /// </summary>
    [Parameter]
    public int RetryDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// Retrieves messages using either built-in logic or Invoke-MgGraphRequest.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override Task ProcessRecordAsync() {
        MessageSelectionGuard.Check(this, All.IsPresent, Delete.IsPresent,
            ignoredWithAll: new[] { nameof(Subject), nameof(FromContains), nameof(ToContains), nameof(Priority), nameof(Since), nameof(Before) },
            otherFilters: new[] { nameof(Filter), nameof(Limit) },
            unused: Array.Empty<string>());
        // The first message is read before the limit is checked.
        if (Delete.IsPresent && Limit < 1) MessageSelectionGuard.Stop(this, "-Limit has to be at least 1 with -Delete. Leave it out to delete every message that matches.");
        var upn = UserPrincipalName;

        if (ParameterSetName == "MgGraphRequest") {
            return ProcessMgGraph(upn);
        }

        var conn = DefaultSessions.RequireGraph(this, Connection);

        return ProcessGraphAsync(conn.Credential, upn);
    }

    /// <summary>
    /// Executes the Graph API calls to fetch messages.
    /// </summary>
    private async Task ProcessGraphAsync(GraphCredential cred, string userPrincipalName) {
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        MicrosoftGraphUtils.MaxConcurrentRequests = MaxConcurrentRequests;
        var filter = BuildFilter(Filter);
        bool delete = Delete.IsPresent && ShouldProcess(userPrincipalName, "Deleting Graph messages");
        List<Dictionary<string, object>> messages = new();
        if (!await this.TryRequestAsync(cred, GraphRepeat.Safe, RetryCount, RetryDelayMilliseconds, async signedIn => messages = await MicrosoftGraphUtils.GetMailMessagesAsync(signedIn, userPrincipalName, Property, filter, Limit))) return;
        foreach (var msg in messages) {
            WriteObject(new GraphMessageInfo(msg, userPrincipalName));
            // Each deletion is repeated on its own, so no message is written twice.
            if (delete && msg.TryGetValue("id", out var idObj) && idObj is string id &&
                !await this.TryRequestAsync(cred, GraphRepeat.Deletion, RetryCount, RetryDelayMilliseconds, signedIn => MicrosoftGraphUtils.DeleteMailMessageAsync(signedIn, userPrincipalName, id))) return;
        }
    }

    /// <summary>
    /// Uses Invoke-MgGraphRequest to retrieve messages.
    /// </summary>
    private Task ProcessMgGraph(string userPrincipalName) {
        var filter = BuildFilter(Filter);
        var query = new Dictionary<string, object>();
        if (!string.IsNullOrWhiteSpace(filter)) query["$filter"] = filter;
        var properties = Property ?? Array.Empty<string>();
        // Deleting needs the id.
        if (Delete.IsPresent && properties.Length > 0 && !properties.Contains("id", StringComparer.OrdinalIgnoreCase)) properties = properties.Append("id").ToArray();
        if (properties.Length > 0) query["$select"] = string.Join(",", properties);
        if (Limit.HasValue) query["$top"] = Limit.Value.ToString();
        var uri = MicrosoftGraphUtils.JoinUriQuery(
            GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath("users", userPrincipalName, "messages"),
            query);
        if (Delete.IsPresent) {
            bool delete = ShouldProcess(userPrincipalName, "Deleting Graph messages");
            foreach (var message in GraphRequestRoute.List(this, uri, Limit)) {
                WriteObject(new GraphMessageInfo(message, userPrincipalName));
                if (delete && message.TryGetValue("id", out var idObj) && idObj is string id) {
                    GraphRequestRoute.Delete(this, MicrosoftGraphUtils.BuildGraphUri(GraphEndpoint.V1, MicrosoftGraphUtils.BuildGraphPath("users", userPrincipalName, "messages", id)));
                }
            }
            return Task.CompletedTask;
        }

        var ps = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
        var parameters = new Hashtable { { "Method", "GET" }, { "Uri", GraphRequestRoute.ForMgGraph(uri) } };
        ps.AddCommand("Invoke-MgGraphRequest");
        ps.AddParameters(parameters);
        var results = ps.Invoke();
        foreach (var res in results) {
            WriteObject(res);
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Combines built-in conditions with a raw OData filter.
    /// </summary>
    private string BuildFilter(string? rawFilter) {
        var filters = new List<string>();
        if (!All.IsPresent) {
            if (!string.IsNullOrWhiteSpace(Subject)) {
                filters.Add($"contains(subject,'{Subject!.Replace("'", "''")}')");
            }
            if (!string.IsNullOrWhiteSpace(FromContains)) {
                filters.Add($"contains(from/emailAddress/address,'{FromContains!.Replace("'", "''")}')");
            }
            if (!string.IsNullOrWhiteSpace(ToContains)) {
                filters.Add($"toRecipients/any(r:contains(r/emailAddress/address,'{ToContains!.Replace("'", "''")}'))");
            }
            if (Priority.HasValue) {
                filters.Add($"importance eq '{Priority.Value.ToString().ToLowerInvariant()}'");
            }
            if (Since.HasValue) {
                filters.Add($"receivedDateTime ge {Since.Value.ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ}");
            }
            if (Before.HasValue) {
                filters.Add($"receivedDateTime le {Before.Value.ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ}");
            }
        }
        if (HasAttachment.IsPresent) {
            filters.Add("hasAttachments eq true");
        }
        var filter = string.Join(" and ", filters);
        if (!string.IsNullOrWhiteSpace(rawFilter)) {
            filter = string.IsNullOrWhiteSpace(filter) ? rawFilter! : $"{filter} and ({rawFilter})";
        }
        return filter;
    }
}
