using System.Globalization;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;

namespace Mailozaurr;

/// <summary>Reads one resumable page of changes from an IMAP folder.</summary>
/// <remarks>
/// Messages the cursor has not returned yet come first, in UID order. Flag changes and removals follow.
/// A message can be returned more than once when it changes while pages are being read, but no change is skipped.
/// </remarks>
internal static class ImapChangeReader {
    private const MessageSummaryItems PageItems =
        MessageSummaryItems.UniqueId | MessageSummaryItems.Flags | MessageSummaryItems.Envelope;

    internal static async Task<MailChangeFeedResult> ReadAsync(
        ImapClient client,
        MailProfile profile,
        string accountScope,
        string folderSelector,
        ImapSyncCursor? cursor,
        int max,
        string cursorParameterName,
        CancellationToken cancellationToken) {
        bool quickResync = client.Capabilities.Contains(ImapCapability.QuickResync) &&
            (cursor == null || cursor.Mode == ImapSyncMode.QuickResync);
        // QRESYNC has to be enabled before a folder is selected.
        if (quickResync) await client.EnableAsync(ImapFeatures.QuickResync, cancellationToken).ConfigureAwait(false);
        var folder = await client.GetCachedFolderAsync(folderSelector, FolderAccess.ReadOnly, cancellationToken).ConfigureAwait(false);
        if (folder.UidValidity == 0) throw new NotSupportedException("The IMAP server does not keep stable message UIDs for this folder.");
        bool modSequences = folder.Supports(FolderFeature.ModSequences);
        // Read before any fetch, so a change that arrives during this call is still newer than the returned cursor.
        ulong highestModSeq = modSequences ? folder.HighestModSeq : 0;

        var scope = accountScope + ":" + ImapMailReadHandler.CanonicalizeFolderForStorage(folder.FullName);
        if (cursor == null) {
            cursor = new ImapSyncCursor {
                Scope = scope,
                UidValidity = folder.UidValidity,
                Mode = !modSequences ? ImapSyncMode.Uid : quickResync ? ImapSyncMode.QuickResync : ImapSyncMode.CondStore,
                ModSeq = highestModSeq,
                Listing = true
            };
        } else if (!string.Equals(cursor.Scope, scope, StringComparison.Ordinal)) {
            throw new ArgumentException("The IMAP cursor belongs to a different account or folder.", cursorParameterName);
        }

        var result = new MailChangeFeedResult {
            ProfileId = profile.Id,
            Provider = profile.Kind,
            FolderId = folder.FullName,
            CursorKind = cursor.Mode switch {
                ImapSyncMode.QuickResync => "durable-qresync",
                ImapSyncMode.CondStore => "durable-condstore",
                _ => "durable-uid"
            },
            SupportsDeletes = true
        };
        result.ResetReason =
            cursor.UidValidity != folder.UidValidity ? "uidvalidity-changed"
            : cursor.Mode == ImapSyncMode.QuickResync && !quickResync || cursor.Mode != ImapSyncMode.Uid && !modSequences ? "capability-lost"
            : cursor.Mode != ImapSyncMode.Uid && highestModSeq < cursor.ModSeq ? "modseq-regressed"
            : null;
        if (result.ResetReason != null) {
            result.ResetRequired = true;
            return result;
        }

        if (cursor.Mode == ImapSyncMode.QuickResync) {
            await ReadQuickResyncAsync(folder, cursor, highestModSeq, max, result, cancellationToken).ConfigureAwait(false);
        } else {
            await ReadSnapshotAsync(folder, cursor, highestModSeq, max, result, cancellationToken).ConfigureAwait(false);
        }
        result.NextCursor = cursor.Encode();
        return result;
    }

    private static async Task ReadQuickResyncAsync(
        IMailFolder folder, ImapSyncCursor cursor, ulong highestModSeq, int max, MailChangeFeedResult result, CancellationToken cancellationToken) {
        if (cursor.Listing) {
            var pending = cursor.LastUid == uint.MaxValue
                ? new List<UniqueId>()
                : (await folder.SearchAsync(SearchQuery.Uids(new UniqueIdRange(new UniqueId(cursor.LastUid + 1), UniqueId.MaxValue)), cancellationToken)
                    .ConfigureAwait(false))
                    // "n:*" always matches the last message, even when its UID is below n.
                    .Where(uid => uid.Id > cursor.LastUid).OrderBy(uid => uid.Id).ToList();
            var page = pending.Take(max).ToList();
            foreach (var summary in await FetchPageAsync(folder, page, cancellationToken).ConfigureAwait(false)) {
                result.Changes.Add(ToUpsert(summary));
            }
            if (page.Count > 0) cursor.LastUid = page[page.Count - 1].Id;
            cursor.Listing = pending.Count > page.Count;
            // Changes made since the first page are newer than the cursor's mod-sequence and follow on the next read.
            result.HasMore = cursor.Listing || highestModSeq > cursor.ModSeq;
            return;
        }
        if (highestModSeq == cursor.ModSeq) return;

        var vanished = new HashSet<uint>();
        void OnVanished(object? sender, MessagesVanishedEventArgs args) => vanished.UnionWith(args.UniqueIds.Select(uid => uid.Id));
        IList<IMessageSummary> changed;
        folder.MessagesVanished += OnVanished;
        try {
            changed = await FetchChangedAsync(folder, PageItems, cursor.ModSeq, cancellationToken).ConfigureAwait(false);
        } finally {
            folder.MessagesVanished -= OnVanished;
        }
        var selected = TakeByModSeq(changed, cursor, highestModSeq, max, result);
        foreach (var summary in selected.OrderBy(summary => summary.UniqueId.Id)) result.Changes.Add(ToUpsert(summary));
        AddDeletes(result, vanished);
    }

    private static async Task ReadSnapshotAsync(
        IMailFolder folder, ImapSyncCursor cursor, ulong highestModSeq, int max, MailChangeFeedResult result, CancellationToken cancellationToken) {
        var existing = new HashSet<uint>((await folder.SearchAsync(SearchQuery.All, cancellationToken).ConfigureAwait(false)).Select(uid => uid.Id));
        var deleted = cursor.Known.Keys.Where(uid => !existing.Contains(uid)).ToArray();
        foreach (var uid in deleted) cursor.Known.Remove(uid);

        var pending = existing.Where(uid => !cursor.Known.ContainsKey(uid)).OrderBy(uid => uid).ToArray();
        var page = pending.Take(max).ToList();
        result.HasMore = pending.Length > page.Count;
        if (!result.HasMore) {
            int remaining = max - page.Count;
            var changed = cursor.Mode == ImapSyncMode.CondStore
                ? await FindModSeqChangesAsync(folder, cursor, highestModSeq, remaining, result, cancellationToken).ConfigureAwait(false)
                : await FindFlagChangesAsync(folder, cursor, remaining, result, cancellationToken).ConfigureAwait(false);
            page.AddRange(changed);
        }

        var uids = page.Distinct().OrderBy(uid => uid).Select(uid => new UniqueId(uid)).ToList();
        foreach (var summary in await FetchPageAsync(folder, uids, cancellationToken).ConfigureAwait(false)) {
            cursor.Known[summary.UniqueId.Id] = cursor.Mode == ImapSyncMode.Uid ? FlagKey(summary) : string.Empty;
            result.Changes.Add(ToUpsert(summary));
        }
        cursor.Listing = false;
        AddDeletes(result, deleted);
    }

    private static async Task<IEnumerable<uint>> FindModSeqChangesAsync(
        IMailFolder folder, ImapSyncCursor cursor, ulong highestModSeq, int remaining, MailChangeFeedResult result, CancellationToken cancellationToken) {
        if (highestModSeq == cursor.ModSeq) return Array.Empty<uint>();
        if (cursor.Known.Count == 0) {
            cursor.ModSeq = highestModSeq;
            return Array.Empty<uint>();
        }
        var changed = (await FetchChangedAsync(folder, MessageSummaryItems.UniqueId | MessageSummaryItems.ModSeq, cursor.ModSeq, cancellationToken)
            .ConfigureAwait(false)).Where(summary => cursor.Known.ContainsKey(summary.UniqueId.Id)).ToList();
        return TakeByModSeq(changed, cursor, highestModSeq, remaining, result).Select(summary => summary.UniqueId.Id);
    }

    private static async Task<IEnumerable<uint>> FindFlagChangesAsync(
        IMailFolder folder, ImapSyncCursor cursor, int remaining, MailChangeFeedResult result, CancellationToken cancellationToken) {
        if (cursor.Known.Count == 0) return Array.Empty<uint>();
        var known = cursor.Known.Keys.OrderBy(uid => uid).Select(uid => new UniqueId(uid)).ToList();
        var flags = await folder.FetchAsync(known, MessageSummaryItems.UniqueId | MessageSummaryItems.Flags, cancellationToken).ConfigureAwait(false);
        var changed = flags
            .Where(summary => cursor.Known.TryGetValue(summary.UniqueId.Id, out var previous) && previous != FlagKey(summary))
            .Select(summary => summary.UniqueId.Id).Distinct().OrderBy(uid => uid).ToArray();
        result.HasMore = changed.Length > remaining;
        return changed.Take(remaining);
    }

    /// <summary>Takes the oldest changes and moves the cursor past them. Changes that share a mod-sequence stay together.</summary>
    private static IReadOnlyList<IMessageSummary> TakeByModSeq(
        IList<IMessageSummary> changed, ImapSyncCursor cursor, ulong highestModSeq, int max, MailChangeFeedResult result) {
        if (changed.Count > max && changed.All(summary => summary.ModSeq.HasValue)) {
            result.HasMore = true;
            if (max == 0) return Array.Empty<IMessageSummary>();
            var ordered = changed.OrderBy(summary => summary.ModSeq!.Value).ToList();
            var last = ordered[max - 1].ModSeq!.Value;
            var page = ordered.TakeWhile(summary => summary.ModSeq!.Value <= last).ToList();
            if (page.Count < ordered.Count) {
                // A change that arrived during this read can be newer than one the server hasn't announced yet.
                cursor.ModSeq = Math.Min(last, highestModSeq);
                return page;
            }
            result.HasMore = false;
        }
        cursor.ModSeq = highestModSeq;
        return changed.ToList();
    }

    private static async Task<IList<IMessageSummary>> FetchChangedAsync(
        IMailFolder folder, MessageSummaryItems items, ulong modSeq, CancellationToken cancellationToken) =>
        Identified(await folder.FetchAsync(
            new UniqueIdRange(UniqueId.MinValue, UniqueId.MaxValue),
            new FetchRequest(items | MessageSummaryItems.ModSeq) { ChangedSince = modSeq },
            cancellationToken).ConfigureAwait(false));

    private static async Task<IList<IMessageSummary>> FetchPageAsync(IMailFolder folder, IList<UniqueId> uids, CancellationToken cancellationToken) {
        if (uids.Count == 0) return Array.Empty<IMessageSummary>();
        var requested = new HashSet<uint>(uids.Select(uid => uid.Id));
        return Identified(await folder.FetchAsync(uids, PageItems, cancellationToken).ConfigureAwait(false))
            .Where(summary => requested.Contains(summary.UniqueId.Id)).ToList();
    }

    // Servers can report other messages without a UID while a fetch is running. The next read picks those changes up.
    private static IList<IMessageSummary> Identified(IList<IMessageSummary> summaries) =>
        summaries.Where(summary => summary.UniqueId.IsValid).OrderBy(summary => summary.UniqueId.Id).ToList();

    private static MailChangeItem ToUpsert(IMessageSummary summary) => new() {
        MessageId = summary.UniqueId.Id.ToString(CultureInfo.InvariantCulture),
        Kind = MailChangeKind.Upsert,
        Subject = summary.Envelope?.Subject,
        Flags = GetFlags(summary)
    };

    private static void AddDeletes(MailChangeFeedResult result, IEnumerable<uint> uids) =>
        result.Changes.AddRange(uids.OrderBy(uid => uid).Select(uid => new MailChangeItem {
            MessageId = uid.ToString(CultureInfo.InvariantCulture),
            Kind = MailChangeKind.Delete
        }));

    private static string FlagKey(IMessageSummary summary) => string.Join(" ", GetFlags(summary));

    private static List<string> GetFlags(IMessageSummary summary) {
        var flags = new List<string>();
        var value = summary.Flags ?? MessageFlags.None;
        // \Recent belongs to the session that sees the message first, so it is not a change.
        foreach (var flag in new[] { MessageFlags.Seen, MessageFlags.Answered, MessageFlags.Flagged, MessageFlags.Deleted, MessageFlags.Draft }) {
            if ((value & flag) != 0) flags.Add("\\" + flag);
        }
        if (summary.Keywords != null) flags.AddRange(summary.Keywords.OrderBy(keyword => keyword, StringComparer.Ordinal));
        return flags;
    }
}
