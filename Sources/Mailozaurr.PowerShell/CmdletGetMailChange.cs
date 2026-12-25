namespace Mailozaurr.PowerShell;

/// <summary>Reads new, changed and deleted messages since an earlier cursor.</summary>
/// <remarks>
/// <para>Works with IMAP, Microsoft Graph and Gmail profiles. Store NextCursor after processing the changes and pass it to the next call.
/// While HasMore is true, another call returns the next page right away.</para>
/// <para>When ResetRequired is true, the cursor can't be used any more. Discard the local state for that folder and start without a cursor.
/// For Gmail, synchronize the mailbox in full and start from a new history identifier.</para>
/// </remarks>
/// <example>
///   <summary>Synchronize an IMAP folder from a stored cursor</summary>
///   <code>$Page = Get-MailChange -ProfileId 'imap-work' -FolderId 'INBOX' -Cursor $SavedCursor</code>
/// </example>
[Cmdlet(VerbsCommon.Get, "MailChange")]
[OutputType(typeof(MailChangeFeedResult))]
public sealed class CmdletGetMailChange : MailApplicationCmdletBase {
    /// <summary>IMAP, Microsoft Graph or Gmail profile identifier.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    [Alias("Id")]
    public string? ProfileId { get; set; }

    /// <summary>NextCursor value from the previous call. Leave it out to list an IMAP or Graph folder from the start. Gmail needs a history identifier.</summary>
    [Parameter(Position = 1)]
    [AllowNull]
    [AllowEmptyString]
    public string? Cursor { get; set; }

    /// <summary>Folder or label. The default is the inbox.</summary>
    [Parameter]
    public string? FolderId { get; set; }

    /// <summary>Another mailbox to read with a Graph or Gmail profile.</summary>
    [Parameter]
    public string? MailboxId { get; set; }

    /// <summary>Requested page size.</summary>
    [Parameter]
    [ValidateRange(1, 1000)]
    public int MaxChanges { get; set; } = 100;

    /// <inheritdoc />
    protected override async Task ProcessRecordAsync() => WriteObject(
        await Application.ChangeFeeds.GetChangesAsync(new MailChangeFeedRequest {
            ProfileId = ProfileId!.Trim(),
            Cursor = Cursor,
            FolderId = FolderId,
            MailboxId = MailboxId,
            MaxChanges = MaxChanges
        }, CancelToken).ConfigureAwait(false));
}
