using Mailozaurr;
using MimeKit;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace Mailozaurr.Cli.Mcp;

public sealed partial class MailMcpTools {
    [McpServerTool(ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Reads one page of new, changed and deleted messages from an IMAP, Graph or Gmail folder, with a durable cursor to continue from.")]
    public Task<MailChangeFeedResult> mail_changes_get(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The nextCursor value from an earlier read. IMAP and Graph list the folder without one. Gmail requires a cursor.")] string? cursor = null,
        [Description("Optional mailbox identifier.")] string? mailboxId = null,
        [Description("Optional folder or label identifier.")] string? folderId = null,
        [Description("Requested provider page size. Provider pages are never truncated.")] int maxChanges = 100,
        CancellationToken cancellationToken = default) =>
        _application.ChangeFeeds.GetChangesAsync(new MailChangeFeedRequest {
            ProfileId = profileId,
            Cursor = cursor,
            MailboxId = mailboxId,
            FolderId = folderId,
            MaxChanges = maxChanges
        }, cancellationToken);

    [McpServerTool(ReadOnly = true, Destructive = false, Idempotent = false, OpenWorld = true)]
    [Description("Waits for a bounded provider-neutral IMAP IDLE change batch.")]
    public Task<MailChangeFeedResult> mail_changes_wait(
        [Description("The IMAP profile identifier to query.")] string profileId,
        [Description("Optional folder identifier. Defaults to INBOX.")] string? folderId = null,
        [Description("Maximum number of arrivals.")] int maxChanges = 1,
        [Description("Maximum wait in seconds.")] int timeoutSeconds = 30,
        CancellationToken cancellationToken = default) =>
        _application.ChangeFeeds.WaitForChangesAsync(new MailChangeWaitRequest {
            ProfileId = profileId,
            FolderId = folderId,
            MaxChanges = maxChanges,
            Timeout = TimeSpan.FromSeconds(timeoutSeconds)
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = true)]
    [Description("Creates or renews Graph webhook or Gmail Pub/Sub change notifications.")]
    public Task<MailChangeSubscriptionResult> mail_changes_subscribe(
        [Description("The Graph or Gmail profile identifier.")] string profileId,
        [Description("Optional folder or label identifiers. Defaults to INBOX.")] string[]? folderIds = null,
        [Description("Optional mailbox identifier.")] string? mailboxId = null,
        [Description("Graph HTTPS notification URL.")] string? notificationUrl = null,
        [Description("Graph opaque client state.")] string? clientState = null,
        [Description("Graph expiration timestamp.")] DateTimeOffset? expiration = null,
        [Description("Existing Graph subscription id to renew.")] string? subscriptionId = null,
        [Description("Gmail Pub/Sub topic name.")] string? topicName = null,
        CancellationToken cancellationToken = default) =>
        _application.ChangeFeeds.SubscribeAsync(new MailChangeSubscriptionRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderIds = folderIds?.Select(value => value ?? string.Empty).ToList() ?? new List<string>(),
            NotificationUrl = notificationUrl,
            ClientState = clientState,
            Expiration = expiration,
            SubscriptionId = subscriptionId,
            TopicName = topicName
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Removes Graph webhook or Gmail Pub/Sub change notifications.")]
    public Task<MailChangeSubscriptionResult> mail_changes_unsubscribe(
        [Description("The Graph or Gmail profile identifier.")] string profileId,
        [Description("Optional mailbox identifier, primarily for Gmail watch removal.")] string? mailboxId = null,
        [Description("Graph subscription id. Gmail does not require one.")] string? subscriptionId = null,
        [Description("When true, treats an already absent subscription as success.")] bool treatMissingAsSuccess = true,
        CancellationToken cancellationToken = default) =>
        _application.ChangeFeeds.UnsubscribeAsync(new MailChangeUnsubscribeRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            SubscriptionId = subscriptionId,
            TreatMissingAsSuccess = treatMissingAsSuccess
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Exports provider messages to validated, byte-preserved EML files on the Mailozaurr server filesystem.")]
    public Task<MailEmlExportResult> mail_export_eml(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifiers to export.")] string[] messageIds,
        [Description("The destination directory on the server filesystem.")] string destinationDirectory,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("Maximum accepted provider bytes per message.")] int maxMessageBytes = 64 * 1024 * 1024,
        [Description("When true, replaces an existing deterministic destination file.")] bool overwrite = false,
        CancellationToken cancellationToken = default) =>
        _application.EmlExport.ExportAsync(new MailEmlExportRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageIds = messageIds?.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim()).ToList() ?? new List<string>(),
            DestinationDirectory = destinationDirectory,
            MaxMessageBytes = maxMessageBytes,
            Overwrite = overwrite
        }, cancellationToken);

    [McpServerTool(ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Searches messages in a mailbox using normalized Mailozaurr filters.")]
    public Task<IReadOnlyList<MessageSummary>> mail_search(
        [Description("The profile identifier to query.")] string profileId,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier to scope the search.")] string? folderId = null,
        [Description("Optional free-text query to match across provider-specific searchable content.")] string? queryText = null,
        [Description("Optional subject text filter.")] string? subjectContains = null,
        [Description("Optional sender text filter.")] string? fromContains = null,
        [Description("Optional recipient text filter.")] string? toContains = null,
        [Description("When true, only returns messages with attachments.")] bool hasAttachments = false,
        [Description("Optional maximum number of messages to return.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _application.Read.SearchAsync(new MailSearchRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            QueryText = queryText,
            SubjectContains = subjectContains,
            FromContains = fromContains,
            ToContains = toContains,
            HasAttachments = hasAttachments,
            Limit = limit
        }, cancellationToken);

    [McpServerTool(ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Searches messages in a mailbox using a lightweight Mailozaurr message projection.")]
    public Task<IReadOnlyList<MessageSummaryCompact>> mail_search_compact(
        [Description("The profile identifier to query.")] string profileId,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier to scope the search.")] string? folderId = null,
        [Description("Optional free-text query to match across provider-specific searchable content.")] string? queryText = null,
        [Description("Optional subject text filter.")] string? subjectContains = null,
        [Description("Optional sender text filter.")] string? fromContains = null,
        [Description("Optional recipient text filter.")] string? toContains = null,
        [Description("When true, only returns messages with attachments.")] bool hasAttachments = false,
        [Description("Optional maximum number of messages to return.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _application.Read.SearchCompactAsync(new MailSearchRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            QueryText = queryText,
            SubjectContains = subjectContains,
            FromContains = fromContains,
            ToContains = toContains,
            HasAttachments = hasAttachments,
            Limit = limit
        }, cancellationToken);

    [McpServerTool(ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Gets a detailed message view for a specific message identifier.")]
    public async Task<MessageDetail> mail_get(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifier to retrieve.")] string messageId,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("When true, includes raw provider content where supported.")] bool includeRawContent = false,
        CancellationToken cancellationToken = default) {
        var message = await _application.Read.GetMessageAsync(new GetMessageRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageId = messageId,
            IncludeRawContent = includeRawContent
        }, cancellationToken).ConfigureAwait(false);

        return message ?? throw new InvalidOperationException($"Message '{messageId}' was not found.");
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Gets a lightweight detailed message view for a specific message identifier.")]
    public async Task<MessageDetailCompact> mail_get_compact(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifier to retrieve.")] string messageId,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("When true, allows the provider to include raw-content presence in the projection.")] bool includeRawContent = false,
        CancellationToken cancellationToken = default) {
        var message = await _application.Read.GetMessageCompactAsync(new GetMessageRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageId = messageId,
            IncludeRawContent = includeRawContent
        }, cancellationToken).ConfigureAwait(false);

        return message ?? throw new InvalidOperationException($"Message '{messageId}' was not found.");
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Gets detailed message views for multiple specific message identifiers.")]
    public Task<IReadOnlyList<MessageDetail>> mail_get_many(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifiers to retrieve.")] string[] messageIds,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("When true, includes raw provider content where supported.")] bool includeRawContent = false,
        CancellationToken cancellationToken = default) =>
        _application.Read.GetMessagesAsync(new GetMessagesRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageIds = messageIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>(),
            IncludeRawContent = includeRawContent
        }, cancellationToken);

    [McpServerTool(ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Gets lightweight detailed message views for multiple specific message identifiers.")]
    public Task<IReadOnlyList<MessageDetailCompact>> mail_get_many_compact(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifiers to retrieve.")] string[] messageIds,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("When true, includes raw-content presence where supported.")] bool includeRawContent = false,
        CancellationToken cancellationToken = default) =>
        _application.Read.GetMessagesCompactAsync(new GetMessagesRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageIds = messageIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>(),
            IncludeRawContent = includeRawContent
        }, cancellationToken);

    [McpServerTool(ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Builds a dry-run preview for changing messages to read or unread, including normalized message ids and a reusable confirmation token.")]
    public Task<MessageStateChangePreview> mail_mark_read_preview(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifiers to preview.")] string[] messageIds,
        [Description("Desired read state. True marks as read; false marks as unread.")] bool isRead = true,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        CancellationToken cancellationToken = default) =>
        _application.MessageActionPreview.PreviewReadStateAsync(new SetReadStateRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageIds = messageIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>(),
            IsRead = isRead
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Marks one or more messages as read or unread using the shared Mailozaurr message-action service.")]
    public Task<MessageActionResult> mail_mark_read(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifiers to update.")] string[] messageIds,
        [Description("Desired read state. True marks as read; false marks as unread.")] bool isRead = true,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("Optional confirmation token returned by a matching preview call.")] string? confirmationToken = null,
        CancellationToken cancellationToken = default) =>
        _application.MessageActions.SetReadStateAsync(new SetReadStateRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageIds = messageIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>(),
            IsRead = isRead,
            ConfirmationToken = confirmationToken
        }, cancellationToken);

    [McpServerTool(ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Builds a dry-run preview for flagging or unflagging messages, including normalized message ids and a reusable confirmation token.")]
    public Task<MessageStateChangePreview> mail_flag_preview(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifiers to preview.")] string[] messageIds,
        [Description("Desired flagged state. True flags/star-marks; false unflags.")] bool isFlagged = true,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        CancellationToken cancellationToken = default) =>
        _application.MessageActionPreview.PreviewFlaggedStateAsync(new SetFlaggedStateRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageIds = messageIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>(),
            IsFlagged = isFlagged
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Flags or unflags one or more messages using the shared Mailozaurr message-action service.")]
    public Task<MessageActionResult> mail_flag(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifiers to update.")] string[] messageIds,
        [Description("Desired flagged state. True flags/star-marks; false unflags.")] bool isFlagged = true,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("Optional confirmation token returned by a matching preview call.")] string? confirmationToken = null,
        CancellationToken cancellationToken = default) =>
        _application.MessageActions.SetFlaggedStateAsync(new SetFlaggedStateRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageIds = messageIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>(),
            IsFlagged = isFlagged,
            ConfirmationToken = confirmationToken
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Archives one or more messages using the shared Mailozaurr message-action service and a provider-neutral Archive alias.")]
    public Task<MessageActionResult> mail_archive(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifiers to archive.")] string[] messageIds,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional source folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("Optional confirmation token returned by a matching preview call.")] string? confirmationToken = null,
        CancellationToken cancellationToken = default) =>
        _application.MessageActions.MoveAsync(new MoveMessagesRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageIds = messageIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>(),
            DestinationFolderId = MailFolderAliases.Archive,
            ConfirmationToken = confirmationToken
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Moves one or more messages to trash using the shared Mailozaurr message-action service and a provider-neutral Trash alias.")]
    public Task<MessageActionResult> mail_trash(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifiers to trash.")] string[] messageIds,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional source folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("Optional confirmation token returned by a matching preview call.")] string? confirmationToken = null,
        CancellationToken cancellationToken = default) =>
        _application.MessageActions.MoveAsync(new MoveMessagesRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageIds = messageIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>(),
            DestinationFolderId = MailFolderAliases.Trash,
            ConfirmationToken = confirmationToken
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Moves one or more messages to a destination folder using the shared Mailozaurr message-action service.")]
    public Task<MessageActionResult> mail_move(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifiers to move.")] string[] messageIds,
        [Description("Destination folder identifier or provider alias.")] string destinationFolderId,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional source folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("Optional confirmation token returned by a matching preview call.")] string? confirmationToken = null,
        CancellationToken cancellationToken = default) =>
        _application.MessageActions.MoveAsync(new MoveMessagesRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageIds = messageIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>(),
            DestinationFolderId = destinationFolderId,
            ConfirmationToken = confirmationToken
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Deletes one or more messages using the shared Mailozaurr message-action service.")]
    public Task<MessageActionResult> mail_delete(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifiers to delete.")] string[] messageIds,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("Optional confirmation token returned by a matching preview call.")] string? confirmationToken = null,
        CancellationToken cancellationToken = default) =>
        _application.MessageActions.DeleteAsync(new DeleteMessagesRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageIds = messageIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>(),
            ConfirmationToken = confirmationToken
        }, cancellationToken);

    [McpServerTool(ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Lists attachment metadata for a specific message without returning the full message body.")]
    public Task<IReadOnlyList<AttachmentSummary>> mail_attachments_list(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifier that owns the attachments.")] string messageId,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        CancellationToken cancellationToken = default) =>
        _application.Read.GetAttachmentsAsync(new ListAttachmentsRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageId = messageId
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Saves a message attachment to a local path that the Mailozaurr server can access.")]
    public Task<OperationResult> mail_attachment_save(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifier that owns the attachment.")] string messageId,
        [Description("The provider-specific attachment identifier to save.")] string attachmentId,
        [Description("The destination file path on the server filesystem.")] string destinationPath,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("When true, allows an existing destination file to be overwritten.")] bool overwrite = false,
        CancellationToken cancellationToken = default) =>
        _application.Read.SaveAttachmentAsync(new SaveAttachmentRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageId = messageId,
            AttachmentId = attachmentId,
            DestinationPath = destinationPath,
            Overwrite = overwrite
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Saves one or more attachments from a message using shared Mailozaurr filtering and batching logic.")]
    public Task<SaveAttachmentsResult> mail_attachments_save(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifier that owns the attachments.")] string messageId,
        [Description("The destination path or directory on the server filesystem.")] string destinationPath,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("Optional explicit attachment identifiers to save.")] string[]? attachmentIds = null,
        [Description("Optional case-insensitive file-name filter.")] string? fileNameContains = null,
        [Description("Optional case-insensitive content-type filter.")] string? contentTypeContains = null,
        [Description("When true, allows existing destination files to be overwritten.")] bool overwrite = false,
        CancellationToken cancellationToken = default) =>
        _application.Read.SaveAttachmentsAsync(new SaveAttachmentsRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageId = messageId,
            DestinationPath = destinationPath,
            AttachmentIds = attachmentIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>(),
            FileNameContains = fileNameContains,
            ContentTypeContains = contentTypeContains,
            Overwrite = overwrite
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Saves attachments from multiple messages using shared Mailozaurr filtering and batching logic.")]
    public Task<SaveAttachmentsManyResult> mail_attachments_save_many(
        [Description("The profile identifier to query.")] string profileId,
        [Description("The provider-specific message identifiers that own the attachments.")] string[] messageIds,
        [Description("The destination path or directory on the server filesystem.")] string destinationPath,
        [Description("Optional mailbox identifier for providers that support multiple mailboxes.")] string? mailboxId = null,
        [Description("Optional folder identifier when the provider requires folder scoping.")] string? folderId = null,
        [Description("Optional explicit attachment identifiers to save.")] string[]? attachmentIds = null,
        [Description("Optional case-insensitive file-name filter.")] string? fileNameContains = null,
        [Description("Optional case-insensitive content-type filter.")] string? contentTypeContains = null,
        [Description("When true, allows existing destination files to be overwritten.")] bool overwrite = false,
        CancellationToken cancellationToken = default) =>
        _application.Read.SaveAttachmentsManyAsync(new SaveAttachmentsManyRequest {
            ProfileId = profileId,
            MailboxId = mailboxId,
            FolderId = folderId,
            MessageIds = messageIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>(),
            DestinationPath = destinationPath,
            AttachmentIds = attachmentIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>(),
            FileNameContains = fileNameContains,
            ContentTypeContains = contentTypeContains,
            Overwrite = overwrite
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = true)]
    [Description("Sends a message using a configured Mailozaurr profile, optionally queueing it after a send failure.")]
    public Task<SendResult> mail_send(
        [Description("The profile identifier to use for sending.")] string profileId,
        [Description("Primary recipient email addresses.")] string[] to,
        [Description("Optional subject line.")] string? subject = null,
        [Description("Optional plain text body.")] string? textBody = null,
        [Description("Optional HTML body.")] string? htmlBody = null,
        [Description("Optional CC recipient email addresses.")] string[]? cc = null,
        [Description("Optional BCC recipient email addresses.")] string[]? bcc = null,
        [Description("Optional Reply-To recipient email addresses.")] string[]? replyTo = null,
        [Description("Optional From email address override.")] string? from = null,
        [Description("Optional attachment file paths on the server filesystem.")] string[]? attachmentPaths = null,
        [Description("When true, persists a failed send in the retry queue.")] bool queueOnFailure = false,
        [Description("Optional JMAP sending identity identifier.")] string? identityId = null,
        CancellationToken cancellationToken = default) =>
        _application.Send.SendAsync(new SendMessageRequest {
            ProfileId = profileId,
            QueueOnFailure = queueOnFailure,
            IdentityId = identityId,
            Message = BuildDraftMessage(profileId, to, subject, textBody, htmlBody, cc, bcc, replyTo, from, attachmentPaths)
        }, cancellationToken);

    [McpServerTool(ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = true)]
    [Description("Sends a complete EML, MSG, OFT or TNEF message file as it is, using a configured Mailozaurr profile. Without overrides it goes to the recipients in the file.")]
    public async Task<SendResult> mail_send_file(
        [Description("The profile identifier to use for sending.")] string profileId,
        [Description("Message file path on the server filesystem.")] string messagePath,
        [Description("Optional recipients. They replace every To, Cc and Bcc recipient of the file.")] string[]? to = null,
        [Description("Optional CC recipients that replace those of the file. An empty list removes them.")] string[]? cc = null,
        [Description("Optional BCC recipients that replace those of the file. An empty list removes them.")] string[]? bcc = null,
        [Description("Optional From email address override. Not possible for signed or encrypted messages.")] string? from = null,
        [Description("Optional subject override. Not possible for signed or encrypted messages.")] string? subject = null,
        [Description("When true, persists a failed send in the retry queue.")] bool queueOnFailure = false,
        [Description("Optional JMAP sending identity identifier.")] string? identityId = null,
        CancellationToken cancellationToken = default) {
        try {
            return await _application.Send.SendAsync(new SendMessageRequest {
                ProfileId = profileId,
                QueueOnFailure = queueOnFailure,
                IdentityId = identityId,
                PreparedMessage = PreparedMailFile.Load(messagePath).WithOverrides(new PreparedMessageOverrides {
                    From = string.IsNullOrWhiteSpace(from) ? null : ToMailboxes(new[] { from! })!.Single(),
                    To = ToMailboxes(to),
                    Cc = ToMailboxes(cc),
                    Bcc = ToMailboxes(bcc),
                    Subject = subject
                })
            }, cancellationToken).ConfigureAwait(false);
        } catch (MessageContentException exception) {
            return new SendResult { ProfileId = profileId, Code = "message_not_sendable", Message = exception.Message };
        }
    }

    // An empty list removes the recipients of the file. A missing one keeps them.
    private static MailboxAddress[]? ToMailboxes(string[]? addresses) =>
        addresses?.Where(address => !string.IsNullOrWhiteSpace(address)).Select(address => new MailboxAddress(string.Empty, address.Trim())).ToArray();
}
