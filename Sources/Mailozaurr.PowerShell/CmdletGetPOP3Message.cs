using Mailozaurr.PowerShell;
using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// <para type="synopsis">Retrieves messages from a POP3 mailbox with optional filters.</para>
/// <para type="description">The <c>Get-POP3Message</c> cmdlet fetches messages from a POP3 mailbox using the provided <see cref="PopConnectionInfo"/> object. It supports filtering by subject, sender, recipients, priority, date range and attachment presence, and can be limited to a range of messages. Only messages that are in the range and match every filter are returned. With -All, the subject, sender, recipient, priority and date filters are ignored with a warning, or refused together with -Delete. Messages can be removed after retrieval using <c>-Delete</c>.</para>
/// <remarks>
/// Use this cmdlet to enumerate or download messages from a POP3 mailbox for backup, migration, or processing.
/// </remarks>
/// <seealso cref="CmdletConnectPOP3"/>
/// <seealso href="https://github.com/EvotecIT/Mailozaurr">Mailozaurr Documentation</seealso>
/// </summary>
/// <example>
///   <summary>Get messages from a POP3 mailbox with a subject filter</summary>
///   <code>Get-POP3Message -Client $client -Subject 'Report'</code>
/// </example>
/// <example>
///   <summary>Get all messages from a POP3 mailbox and delete them</summary>
///   <code>Get-POP3Message -Client $client -All -Delete</code>
/// </example>
/// <example>
///   <summary>Get the first five messages from a POP3 mailbox</summary>
///   <code>Get-POP3Message -Client $client -Index 0 -Count 5</code>
/// </example>
[Cmdlet(VerbsCommon.Get, "POP3Message", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.High)]
[OutputType(typeof(Pop3MessageInfo))]
public sealed class CmdletGetPOP3Message : AsyncPSCmdlet {
    /// <summary>
    /// <para type="description">The <see cref="PopConnectionInfo"/> object representing the active POP3 connection. This is the object returned by <c>Connect-POP3</c>.</para>
    /// </summary>
    [Parameter(Position = 0, ValueFromPipeline = true)]
    [ValidateNotNull]
    public PopConnectionInfo? Client { get; set; }

    /// <summary>
    /// <para type="description">Index of the first message. The first message in the mailbox is 0, which is also the start when only -Count is given. Without -Count only this message is selected. Without -Index and -Count every message is. The numbers stay the same until you disconnect, also after deleting messages.</para>
    /// </summary>
    [Parameter(Position = 1)]
    [NotEmpty]
    [ValidateRange(0, int.MaxValue)]
    public int Index { get; set; }

    /// <summary>
    /// <para type="description">Number of messages to look at, starting from <c>Index</c>. It is 1 when only -Index is given. The filters apply to these messages, so fewer can be returned.</para>
    /// </summary>
    [Parameter(Position = 2)]
    [NotEmpty]
    [ValidateRange(1, int.MaxValue)]
    public int Count { get; set; } = 1;

    /// <summary>
    /// <para type="description">If set, ignores -Subject, -FromContains, -ToContains, -Priority, -Since and -Before. Giving one of them writes a warning, and together with -Delete it is refused. -HasAttachment, -Index and -Count still apply.</para>
    /// </summary>
    [Parameter()]
    public SwitchParameter All { get; set; }

    /// <summary>
    /// <para type="description">Only return messages containing this text in the subject.</para>
    /// </summary>
    [Parameter]
    public string? Subject { get; set; }

    /// <summary>
    /// <para type="description">Only return messages sent from addresses matching this value.</para>
    /// </summary>
    [Parameter]
    public string? FromContains { get; set; }

    /// <summary>
    /// <para type="description">Only return messages sent to addresses matching this value.</para>
    /// </summary>
    [Parameter]
    public string? ToContains { get; set; }

    /// <summary>
    /// <para type="description">Only return messages with the specified priority.</para>
    /// </summary>
    [Parameter]
    public MessagePriority? Priority { get; set; }

    /// <summary>
    /// <para type="description">Return messages delivered on or after this date.</para>
    /// </summary>
    [Parameter]
    public DateTime? Since { get; set; }

    /// <summary>
    /// <para type="description">Return messages delivered on or before this date.</para>
    /// </summary>
    [Parameter]
    public DateTime? Before { get; set; }

    /// <summary>
    /// <para type="description">Only return messages that contain attachments.</para>
    /// </summary>
    [Parameter]
    public SwitchParameter HasAttachment { get; set; }

    /// <summary>
    /// <para type="description">If set, deletes the retrieved messages. The command stops before deleting anything when a filter has no value or would be ignored.</para>
    /// </summary>
    [Parameter]
    public SwitchParameter Delete { get; set; }

    /// <summary>
    /// Retrieves one or more messages from the POP3 mailbox.
    /// </summary>
    protected override async Task ProcessRecordAsync() {
        MessageSelectionGuard.Check(this, All.IsPresent, Delete.IsPresent,
            ignoredWithAll: new[] { nameof(Subject), nameof(FromContains), nameof(ToContains), nameof(Priority), nameof(Since), nameof(Before) },
            otherFilters: Array.Empty<string>());
        var conn = Client ?? DefaultSessions.Pop3Session;
        if (conn != null && conn.Data != null) {
            if (!conn.IsConnected) {
                WriteWarning("Get-POP3Message - Client is not connected.");
                return;
            }

            var delete = Delete.IsPresent;
            if (delete && !ShouldProcess(string.IsNullOrWhiteSpace(conn.Uri) ? "POP3 mailbox" : conn.Uri, "Deleting POP3 messages")) {
                delete = false;
            }

            var hasRange = MyInvocation.BoundParameters.ContainsKey(nameof(Index)) || MyInvocation.BoundParameters.ContainsKey(nameof(Count));
            var found = false;
            await foreach (var message in MessageFetcher.FetchRange(
                conn.Data,
                Index,
                hasRange ? Count : int.MaxValue,
                Subject,
                FromContains,
                ToContains,
                Priority,
                Since,
                Before,
                All.IsPresent,
                delete,
                HasAttachment.IsPresent,
                dryRun: false,
                CancelToken)) {
                found = true;
                WriteObject(new Pop3MessageInfo(message));
            }
            if (hasRange && !found) {
                WriteWarning($"Get-POP3Message - No matching message is in the range that starts at -Index {Index} with -Count {Count}. The mailbox has {conn.Data.Count} message(s), and the first index is 0.");
            }
        } else {
            ThrowTerminatingError(new ErrorRecord(
                new InvalidOperationException("Get-POP3Message - POP3 client not provided or not connected."),
                "ClientNotConnected",
                ErrorCategory.InvalidOperation,
                null));
        }
    }
}