using MailKit;
using MailKit.Net.Imap;
using Mailozaurr;
using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// <para type="synopsis">Moves an IMAP message to another folder.</para>
/// <para type="description">The <c>Move-IMAPMessage</c> cmdlet moves a message identified by its UID from the source folder to the destination folder.</para>
/// <remarks>
/// Use this cmdlet to organize messages on an IMAP server.
/// </remarks>
/// <seealso cref="CmdletConnectIMAP"/>
/// <seealso href="https://github.com/EvotecIT/Mailozaurr">Mailozaurr Documentation</seealso>
/// </summary>
/// <example>
///   <summary>Move a message to Archive</summary>
///   <code>Move-IMAPMessage -Client $client -Uid 10 -SourceFolder "INBOX" -DestinationFolder "Archive"</code>
/// </example>
[Cmdlet(VerbsCommon.Move, "IMAPMessage", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
public sealed class CmdletMoveIMAPMessage : AsyncPSCmdlet {
    /// <summary>
    /// <para type="description">The <see cref="ImapConnectionInfo"/> object representing the active IMAP connection. This is the object returned by <c>Connect-IMAP</c>.</para>
    /// </summary>
    [Parameter(Position = 0, ValueFromPipeline = true)]
    [ValidateNotNull]
    public ImapConnectionInfo? Client { get; set; }

    /// <summary>
    /// <para type="description">UID of the message to move.</para>
    /// </summary>
    [Parameter(Mandatory = true, Position = 1)]
    public uint Uid { get; set; }

    /// <summary>
    /// <para type="description">Source folder of the message. Without it, the folder opened with Get-IMAPFolder or Set-IMAPFolder is used, or the inbox when none was opened. A folder given to another command doesn't change that. An empty name is refused.</para>
    /// </summary>
    [Parameter(Position = 2)]
    [NotEmpty]
    public string? SourceFolder { get; set; }

    /// <summary>
    /// <para type="description">Destination folder where the message should be moved.</para>
    /// </summary>
    [Parameter(Mandatory = true, Position = 3)]
    [NotEmpty]
    [ValidateNotNullOrEmpty]
    public string? DestinationFolder { get; set; }

    /// <summary>
    /// Moves the specified message to the destination folder.
    /// </summary>
    protected override Task ProcessRecordAsync() {
        var conn = Client ?? DefaultSessions.ImapSession;
        if (conn != null && conn.Data != null) {
            if (!ShouldProcess($"UID {Uid} in folder {conn.DescribeFolder(SourceFolder)}", $"Moving IMAP message to {DestinationFolder}")) {
                return Task.CompletedTask;
            }
            var uid = new UniqueId(Uid);
            var sourceName = SourceFolder ?? conn.Folder?.FullName;
            // Only one folder can be open, and the source has to be. The destination is opened first to check that it exists.
            var dest = conn.Data.GetCachedFolder(DestinationFolder!, FolderAccess.ReadWrite);
            var source = conn.Data.GetCachedFolder(sourceName, FolderAccess.ReadWrite);
            conn.Folders[source.FullName] = (ImapFolder)source;
            conn.Folders[dest.FullName] = (ImapFolder)dest;
            source.MoveTo(uid, dest);
            if (source.IsOpen)
                source.Close(false);
            if (dest.IsOpen)
                dest.Close(false);
            conn.Data.ClearFolderCache();
        } else {
            ThrowTerminatingError(new ErrorRecord(
                new InvalidOperationException("Move-IMAPMessage - IMAP client not provided or not connected."),
                "ClientNotConnected",
                ErrorCategory.InvalidOperation,
                null));
        }
        return Task.CompletedTask;
    }
}