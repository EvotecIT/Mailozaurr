using MailKit;
using MailKit.Net.Imap;
using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Updates flags on an IMAP message.
/// </summary>
/// <example>
///   <summary>Mark a message as read</summary>
///   <code>Set-IMAPMessage -Client $client -Uid 10 -Read</code>
/// </example>
/// <example>
///   <summary>Mark a message in a named folder as unread</summary>
///   <code>Set-IMAPMessage -Client $client -Uid 10 -Unread -Folder 'Archive'</code>
/// </example>
[Cmdlet(VerbsCommon.Set, "IMAPMessage", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
public sealed class CmdletSetIMAPMessage : AsyncPSCmdlet {
    /// <summary>Active IMAP connection.</summary>
    [Parameter(Position = 0, ValueFromPipeline = true)]
    [ValidateNotNull]
    public ImapConnectionInfo? Client { get; set; }

    /// <summary>UID of the message.</summary>
    [Parameter(Mandatory = true, Position = 1)]
    public uint Uid { get; set; }

    /// <summary>Folder containing the message. Without it, the folder opened with Get-IMAPFolder or Set-IMAPFolder is used, or the inbox when none was opened. A folder given to another command doesn't change that. An empty name is refused.</summary>
    [Parameter(Position = 2)]
    [NotEmpty]
    public string? Folder { get; set; }

    /// <summary>Marks the message as read.</summary>
    [Parameter]
    public SwitchParameter Read { get; set; }

    /// <summary>Marks the message as unread.</summary>
    [Parameter]
    public SwitchParameter Unread { get; set; }

    /// <summary>
    /// Processes the cmdlet, updating message flags as requested.
    /// </summary>
    protected override async Task ProcessRecordAsync() {
        if (Read.IsPresent && Unread.IsPresent) {
            ThrowTerminatingError(new ErrorRecord(new PSArgumentException("Specify only -Read or -Unread."), "InvalidFlags", ErrorCategory.InvalidArgument, null));
            return;
        }
        if (!(Read.IsPresent || Unread.IsPresent)) {
            return;
        }
        var actionText = Read.IsPresent ? "Marking IMAP message as read" : "Marking IMAP message as unread";
        var conn = Client ?? DefaultSessions.ImapSession;
        if (conn != null && conn.Data != null) {
            var dryRun = !ShouldProcess($"UID {Uid} in folder {conn.DescribeFolder(Folder)}", actionText);
            var uid = new UniqueId(Uid);
            if (Read) {
                await MessageFlagSetter.SetFlagsAsync(conn.Data, uid, MessageFlags.Seen, true, dryRun, Folder ?? conn.Folder?.FullName, CancelToken);
            } else if (Unread) {
                await MessageFlagSetter.SetFlagsAsync(conn.Data, uid, MessageFlags.Seen, false, dryRun, Folder ?? conn.Folder?.FullName, CancelToken);
            }
        } else {
            ThrowTerminatingError(new ErrorRecord(
                new InvalidOperationException("Set-IMAPMessage - IMAP client not provided or not connected."),
                "ClientNotConnected",
                ErrorCategory.InvalidOperation,
                null));
        }
    }
}