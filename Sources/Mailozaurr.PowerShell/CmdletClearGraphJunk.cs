using Mailozaurr;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Clears the Junk Email folder via Microsoft Graph.
/// </summary>
[Cmdlet(VerbsCommon.Clear, "GraphJunk", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.High)]
public sealed class CmdletClearGraphJunk : AsyncPSCmdlet {
    /// <summary>
    /// User principal name of the mailbox to clean.
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// Connection information for Microsoft Graph.
    /// </summary>
    [Parameter(ParameterSetName = "Graph", ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }

    /// <summary>
    /// Returns the Microsoft Graph request payload instead of sending it.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "MgGraphRequest")]
    public SwitchParameter MgGraphRequest { get; set; }

    /// <summary>
    /// Additional message properties to retrieve.
    /// </summary>
    [Parameter]
    public string[]? Property { get; set; }

    /// <summary>
    /// When present, only outputs the messages that would be removed.
    /// </summary>
    [Parameter]
    public SwitchParameter Preview { get; set; }

    /// <summary>
    /// Message identifiers that should not be removed.
    /// </summary>
    [Parameter]
    public string[]? SkipId { get; set; }

    /// <summary>
    /// Sender addresses to exclude from deletion.
    /// </summary>
    [Parameter]
    public string[]? SkipFrom { get; set; }

    /// <summary>
    /// Recipient addresses to exclude from deletion.
    /// </summary>
    [Parameter]
    public string[]? SkipTo { get; set; }

    /// <summary>
    /// Skips messages when the subject contains any of these strings.
    /// </summary>
    [Parameter]
    public string[]? SkipSubjectContains { get; set; }

    /// <summary>
    /// Skip messages that have attachments.
    /// </summary>
    [Parameter]
    public SwitchParameter SkipHasAttachment { get; set; }

    /// <summary>
    /// Attachment file extensions to exclude.
    /// </summary>
    [Parameter]
    public string[]? SkipAttachmentExtension { get; set; }

    /// <summary>
    /// Timeout for Graph requests in seconds.
    /// </summary>
    [Parameter]
    public int TimeoutSeconds { get; set; } = 100;

    /// <summary>
    /// Maximum number of concurrent Graph requests.
    /// </summary>
    [Parameter]
    public int MaxConcurrentRequests { get; set; } = 5;

    /// <summary>
    /// <para type="description">Number of times to repeat the request after throttling, a server error (5xx) or a lost connection. When an earlier deletion got no clear answer and the message is gone by then, it counts as deleted. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
    /// </summary>
    [Parameter]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// <para type="description">Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.</para>
    /// </summary>
    [Parameter]
    public int RetryDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// Executes the cmdlet logic based on the provided parameter set.
    /// </summary>
    /// <returns>The asynchronous task representing the operation.</returns>
    protected override Task ProcessRecordAsync() {
        switch (ParameterSetName) {
            case "Graph":
                var conn = DefaultSessions.RequireGraph(this, Connection);
                if (Preview.IsPresent) {
                    return ProcessPreviewGraphAsync(conn.Credential);
                }
                return ProcessGraphAsync(conn.Credential);
            case "MgGraphRequest":
                if (Preview.IsPresent) {
                    ProcessPreviewMgGraph();
                } else {
                    ProcessMgGraph();
                }
                return Task.CompletedTask;
            default:
                return Task.CompletedTask;
        }
    }

    private async Task ProcessGraphAsync(GraphCredential cred) {
        var dryRun = !ShouldProcess(UserPrincipalName!, "Clearing Graph junk");
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        MicrosoftGraphUtils.MaxConcurrentRequests = MaxConcurrentRequests;
        if (dryRun) {
            return;
        }
        List<string> ids = new();
        // Checking attachments can take longer than one token is valid, so the listing signs in on its own.
        if (!await this.TryRequestAsync(cred, GraphRepeat.Safe, RetryCount, RetryDelayMilliseconds, async _ => ids = await MicrosoftGraphUtils.GetJunkMailIdsAsync(
            cred, UserPrincipalName!, SkipId, SkipFrom, SkipTo, SkipSubjectContains, SkipHasAttachment.IsPresent, SkipAttachmentExtension))) return;
        foreach (string id in ids) {
            if (!await this.TryRequestAsync(cred, GraphRepeat.Deletion, RetryCount, RetryDelayMilliseconds, signedIn => MicrosoftGraphUtils.DeleteMailMessageAsync(signedIn, UserPrincipalName!, id))) return;
        }
    }

    private async Task ProcessPreviewGraphAsync(GraphCredential cred) {
        var props = new List<string>();
        if (Property != null && Property.Length > 0) props.AddRange(Property);
        if (!props.Contains("id")) props.Add("id");
        if (!props.Contains("bodyPreview")) props.Add("bodyPreview");
        if (SkipFrom != null && !props.Contains("from")) props.Add("from");
        if (SkipTo != null && !props.Contains("toRecipients")) props.Add("toRecipients");
        if (SkipSubjectContains != null && !props.Contains("subject")) props.Add("subject");
        if ((SkipHasAttachment.IsPresent || SkipAttachmentExtension != null) && !props.Contains("hasAttachments")) props.Add("hasAttachments");

        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        List<Dictionary<string, object>> messages = new();
        if (!await this.TryRequestAsync(cred, GraphRepeat.Safe, RetryCount, RetryDelayMilliseconds, async _ => messages = await MicrosoftGraphUtils.GetJunkMailMessagesAsync(
            cred,
            UserPrincipalName!,
            props,
            SkipId,
            SkipFrom,
            SkipTo,
            SkipSubjectContains,
            SkipHasAttachment.IsPresent,
            SkipAttachmentExtension))) return;

        foreach (var msg in messages) {
            WriteObject(PSObject.AsPSObject(msg));
        }
    }

    private void ProcessMgGraph() {
        if (!ShouldProcess(UserPrincipalName!, "Clearing Graph junk")) return;
        foreach (var message in GetMgGraphJunk(new List<string>())) {
            if (message.TryGetValue("id", out var idObj) && idObj is string id && !string.IsNullOrWhiteSpace(id)) {
                GraphRequestRoute.Delete(this, MicrosoftGraphUtils.BuildGraphUri(GraphEndpoint.V1, MicrosoftGraphUtils.BuildGraphPath("users", UserPrincipalName!, "messages", id)));
            }
        }
    }

    private void ProcessPreviewMgGraph() {
        var properties = new List<string>(Property ?? Array.Empty<string>());
        if (!properties.Contains("bodyPreview")) properties.Add("bodyPreview");
        foreach (var message in GetMgGraphJunk(properties)) WriteObject(PSObject.AsPSObject(message));
    }

    /// <summary>Lists the junk messages that no skip parameter keeps.</summary>
    private List<Dictionary<string, object>> GetMgGraphJunk(List<string> properties) {
        if (!properties.Contains("id")) properties.Add("id");
        if (SkipFrom != null && !properties.Contains("from")) properties.Add("from");
        if (SkipTo != null && !properties.Contains("toRecipients")) properties.Add("toRecipients");
        if (SkipSubjectContains != null && !properties.Contains("subject")) properties.Add("subject");
        if ((SkipHasAttachment.IsPresent || SkipAttachmentExtension != null) && !properties.Contains("hasAttachments")) properties.Add("hasAttachments");
        var messages = GraphRequestRoute.List(this, MicrosoftGraphUtils.JoinUriQuery(
            GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath("users", UserPrincipalName!, "mailFolders", "junkemail", "messages"),
            new Dictionary<string, object> { ["$select"] = string.Join(",", properties) }));
        messages = MicrosoftGraphUtils.FilterJunkMessages(messages, SkipId, SkipFrom, SkipTo, SkipSubjectContains, SkipHasAttachment.IsPresent);
        if (SkipAttachmentExtension == null || SkipAttachmentExtension.Length == 0) return messages;
        return messages.Where(message => !HasSkippedAttachment(message)).ToList();
    }

    private bool HasSkippedAttachment(Dictionary<string, object> message) {
        if (!message.TryGetValue("hasAttachments", out var has) || has is not true || !message.TryGetValue("id", out var idObj) || idObj is not string id) return false;
        return GraphRequestRoute.List(this, MicrosoftGraphUtils.JoinUriQuery(
                GraphEndpoint.V1,
                MicrosoftGraphUtils.BuildGraphPath("users", UserPrincipalName!, "messages", id, "attachments"),
                new Dictionary<string, object> { ["$select"] = "name" }))
            .Any(attachment => attachment.TryGetValue("name", out var name) && name is string text &&
                SkipAttachmentExtension!.Any(extension => extension.Trim().TrimStart('.') is { Length: > 0 } skipped &&
                    string.Equals(skipped, System.IO.Path.GetExtension(text).TrimStart('.'), StringComparison.OrdinalIgnoreCase)));
    }
}
