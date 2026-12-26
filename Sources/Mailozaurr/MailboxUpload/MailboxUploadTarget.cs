namespace Mailozaurr.MailboxUpload;

/// <summary>Mailbox that receives uploaded messages: <see cref="ImapMailboxUploadTarget"/> or <see cref="GmailMailboxUploadTarget"/>.</summary>
public abstract class MailboxUploadTarget {
    private protected MailboxUploadTarget() { }

    /// <summary>Whether the target only simulates an upload.</summary>
    internal virtual bool IsDryRun => false;

    /// <summary>Name of the mailbox recorded in the journal, so that a journal is never used for another mailbox.</summary>
    internal abstract Task<string> GetMailboxAsync(CancellationToken cancellationToken);

    /// <summary>Finds the folder, and creates it when <paramref name="create"/> is set.</summary>
    internal abstract Task<MailboxUploadTargetFolder> GetFolderAsync(MailboxUploadFolderPath path, bool create, CancellationToken cancellationToken);

    /// <summary>Whether a message with this Message-ID is in the folder.</summary>
    internal abstract Task<bool> ContainsAsync(MailboxUploadTargetFolder folder, string messageId, CancellationToken cancellationToken);

    /// <summary>Position of the mailbox before an upload, for <see cref="FindAsync"/>.</summary>
    internal abstract Task<string?> GetPositionAsync(MailboxUploadTargetFolder folder, CancellationToken cancellationToken);

    /// <summary>The bytes that <see cref="UploadAsync"/> sends for the content of a message.</summary>
    internal virtual byte[] GetSentBytes(byte[] content) => content;

    /// <summary>Uploads one message.</summary>
    /// <returns>Id of the new message on the server, or null when the server doesn't tell.</returns>
    internal abstract Task<string?> UploadAsync(MailboxUploadTargetFolder folder, MailboxUploadMessage message, Action<string> note, CancellationToken cancellationToken);

    /// <summary>Looks for a message whose upload got no answer.</summary>
    /// <remarks>
    /// Found needs a message with the same bytes, added to the target folder since the attempt and not in the journal.
    /// Missing needs an account of every message added since the attempt. Everything else is unclear.
    /// </remarks>
    internal abstract Task<MailboxUploadSearchResult> FindAsync(MailboxUploadAttempt attempt, Func<string, bool> isKnown, CancellationToken cancellationToken);

    /// <summary>Makes the target usable again after the connection was lost.</summary>
    internal abstract Task ReconnectAsync(CancellationToken cancellationToken);

    /// <summary>Whether both messages have a Message-ID and the ids differ. Servers can add a missing one.</summary>
    private protected static bool HasOtherMessageId(MailboxUploadAttempt attempt, string? messageId) =>
        ImapSentMessageOperations.NormalizeMessageIdToken(messageId) != null && ImapSentMessageOperations.NormalizeMessageIdToken(attempt.MessageId) != null && !IsSameMessageId(messageId, attempt.MessageId);

    /// <summary>Compares Message-IDs with or without angle brackets.</summary>
    private protected static bool IsSameMessageId(string? left, string? right) =>
        ImapSentMessageOperations.NormalizeMessageIdToken(left) is { } id &&
        string.Equals(id, ImapSentMessageOperations.NormalizeMessageIdToken(right), StringComparison.Ordinal);
}

/// <summary>Folder of the mailbox.</summary>
internal sealed class MailboxUploadTargetFolder {
    internal MailboxUploadTargetFolder(string name, string id, bool isNew) {
        Name = name;
        Id = id;
        IsNew = isNew;
    }

    internal string Name { get; }
    internal string Id { get; }
    internal bool IsNew { get; }
}

/// <summary>Folder that a mailbox has for a purpose.</summary>
internal enum MailboxUploadFolderRole { None, Inbox, Sent, Drafts, Trash, Junk, Archive }

/// <summary>Where messages go, before the separator and folder names of the server are known.</summary>
internal sealed class MailboxUploadFolderPath {
    internal MailboxUploadFolderPath(MailboxUploadFolderRole role, IReadOnlyList<string> names) {
        Role = role;
        Names = names;
    }

    /// <summary>The first name stands for this folder of the mailbox.</summary>
    internal MailboxUploadFolderRole Role { get; }

    internal IReadOnlyList<string> Names { get; }
}

/// <summary>One message ready for upload.</summary>
internal sealed class MailboxUploadMessage {
    internal MailboxUploadMessage(byte[] content) => Content = content;

    /// <summary>MIME bytes with CRLF line ends.</summary>
    internal byte[] Content { get; }
    internal string? MessageId { get; set; }
    internal DateTimeOffset? Date { get; set; }

    /// <summary>Date header of the message.</summary>
    internal DateTimeOffset? SentDate { get; set; }
    internal bool IsRead { get; set; }
    internal bool IsFlagged { get; set; }
    internal bool IsAnswered { get; set; }
    internal bool IsForwarded { get; set; }
    internal bool IsDraft { get; set; }
    internal IReadOnlyList<string> Categories { get; set; } = Array.Empty<string>();

    /// <summary>What the conversion from an Outlook item did not keep.</summary>
    internal IReadOnlyList<string> Losses { get; set; } = Array.Empty<string>();
}

/// <summary>Result of looking for a message whose upload got no answer.</summary>
internal enum MailboxUploadSearch { Missing, Found, Unclear }

/// <summary>Result of the search, with the id of the message that was found.</summary>
internal readonly struct MailboxUploadSearchResult {
    private MailboxUploadSearchResult(MailboxUploadSearch search, string? serverId) {
        Search = search;
        ServerId = serverId;
    }

    internal static MailboxUploadSearchResult Missing => new(MailboxUploadSearch.Missing, null);
    internal static MailboxUploadSearchResult Unclear => new(MailboxUploadSearch.Unclear, null);
    internal static MailboxUploadSearchResult Found(string serverId) => new(MailboxUploadSearch.Found, serverId);

    internal MailboxUploadSearch Search { get; }
    internal string? ServerId { get; }
}

internal enum MailboxUploadFailure {
    /// <summary>The server refused this message or folder. Others can still work.</summary>
    Refused,
    /// <summary>The server asks to slow down. The request had no effect.</summary>
    Throttled,
    /// <summary>There was no answer, so the request may have worked.</summary>
    NoAnswer,
    /// <summary>Nothing more can be uploaded.</summary>
    Stop
}

/// <summary>Provider errors in the terms the uploader decides on.</summary>
internal sealed class MailboxUploadException : Exception {
    internal MailboxUploadException(MailboxUploadFailure failure, string message, Exception? innerException = null, TimeSpan? retryAfter = null)
        : base(message, innerException) {
        Failure = failure;
        RetryAfter = retryAfter;
    }

    internal MailboxUploadFailure Failure { get; }
    internal TimeSpan? RetryAfter { get; }
}
