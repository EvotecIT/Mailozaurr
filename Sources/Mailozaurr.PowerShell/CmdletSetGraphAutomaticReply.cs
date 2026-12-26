using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// <para type="synopsis">Changes the automatic replies (out of office) of a mailbox via Microsoft Graph.</para>
/// </summary>
/// <remarks>
/// <para type="description">The <c>Set-GraphAutomaticReply</c> cmdlet turns automatic replies on or off, sets their schedule and replaces the replies, for example when somebody leaves or is ill. Only the settings you give are changed. It returns the settings the mailbox has afterwards.</para>
/// <para type="description">The app registration needs the Microsoft Graph permission MailboxSettings.ReadWrite. Replies are shown as HTML, so use &lt;br&gt; for a new line.</para>
/// </remarks>
/// <example>
///   <summary>Answer everybody from now on, because somebody left</summary>
///   <code>Set-GraphAutomaticReply -UserPrincipalName "anna@contoso.com" -Status AlwaysEnabled -ExternalAudience All -InternalMessage "Anna has left. Please write to sales@contoso.com." -ExternalMessage "Please write to sales@contoso.com."</code>
/// </example>
/// <example>
///   <summary>Schedule an absence in the time zone of the mailbox owner</summary>
///   <code>Set-GraphAutomaticReply -UserPrincipalName "anna@contoso.com" -Status Scheduled -Start "2026-12-24 12:00" -End "2027-01-04 08:00" -TimeZone "Central European Standard Time" -InternalMessage "Back on 4 January."</code>
/// </example>
/// <example>
///   <summary>Turn automatic replies off and keep the texts</summary>
///   <code>Set-GraphAutomaticReply -UserPrincipalName "anna@contoso.com" -Status Disabled</code>
/// </example>
[Cmdlet(VerbsCommon.Set, "GraphAutomaticReply", SupportsShouldProcess = true)]
[OutputType(typeof(GraphAutomaticReplies))]
public sealed class CmdletSetGraphAutomaticReply : AsyncPSCmdlet {
    /// <summary>
    /// <para type="description">User principal name of the mailbox.</para>
    /// </summary>
    [Parameter(Mandatory = true)]
    [ValidateNotNullOrEmpty]
    public string? UserPrincipalName { get; set; }

    /// <summary>
    /// <para type="description">Disabled, AlwaysEnabled, or Scheduled to answer only between Start and End.</para>
    /// </summary>
    [Parameter]
    public GraphAutomaticReplyStatus? Status { get; set; }

    /// <summary>
    /// <para type="description">Start of the schedule. It is used while the status is Scheduled. A time without an offset is in -TimeZone, or in the time zone of this computer.</para>
    /// </summary>
    [Parameter]
    public DateTime? Start { get; set; }

    /// <summary>
    /// <para type="description">End of the schedule. It is used while the status is Scheduled. A time without an offset is in -TimeZone, or in the time zone of this computer.</para>
    /// </summary>
    [Parameter]
    public DateTime? End { get; set; }

    /// <summary>
    /// <para type="description">Time zone Start and End are in, such as "Central European Standard Time". PowerShell 7 also accepts names such as "Europe/Warsaw". Give plain times with it, not Get-Date, which already is in the time zone of this computer.</para>
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string? TimeZone { get; set; }

    /// <summary>
    /// <para type="description">Reply to senders in the organization, as text or HTML. An empty string removes it.</para>
    /// </summary>
    [Parameter]
    [AllowEmptyString]
    public string? InternalMessage { get; set; }

    /// <summary>
    /// <para type="description">Reply to senders outside the organization, as text or HTML. An empty string removes it.</para>
    /// </summary>
    [Parameter]
    [AllowEmptyString]
    public string? ExternalMessage { get; set; }

    /// <summary>
    /// <para type="description">Senders outside the organization who get the external reply: None, ContactsOnly or All.</para>
    /// </summary>
    [Parameter]
    public GraphAutomaticReplyAudience? ExternalAudience { get; set; }

    /// <summary>
    /// <para type="description">Graph connection from Connect-EmailGraph. Without it, the command uses the last one.</para>
    /// </summary>
    [Parameter(ValueFromPipeline = true)]
    [ValidateNotNull]
    public GraphConnectionInfo? Connection { get; set; }

    /// <summary>
    /// <para type="description">Request timeout in seconds.</para>
    /// </summary>
    [Parameter]
    public int TimeoutSeconds { get; set; } = 100;

    /// <summary>
    /// <para type="description">Number of retry attempts after a temporary failure.</para>
    /// </summary>
    [Parameter]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// <para type="description">Delay between retries in milliseconds.</para>
    /// </summary>
    [Parameter]
    public int RetryDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// Changes the automatic replies.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override async Task ProcessRecordAsync() {
        GraphCredential credential = DefaultSessions.RequireGraph(this, Connection).Credential;
        TimeZoneInfo zone = FindTimeZone();
        var update = new GraphAutomaticRepliesUpdate {
            Status = Status,
            Start = ToInstant(Start, zone, nameof(Start)),
            End = ToInstant(End, zone, nameof(End)),
            InternalMessage = InternalMessage,
            ExternalMessage = ExternalMessage,
            ExternalAudience = ExternalAudience
        };
        // Checked before asking, so -WhatIf reports a wrong schedule too.
        _ = update.ToJson();
        if (!ShouldProcess(UserPrincipalName!, "Changing automatic replies")) return;
        MicrosoftGraphUtils.TimeoutSeconds = TimeoutSeconds;
        for (int attempts = 0; ; attempts++) {
            try {
                WriteObject(await MicrosoftGraphUtils.SetAutomaticRepliesAsync(credential, UserPrincipalName!, update, CancelToken));
                return;
            } catch (Exception ex) when (ex is not (PipelineStoppedException or OperationCanceledException)) {
                WriteWarning($"Set-GraphAutomaticReply - {ex.Message}");
                if (!GraphRetryHelper.IsTransient(ex) || attempts >= RetryCount) {
                    WriteError(new ErrorRecord(ex, ex is GraphApiException ? "GraphApiError" : "GraphError", ErrorCategory.InvalidOperation, UserPrincipalName));
                    return;
                }
                await Task.Delay(GraphRetryHelper.GetRetryDelay(ex, RetryDelayMilliseconds), CancelToken);
            }
        }
    }

    private TimeZoneInfo FindTimeZone() {
        if (TimeZone == null) return TimeZoneInfo.Local;
        if (Start == null && End == null) throw new PSArgumentException("-TimeZone only applies to -Start and -End.", nameof(TimeZone));
        try {
            return TimeZoneInfo.FindSystemTimeZoneById(TimeZone);
        } catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException) {
            throw new PSArgumentException($"This computer doesn't know the time zone '{TimeZone}'. Get-TimeZone -ListAvailable shows the names.", nameof(TimeZone));
        }
    }

    private DateTimeOffset? ToInstant(DateTime? time, TimeZoneInfo zone, string name) {
        if (time is not { } value) return null;
        if (value.Kind != DateTimeKind.Unspecified) {
            // The clock time of this computer would be taken for one of the other time zone.
            if (TimeZone != null) throw new PSArgumentException($"-{name} already has a time zone. Leave out -TimeZone, or give a plain time such as '2026-12-24 12:00'.", name);
            return new DateTimeOffset(value.ToUniversalTime());
        }
        if (zone.IsInvalidTime(value)) throw new PSArgumentException($"-{name} is a time the clocks skip in {zone.Id}.", name);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(value, zone));
    }
}
