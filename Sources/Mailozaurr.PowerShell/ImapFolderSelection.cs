namespace Mailozaurr.PowerShell;

internal static class ImapFolderSelection {
    /// <summary>Name of the folder a command works in, shown before it changes anything.</summary>
    internal static string DescribeFolder(this ImapConnectionInfo connection, string? folder) => folder ?? connection.Folder?.FullName ?? "INBOX";
}
