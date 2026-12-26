using MailKit;

namespace Mailozaurr;

/// <summary>Expunges only selected UIDs and never broadens a targeted operation to the entire folder.</summary>
internal static class ImapExpunge {
    internal static Task<bool> SelectedAsync(object folder, IReadOnlyCollection<UniqueId> uids, CancellationToken cancellationToken) =>
        folder is IImapUidExpungeFolder targeted ? targeted.ExpungeAsync(uids, cancellationToken) : Task.FromResult(false);

    internal static async Task<bool> SelectedAsync(IMailFolder folder, IList<UniqueId> uids, CancellationToken cancellationToken) {
        if (uids.Count == 0) return false;
        try {
            // Without UIDPLUS, MailKit takes the Deleted flag off the other marked messages, sends a plain
            // EXPUNGE and sets the flag again. A message that another client marks in between is removed too.
            await folder.ExpungeAsync(uids, cancellationToken).ConfigureAwait(false);
            return true;
        } catch (NotSupportedException) {
            // The selected messages stay flagged. A plain EXPUNGE would also
            // permanently remove messages that another client marked.
            return false;
        }
    }
}
