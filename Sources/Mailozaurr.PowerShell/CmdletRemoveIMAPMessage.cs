using MailKit;
using MailKit.Net.Imap;
using Mailozaurr;
using System.Linq;
using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Removes messages from an IMAP folder by UID.
/// </summary>
/// <example>
///   <summary>Show which folder and message a deletion affects</summary>
///   <code>Remove-IMAPMessage -Client $client -Uid 10 -WhatIf</code>
/// </example>
/// <example>
///   <summary>Delete two messages from a named folder</summary>
///   <code>Remove-IMAPMessage -Client $client -Uid 10, 12 -Folder 'Archive'</code>
/// </example>
[Cmdlet(VerbsCommon.Remove, "IMAPMessage", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.High)]
public sealed class CmdletRemoveIMAPMessage : AsyncPSCmdlet {
    /// <summary>Active IMAP connection info.</summary>
    [Parameter(Position = 0, ValueFromPipeline = true)]
    [ValidateNotNull]
    public ImapConnectionInfo? Client { get; set; }

    /// <summary>UIDs of messages to delete.</summary>
    [Parameter(Mandatory = true, Position = 1)]
    public uint[]? Uid { get; set; }

    /// <summary>Folder containing the messages. Without it, the folder opened with Get-IMAPFolder or Set-IMAPFolder is used, or the inbox when none was opened. A folder given to another command doesn't change that. An empty name is refused.</summary>
    [Parameter(Position = 2)]
    [NotEmpty]
    public string? Folder { get; set; }

    /// <inheritdoc />
    protected override async Task ProcessRecordAsync() {
        var conn = Client ?? DefaultSessions.ImapSession;
        if (conn != null && conn.Data != null) {
            var folder = Folder ?? conn.Folder?.FullName;
            var dryRun = !ShouldProcess($"UID {string.Join(",", Uid ?? System.Array.Empty<uint>())} in folder {conn.DescribeFolder(Folder)}", "Deleting IMAP message");
            var uniqueIds = (Uid ?? System.Array.Empty<uint>()).Select(u => new UniqueId(u));
            await MessageRemover.DeleteAsync(conn.Data, uniqueIds, dryRun, folder, CancelToken);
        } else {
            ThrowTerminatingError(new ErrorRecord(
                new InvalidOperationException("Remove-IMAPMessage - IMAP client not provided or not connected."),
                "ClientNotConnected",
                ErrorCategory.InvalidOperation,
                null));
        }
    }
}