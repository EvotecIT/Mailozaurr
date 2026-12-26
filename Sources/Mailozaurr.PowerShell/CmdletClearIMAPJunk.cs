using MailKit;
using MailKit.Net.Imap;
using Mailozaurr;
using System.Linq;
using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Clears messages from an IMAP junk folder.
/// </summary>
[Cmdlet(VerbsCommon.Clear, "IMAPJunk", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.High)]
public sealed class CmdletClearIMAPJunk : AsyncPSCmdlet {
    /// <summary>Active IMAP connection info.</summary>
    [Parameter(Position = 0, ValueFromPipeline = true)]
    [ValidateNotNull]
    public ImapConnectionInfo? Client { get; set; }

    /// <summary>Junk folder name.</summary>
    [Parameter(Position = 1)]
    public string? Folder { get; set; }

    /// <summary>
    /// When set, lists messages that would be removed without deleting them.
    /// </summary>
    [Parameter]
    public SwitchParameter Preview { get; set; }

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
    /// Skips messages when the subject contains these strings.
    /// </summary>
    [Parameter]
    public string[]? SkipSubjectContains { get; set; }

    /// <summary>
    /// Message-Id headers to exclude.
    /// </summary>
    [Parameter]
    public string[]? SkipMessageId { get; set; }

    /// <summary>
    /// IMAP UIDs to exclude from deletion.
    /// </summary>
    [Parameter]
    public uint[]? SkipUid { get; set; }

    /// <summary>
    /// Skips messages that contain attachments.
    /// </summary>
    [Parameter]
    public SwitchParameter SkipHasAttachment { get; set; }

    /// <summary>
    /// Attachment file extensions to exclude.
    /// </summary>
    [Parameter]
    public string[]? SkipAttachmentExtension { get; set; }

    /// <inheritdoc />
    protected override async Task ProcessRecordAsync() {
        // An empty name stands for the inbox.
        if (Folder != null && string.IsNullOrWhiteSpace(Folder)) MessageSelectionGuard.Stop(this, "-Folder has no name. Name the junk folder, or leave it out to clear Junk.");
        var conn = Client ?? DefaultSessions.ImapSession;
        if (conn != null && conn.Data != null) {
            var folder = Folder ?? "Junk";
            if (Preview.IsPresent) {
                await foreach (var msg in JunkCleaner.GetImapJunkAsync(
                    conn.Data,
                    folder,
                    SkipFrom,
                    SkipTo,
                    SkipSubjectContains,
                    SkipMessageId,
                    SkipUid,
                    SkipHasAttachment.IsPresent,
                    SkipAttachmentExtension,
                    CancelToken)) {
                    WriteObject(msg);
                }
                return;
            }
            var dryRun = !ShouldProcess(folder, "Clearing IMAP junk");
            await JunkCleaner.ClearImapJunkAsync(
                conn.Data,
                folder,
                SkipFrom,
                SkipTo,
                SkipSubjectContains,
                SkipMessageId,
                SkipUid,
                SkipHasAttachment.IsPresent,
                SkipAttachmentExtension,
                dryRun,
                CancelToken);
        } else {
            ThrowTerminatingError(new ErrorRecord(
                new InvalidOperationException("Clear-IMAPJunk - IMAP client not provided or not connected."),
                "ClientNotConnected",
                ErrorCategory.InvalidOperation,
                null));
        }
    }
}