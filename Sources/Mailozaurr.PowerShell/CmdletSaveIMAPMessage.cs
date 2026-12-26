using MailKit;
using MailKit.Net.Imap;
using Mailozaurr;
using System.Management.Automation;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

/// <summary>
/// <para type="synopsis">Saves an IMAP message to disk at the specified path.</para>
/// <para type="description">The <c>Save-IMAPMessage</c> cmdlet saves a message from an IMAP mailbox (using a <see cref="ImapConnectionInfo"/> object from <c>Connect-IMAP</c>) to disk at the given path. Provide the unique identifier of the message to export or archive it.</para>
/// <example>
///   <summary>Save an IMAP message to a file</summary>
///   <code>
/// $client = Connect-IMAP ...; Save-IMAPMessage -Client $client -Uid 123 -Path "C:\Mail\message.eml"
/// $client = Connect-IMAP ...; Save-IMAPMessage -Client $client -Uid 123 -Path "C:\Mail\message.msg"
///   </code>
/// </example>
/// <remarks>
/// Use this cmdlet to export or archive messages retrieved from an IMAP server.
/// </remarks>
/// <seealso cref="CmdletConnectIMAP"/>
/// <seealso href="https://github.com/EvotecIT/Mailozaurr">Mailozaurr Documentation</seealso>
/// </summary>
[Cmdlet(VerbsData.Save, "IMAPMessage")]
public sealed class CmdletSaveIMAPMessage : AsyncPSCmdlet {
    /// <summary>
    /// <para type="description">The <see cref="ImapConnectionInfo"/> object representing the active IMAP connection. This is the object returned by <c>Connect-IMAP</c>.</para>
    /// </summary>
    [Parameter(Position = 0, ValueFromPipeline = true)]
    [ValidateNotNull]
    public ImapConnectionInfo? Client { get; set; }

    /// <summary>
    /// <para type="description">Specifies the UID of the message to save.</para>
    /// </summary>
    [Parameter(Mandatory = true, Position = 1)]
    public uint Uid { get; set; }

    /// <summary>
    /// <para type="description">Folder containing the message. Without it, the folder opened with Get-IMAPFolder or Set-IMAPFolder is used, or the inbox when none was opened.</para>
    /// </summary>
    [Parameter(Position = 2)]
    public string? Folder { get; set; }

    /// <summary>
    /// <para type="description">Specifies the path where the message will be saved.</para>
    /// </summary>
    [Parameter(Mandatory = true, Position = 3)]
    [ValidateNotNullOrEmpty]
    public string? Path { get; set; }


    /// <summary>
    /// Saves the specified IMAP message to disk at the given path.
    /// </summary>
    protected override async Task ProcessRecordAsync() {
        var conn = Client ?? DefaultSessions.ImapSession;
        if (conn != null && conn.Data != null) {
            var fullPath = string.IsNullOrEmpty(Path) ? null : PowerShellFileSystemPath.Resolve(SessionState, Path!);
            var uid = new UniqueId(Uid);
            var mailFolder = conn.Data.GetCachedFolder(Folder ?? conn.Folder?.FullName, FolderAccess.ReadOnly);
            conn.Folders[mailFolder.FullName] = (ImapFolder)mailFolder;
            var message = await mailFolder.GetMessageAsync(uid, CancelToken).ConfigureAwait(false);

            if (fullPath != null) {
                var directory = System.IO.Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory) && !System.IO.Directory.Exists(directory)) {
                    System.IO.Directory.CreateDirectory(directory);
                }

                if (fullPath.EndsWith(".msg", System.StringComparison.OrdinalIgnoreCase)) {
                    var tempEml = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"{System.Guid.NewGuid()}.eml");
                    try {
                        await message.WriteToAsync(tempEml, CancelToken).ConfigureAwait(false);
                        await EmailMessage.ConvertEmlToMsgAsync(
                            new System.IO.FileInfo(tempEml),
                            new System.IO.FileInfo(fullPath),
                            true,
                            CancelToken).ConfigureAwait(false);
                    } finally {
                        if (System.IO.File.Exists(tempEml)) {
                            System.IO.File.Delete(tempEml);
                        }
                    }
                } else {
                    await message.WriteToAsync(fullPath, CancelToken).ConfigureAwait(false);
                }
            }
        } else {
            ThrowTerminatingError(new ErrorRecord(
                new InvalidOperationException("Save-IMAPMessage - IMAP client not provided or not connected."),
                "ClientNotConnected",
                ErrorCategory.InvalidOperation,
                null));
        }
    }
}
