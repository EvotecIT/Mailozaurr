using MailKit;
using MailKit.Search;
using Mailozaurr.PowerShell;
using MimeKit;
using System.Collections.Generic;
using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// <para type="synopsis">Retrieves messages from an IMAP folder using optional filters.</para>
/// <para type="description">The <c>Get-IMAPMessage</c> cmdlet fetches messages from the folder opened with <c>Get-IMAPFolder</c> or <c>Set-IMAPFolder</c>, or from the inbox when none was opened. A folder given to another command does not change that. You can filter by subject, sender, recipients, priority, date range and attachment presence, and limit the messages to a range of UIDs or positions. Only messages that are in the range and match every filter are returned. With -All, the subject, sender, recipient and date filters are ignored with a warning, or refused together with -Delete. Messages can also be deleted after retrieval.</para>
/// <remarks>
/// Use this cmdlet to retrieve and optionally delete messages from an IMAP server.
/// </remarks>
/// <seealso cref="CmdletConnectIMAP"/>
/// <seealso href="https://github.com/EvotecIT/Mailozaurr">Mailozaurr Documentation</seealso>
/// </summary>
/// <example>
///   <summary>Get all messages from the current folder</summary>
///   <code>Get-IMAPMessage -Client $client -All</code>
/// </example>
/// <example>
///   <summary>Get messages with a subject filter</summary>
///   <code>Get-IMAPMessage -Client $client -Subject 'Report'</code>
/// </example>
/// <example>
///   <summary>Get the messages with the UIDs 100 to 120</summary>
///   <code>Get-IMAPMessage -Client $client -UidStart 100 -UidEnd 120</code>
/// </example>
/// <example>
///   <summary>Get the first five messages in the folder</summary>
///   <code>Get-IMAPMessage -Client $client -SequenceStart 0 -SequenceEnd 4</code>
/// </example>
[Cmdlet(
    VerbsCommon.Get,
    "IMAPMessage",
    DefaultParameterSetName = SequenceParameterSet,
    SupportsShouldProcess = true,
    ConfirmImpact = ConfirmImpact.High)]
[OutputType(typeof(ImapMessageInfo))]
public sealed class CmdletGetIMAPMessage : AsyncPSCmdlet {
    private const string SequenceParameterSet = "Sequence";
    private const string UidParameterSet = "Uid";
    /// <summary>
    /// <para type="description">The <see cref="ImapConnectionInfo"/> object representing the active IMAP connection. This is the object returned by <c>Connect-IMAP</c>.</para>
    /// </summary>
    [Parameter(Position = 0, ValueFromPipeline = true)]
    [ValidateNotNull]
    public ImapConnectionInfo? Client { get; set; }

    /// <summary>
    /// <para type="description">Specifies the folder access mode (ReadOnly or ReadWrite). Default is ReadOnly.</para>
    /// </summary>
    [Parameter(Position = 1)]
    public FolderAccess FolderAccess { get; set; } = FolderAccess.ReadOnly;

    /// <summary>
    /// <para type="description">Position of the first message to return. The first message in the folder is 0, which is not always the oldest one. Without -SequenceEnd only this message is selected. Positions move up when earlier messages are deleted, so prefer -UidStart when you work in several steps.</para>
    /// </summary>
    [Parameter(Position = 2, ParameterSetName = SequenceParameterSet)]
    [NotEmpty]
    [ValidateRange(0, int.MaxValue)]
    public int? SequenceStart { get; set; }

    /// <summary>
    /// <para type="description">Position of the last message, which is included. It needs -SequenceStart and can be higher than the last position in the folder.</para>
    /// </summary>
    [Parameter(Position = 3, ParameterSetName = SequenceParameterSet)]
    [NotEmpty]
    [ValidateRange(0, int.MaxValue)]
    public int? SequenceEnd { get; set; }

    /// <summary>
    /// <para type="description">UID of the first message. Without -UidEnd only this message is selected.</para>
    /// </summary>
    [Parameter(Position = 2, ParameterSetName = UidParameterSet)]
    [NotEmpty]
    [ValidateRange(1u, uint.MaxValue)]
    public uint? UidStart { get; set; }

    /// <summary>
    /// <para type="description">UID of the last message, which is included. It needs -UidStart and can be higher than the last UID in the folder. UIDs without a message are skipped.</para>
    /// </summary>
    [Parameter(Position = 3, ParameterSetName = UidParameterSet)]
    [NotEmpty]
    [ValidateRange(1u, uint.MaxValue)]
    public uint? UidEnd { get; set; }

    /// <summary>
    /// <para type="description">Search queries used to match messages to retrieve.</para>
    /// </summary>
    [Parameter]
    public SearchQuery[]? SearchQuery { get; set; }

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
    /// <para type="description">Only return messages that contain attachments.</para>
    /// </summary>
    [Parameter]
    public SwitchParameter HasAttachment { get; set; }

    /// <summary>
    /// <para type="description">If set, ignores -Subject, -FromContains, -ToContains, -Since and -Before. Giving one of them writes a warning, and together with -Delete it is refused. -Priority, -HasAttachment, -SearchQuery and a range still apply.</para>
    /// </summary>
    [Parameter]
    public SwitchParameter All { get; set; }

    /// <summary>
    /// <para type="description">If set, deletes the retrieved messages. Use -WhatIf to see the folder first. The command stops before deleting anything when a filter has no value or would be ignored.</para>
    /// </summary>
    [Parameter]
    public SwitchParameter Delete { get; set; }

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
    /// Opens the inbox folder and retrieves messages if message parameters are specified.
    /// </summary>
    protected override async Task ProcessRecordAsync() {
        MessageSelectionGuard.Check(this, All.IsPresent, Delete.IsPresent,
            ignoredWithAll: new[] { nameof(Subject), nameof(FromContains), nameof(ToContains), nameof(Since), nameof(Before) },
            otherFilters: new[] { nameof(Priority), nameof(SearchQuery) });
        MessageSelectionGuard.CheckRange(this, nameof(UidStart), UidStart, nameof(UidEnd), UidEnd);
        MessageSelectionGuard.CheckRange(this, nameof(SequenceStart), SequenceStart, nameof(SequenceEnd), SequenceEnd);
        var conn = Client ?? DefaultSessions.ImapSession;
        if (conn != null && conn.Data != null) {
            var folder = conn.Folder?.FullName;

            var del = Delete.IsPresent;
            if (del && !ShouldProcess(folder ?? "INBOX", "Deleting IMAP messages")) {
                del = false;
            }

            (uint First, uint Last)? uids = UidStart is { } uid ? (uid, UidEnd ?? uid) : null;
            (int First, int Last)? positions = SequenceStart is { } position ? (position, SequenceEnd ?? position) : null;
            var found = false;
            await foreach (var message in MessageFetcher.FetchRange(
                conn.Data,
                folder,
                uids,
                positions,
                Subject,
                FromContains,
                ToContains,
                Priority,
                Since,
                Before,
                All.IsPresent,
                del,
                HasAttachment.IsPresent,
                SearchQuery,
                dryRun: false,
                CancelToken)) {
                found = true;
                WriteObject(new ImapMessageInfo(message));
            }
            if (!found && uids is { } uidRange) {
                WriteWarning($"Get-IMAPMessage - No matching message has a UID from {uidRange.First} to {uidRange.Last}.");
            } else if (!found && positions is { } range) {
                WriteWarning($"Get-IMAPMessage - No matching message is at position {range.First} to {range.Last}. The first position is 0.");
            }
        } else {
            ThrowTerminatingError(new ErrorRecord(
                new InvalidOperationException("Get-IMAPMessage - IMAP client not provided or not connected."),
                "ClientNotConnected",
                ErrorCategory.InvalidOperation,
                null));
        }
    }
}