using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Search;
using MimeKit;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Mailozaurr;

/// <summary>
/// Provides helper methods for fetching messages from IMAP or POP3 clients.
/// </summary>
public static class MessageFetcher {
    /// <summary>
    /// Fetches messages from an IMAP client using optional filters.
    /// </summary>
    /// <param name="client">The connected IMAP client.</param>
    /// <param name="folder">Optional folder to search, defaults to Inbox.</param>
    /// <param name="subject">Subject filter.</param>
    /// <param name="fromContains">Sender address filter.</param>
    /// <param name="toContains">Recipient address filter.</param>
    /// <param name="priority">Message priority filter.</param>
    /// <param name="since">Earliest delivery date.</param>
    /// <param name="before">Latest delivery date.</param>
    /// <param name="all">If set, ignores the subject, sender, recipient and date filters. Together with <paramref name="delete"/> they are refused.</param>
    /// <param name="delete">If set, messages are deleted after fetching.</param>
    /// <param name="hasAttachment">When set, only messages with attachments are returned.</param>
    /// <param name="additionalQueries">Additional <see cref="SearchQuery"/> filters.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>Collection of matching messages.</returns>
    /// <exception cref="ArgumentException">Messages would be deleted that don't match the filters, because <paramref name="all"/> ignores them or a text filter is empty.</exception>
    public static IAsyncEnumerable<ImapEmailMessage> Fetch(
        ImapClient client,
        string? folder = null,
        string? subject = null,
        string? fromContains = null,
        string? toContains = null,
        MessagePriority? priority = null,
        DateTime? since = null,
        DateTime? before = null,
        bool all = false,
        bool delete = false,
        bool hasAttachment = false,
        IEnumerable<SearchQuery>? additionalQueries = null,
        CancellationToken cancellationToken = default) =>
        Fetch(
            client,
            folder,
            subject,
            fromContains,
            toContains,
            priority,
            since,
            before,
            all,
            delete,
            hasAttachment,
            additionalQueries,
            dryRun: false,
            cancellationToken);

    /// <summary>
    /// Fetches messages from an IMAP client using optional filters, optionally simulating deletes.
    /// </summary>
    /// <exception cref="ArgumentException">Messages would be deleted that don't match the filters, because <paramref name="all"/> ignores them or a text filter is empty.</exception>
    public static IAsyncEnumerable<ImapEmailMessage> Fetch(
        ImapClient client,
        string? folder,
        string? subject,
        string? fromContains,
        string? toContains,
        MessagePriority? priority,
        DateTime? since,
        DateTime? before,
        bool all,
        bool delete,
        bool hasAttachment,
        IEnumerable<SearchQuery>? additionalQueries,
        bool dryRun,
        CancellationToken cancellationToken = default) {
        if (delete) {
            RefuseEmptyFilters((nameof(subject), subject), (nameof(fromContains), fromContains), (nameof(toContains), toContains));
        }
        if (all && delete) {
            RefuseIgnoredFilters((nameof(subject), IsGiven(subject)), (nameof(fromContains), IsGiven(fromContains)), (nameof(toContains), IsGiven(toContains)),
                (nameof(since), since.HasValue), (nameof(before), before.HasValue));
        }
        return FetchRange(client, folder, uids: null, positions: null, subject, fromContains, toContains, priority, since, before, all, delete, hasAttachment, additionalQueries, dryRun, cancellationToken);
    }

    /// <summary>Fetches the messages of an IMAP folder that match the filters and are inside a range.</summary>
    /// <remarks>Both ends of a range are included, and null doesn't limit anything. The first message in the folder has position 0.</remarks>
    internal static async IAsyncEnumerable<ImapEmailMessage> FetchRange(
        ImapClient client,
        string? folder,
        (uint First, uint Last)? uids,
        (int First, int Last)? positions,
        string? subject,
        string? fromContains,
        string? toContains,
        MessagePriority? priority,
        DateTime? since,
        DateTime? before,
        bool all,
        bool delete,
        bool hasAttachment,
        IEnumerable<SearchQuery>? additionalQueries,
        bool dryRun,
        [EnumeratorCancellation] CancellationToken cancellationToken) {
        var performDelete = delete && !dryRun;
        IMailFolder mailFolder;
        try {
            mailFolder = client.GetCachedFolder(folder, performDelete ? FolderAccess.ReadWrite : FolderAccess.ReadOnly);
        } catch (FolderNotFoundException ex) {
            LoggingMessages.Logger.WriteError($"Failed to get folder '{folder}': {ex.Message}");
            throw;
        }

        if (positions is { } wanted) {
            uids = await GetUidsAsync(client, mailFolder, wanted.First, wanted.Last, cancellationToken).ConfigureAwait(false);
            if (uids == null) {
                yield break;
            }
        }

        SearchQuery query = SearchQuery.All;
        if (uids is { } range) {
            query = SearchQuery.Uids(new UniqueIdRange(new UniqueId(range.First), new UniqueId(range.Last)));
        }
        if (!all) {
            if (!string.IsNullOrWhiteSpace(subject)) {
                query = query.And(SearchQuery.SubjectContains(subject!));
            }
            if (!string.IsNullOrWhiteSpace(fromContains)) {
                query = query.And(SearchQuery.FromContains(fromContains!));
            }
            if (!string.IsNullOrWhiteSpace(toContains)) {
                query = query.And(SearchQuery.ToContains(toContains!));
            }
            if (since.HasValue) {
                query = query.And(SearchQuery.DeliveredAfter(since.Value));
            }
            if (before.HasValue) {
                query = query.And(SearchQuery.DeliveredBefore(before.Value));
            }
        }

        if (additionalQueries != null) {
            foreach (var q in additionalQueries) {
                if (q != null) {
                    query = query.And(q);
                }
            }
        }

        var found = await mailFolder.SearchAsync(query, cancellationToken).ConfigureAwait(false);
        var deletedUids = new List<UniqueId>();
        foreach (var uid in found) {
            // A range that ends with the highest UID is sent as "first:*", and that always includes the newest message.
            if (uids is { } limit && (uid.Id < limit.First || uid.Id > limit.Last)) {
                continue;
            }
            MimeMessage msg;
            try {
                msg = await mailFolder.GetMessageAsync(uid, cancellationToken).ConfigureAwait(false);
            } catch (MessageNotFoundException ex) {
                LoggingMessages.Logger.WriteError($"Failed to get message UID {uid}: {ex.Message}");
                throw;
            }
            if (hasAttachment && !msg.Attachments.Any()) {
                continue;
            }
            if (priority.HasValue && msg.Priority != ConvertPriority(priority.Value)) {
                continue;
            }
            var reports = MimeKitUtils.GetNonDeliveryReports(msg);
            yield return new ImapEmailMessage(uid, msg, reports);
            if (performDelete) {
                await mailFolder.AddFlagsAsync(uid, MessageFlags.Deleted, true, cancellationToken).ConfigureAwait(false);
                deletedUids.Add(uid);
            }
        }
        if (deletedUids.Count > 0) {
            await ImapExpunge.SelectedAsync(mailFolder, deletedUids, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Finds the UIDs of a range of positions. UIDs rise with the position, so the first and last one describe the range.</summary>
    private static async Task<(uint First, uint Last)?> GetUidsAsync(ImapClient client, IMailFolder folder, int first, int last, CancellationToken cancellationToken) {
        // The server reports new and removed messages here, so the positions are current.
        await client.NoOpAsync(cancellationToken).ConfigureAwait(false);
        if (first < 0 || last < first || first >= folder.Count) {
            return null;
        }

        last = Math.Min(last, folder.Count - 1);
        var ends = await folder.FetchAsync(first == last ? new[] { first } : new[] { first, last }, MessageSummaryItems.UniqueId, cancellationToken).ConfigureAwait(false);
        uint Find(int index) => ends.FirstOrDefault(end => end.Index == index && end.UniqueId.IsValid)?.UniqueId.Id
            ?? throw new InvalidOperationException($"The IMAP server didn't return the UID of message {index}.");
        return (Find(first), Find(last));
    }

    private static bool IsGiven(string? filter) => !string.IsNullOrWhiteSpace(filter);

    private static void RefuseEmptyFilters(params (string Name, string? Value)[] filters) {
        foreach (var (name, value) in filters) {
            if (value != null && string.IsNullOrWhiteSpace(value)) {
                throw new ArgumentException($"The {name} filter is empty and would be ignored, so messages that don't match would be deleted too. Give it a value, or null for no filter.", name);
            }
        }
    }

    private static void RefuseIgnoredFilters(params (string Name, bool Given)[] filters) {
        var given = filters.Where(filter => filter.Given).Select(filter => filter.Name).ToList();
        if (given.Count > 0) {
            var names = string.Join(", ", given);
            throw new ArgumentException($"The all parameter ignores {names}, so messages that don't match would be deleted too. Leave out all to delete only the messages that match.", given[0]);
        }
    }

    /// <summary>
    /// Fetches messages from a POP3 client using optional filters.
    /// </summary>
    /// <param name="client">The connected POP3 client.</param>
    /// <param name="subject">Subject filter.</param>
    /// <param name="fromContains">Sender address filter.</param>
    /// <param name="toContains">Recipient address filter.</param>
    /// <param name="priority">Message priority filter.</param>
    /// <param name="since">Earliest delivery date.</param>
    /// <param name="before">Latest delivery date.</param>
    /// <param name="all">If set, ignores the subject, sender, recipient, priority and date filters. Together with <paramref name="delete"/> they are refused.</param>
    /// <param name="delete">If set, messages are deleted after fetching.</param>
    /// <param name="hasAttachment">When set, only messages with attachments are returned.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>Collection of matching messages.</returns>
    /// <exception cref="ArgumentException">Messages would be deleted that don't match the filters, because <paramref name="all"/> ignores them or a text filter is empty.</exception>
    public static IAsyncEnumerable<Pop3EmailMessage> Fetch(
        Pop3Client client,
        string? subject = null,
        string? fromContains = null,
        string? toContains = null,
        MessagePriority? priority = null,
        DateTime? since = null,
        DateTime? before = null,
        bool all = false,
        bool delete = false,
        bool hasAttachment = false,
        CancellationToken cancellationToken = default) =>
        Fetch(
            client,
            subject,
            fromContains,
            toContains,
            priority,
            since,
            before,
            all,
            delete,
            hasAttachment,
            dryRun: false,
            cancellationToken);

    /// <summary>
    /// Fetches messages from a POP3 client using optional filters, optionally simulating deletes.
    /// </summary>
    /// <exception cref="ArgumentException">Messages would be deleted that don't match the filters, because <paramref name="all"/> ignores them or a text filter is empty.</exception>
    public static IAsyncEnumerable<Pop3EmailMessage> Fetch(
        Pop3Client client,
        string? subject,
        string? fromContains,
        string? toContains,
        MessagePriority? priority,
        DateTime? since,
        DateTime? before,
        bool all,
        bool delete,
        bool hasAttachment,
        bool dryRun,
        CancellationToken cancellationToken = default) {
        if (delete) {
            RefuseEmptyFilters((nameof(subject), subject), (nameof(fromContains), fromContains), (nameof(toContains), toContains));
        }
        if (all && delete) {
            RefuseIgnoredFilters((nameof(subject), IsGiven(subject)), (nameof(fromContains), IsGiven(fromContains)), (nameof(toContains), IsGiven(toContains)),
                (nameof(priority), priority.HasValue), (nameof(since), since.HasValue), (nameof(before), before.HasValue));
        }
        return FetchRange(client, first: 0, count: int.MaxValue, subject, fromContains, toContains, priority, since, before, all, delete, hasAttachment, dryRun, cancellationToken);
    }

    /// <summary>Fetches the messages of a POP3 mailbox that match the filters and are inside a range.</summary>
    /// <remarks>The first message has index 0. The server keeps the numbers until the connection ends, also after deletions.</remarks>
    internal static async IAsyncEnumerable<Pop3EmailMessage> FetchRange(
        Pop3Client client,
        int first,
        int count,
        string? subject,
        string? fromContains,
        string? toContains,
        MessagePriority? priority,
        DateTime? since,
        DateTime? before,
        bool all,
        bool delete,
        bool hasAttachment,
        bool dryRun,
        [EnumeratorCancellation] CancellationToken cancellationToken) {
        var performDelete = delete && !dryRun;
        long end = Math.Min((long)first + count, client.Count);
        for (int i = first; i < end; i++) {
            MimeMessage message;
            try {
                message = await client.GetMessageAsync(i, cancellationToken).ConfigureAwait(false);
            } catch (Pop3CommandException ex) {
                LoggingMessages.Logger.WriteError($"Failed to get message index {i}: {ex.Message}");
                throw;
            }

            if (!all) {
                if (!string.IsNullOrWhiteSpace(subject) && (message.Subject == null || message.Subject.IndexOf(subject, StringComparison.OrdinalIgnoreCase) < 0)) {
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(fromContains) && !AddressMatches(message.From, fromContains!)) {
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(toContains) && !AddressMatches(message.To, toContains!)) {
                    continue;
                }
                var msgDate = message.Date.DateTime;
                if (since.HasValue && msgDate < since.Value) {
                    continue;
                }
                if (before.HasValue && msgDate > before.Value) {
                    continue;
                }
                if (priority.HasValue && message.Priority != ConvertPriority(priority.Value)) {
                    continue;
                }
            }

            if (hasAttachment && !message.Attachments.Any()) {
                continue;
            }

            var reports = MimeKitUtils.GetNonDeliveryReports(message);
            yield return new Pop3EmailMessage(i, message, reports);
            if (performDelete) {
                await client.DeleteMessageAsync(i, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static MimeKit.MessagePriority ConvertPriority(MessagePriority priority) {
        return priority switch {
            MessagePriority.High => MimeKit.MessagePriority.Urgent,
            MessagePriority.Low => MimeKit.MessagePriority.NonUrgent,
            _ => MimeKit.MessagePriority.Normal,
        };
    }

    private static bool AddressMatches(InternetAddressList list, string filter) {
        foreach (var addr in list.Mailboxes) {
            if (!string.IsNullOrWhiteSpace(addr.Address) &&
                addr.Address.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) {
                return true;
            }
            var displayName = addr.Name;
            if (!string.IsNullOrWhiteSpace(displayName) &&
                displayName!.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) {
                return true;
            }
        }
        return false;
    }
}
