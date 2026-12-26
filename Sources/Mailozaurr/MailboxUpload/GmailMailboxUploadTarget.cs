using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace Mailozaurr.MailboxUpload;

/// <summary>Uploads into a Gmail mailbox. Folders become labels.</summary>
/// <remarks>
/// Messages are added with <c>users.messages.insert</c>, which works like an IMAP append. <c>users.messages.import</c> treats a message
/// like new mail from outside and can classify it. Gmail dates a message by its Date header; it has no way to set another received date.
/// The sign-in needs the scope <c>gmail.modify</c>, or <c>https://mail.google.com/</c>.
/// </remarks>
public sealed class GmailMailboxUploadTarget : MailboxUploadTarget {
    private const long MaxMessageBytes = 150L * 1024 * 1024;
    private const int PositionInterval = 100;
    private readonly GmailApiClient _client;
    private readonly string _userId;
    private readonly HashSet<string> _refusedLabels = new(StringComparer.Ordinal);
    private Dictionary<string, GmailLabel>? _labels;
    private string? _position;
    private int _positionAge;

    /// <summary>Uses a client that is signed in to the mailbox. It is not disposed.</summary>
    /// <param name="client">Signed-in client. Its HTTP timeout has to allow the upload of the largest message.</param>
    /// <param name="userId">Mailbox address, or <c>me</c>.</param>
    public GmailMailboxUploadTarget(GmailApiClient client, string userId = "me") {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        if (string.IsNullOrWhiteSpace(userId)) throw new ArgumentException("A user id is required.", nameof(userId));
        _userId = userId;
    }

    internal override async Task<string> GetMailboxAsync(CancellationToken cancellationToken) =>
        (await RunAsync(() => _client.GetProfileAsync(_userId, cancellationToken), cancellationToken).ConfigureAwait(false)).EmailAddress ?? _userId;

    internal override Task<MailboxUploadTargetFolder> GetFolderAsync(MailboxUploadFolderPath path, bool create, CancellationToken cancellationToken) =>
        RunAsync(async () => {
            if (path.Names.Count == 1 && GetSystemLabel(path.Role) is { } system) {
                if (!_refusedLabels.Contains(system)) return new MailboxUploadTargetFolder(system, system, false);
                // Gmail keeps the names of its own labels for itself.
                path = new MailboxUploadFolderPath(MailboxUploadFolderRole.None, new[] { path.Names[0] + " (uploaded)" });
            }
            string[] names = path.Names.Select(name => name.Trim().Replace('/', '_')).Select(name => name.Length == 0 ? "_" : name).ToArray();
            try {
                return await GetLabelAsync(names, path.Role != MailboxUploadFolderRole.None, create, cancellationToken).ConfigureAwait(false);
            } catch (Exception exception) when (IsRefusedName(exception)) {
                names[0] += " (uploaded)";
                return await GetLabelAsync(names, false, create, cancellationToken).ConfigureAwait(false);
            }
        }, cancellationToken);

    internal override Task<bool> ContainsAsync(MailboxUploadTargetFolder folder, string messageId, CancellationToken cancellationToken) =>
        RunAsync(async () => (await _client.ListAdvancedAsync(_userId, GetQuery(messageId), new[] { folder.Id }, true, 1, null, cancellationToken).ConfigureAwait(false)).Count > 0, cancellationToken);

    internal override async Task<string?> GetPositionAsync(MailboxUploadTargetFolder folder, CancellationToken cancellationToken) {
        // The history only has to start before the upload. A newer start keeps a later search short.
        if (_position == null || _positionAge++ >= PositionInterval) {
            _position = (await RunAsync(() => _client.GetProfileAsync(_userId, cancellationToken), cancellationToken).ConfigureAwait(false)).HistoryId;
            _positionAge = 1;
        }
        return _position;
    }

    internal override async Task<string?> UploadAsync(MailboxUploadTargetFolder folder, MailboxUploadMessage message, Action<string> note, CancellationToken cancellationToken) {
        if (message.Content.LongLength > MaxMessageBytes) {
            throw new MailboxUploadException(MailboxUploadFailure.Refused, $"The message has {message.Content.LongLength:N0} bytes. Gmail accepts up to {MaxMessageBytes:N0}.");
        }
        var labels = new HashSet<string>(StringComparer.Ordinal) { folder.Id };
        if (!message.IsRead) labels.Add("UNREAD");
        if (message.IsFlagged) labels.Add("STARRED");
        foreach (string category in message.Categories) {
            labels.Add((await GetFolderAsync(new MailboxUploadFolderPath(MailboxUploadFolderRole.None, new[] { category }), true, cancellationToken).ConfigureAwait(false)).Id);
        }
        if (message.IsAnswered) note("Gmail does not keep the answered state.");
        if (message.IsDraft && folder.Id != "DRAFT") note("Gmail adds a draft outside its Drafts folder as a normal message.");
        if (message.SentDate == null) note("The message has no Date header, so Gmail uses the time of the upload.");
        else if (message.Date is { } date && (date - message.SentDate.Value).Duration() > TimeSpan.FromDays(1)) note("The received date differs from the Date header by more than a day. Gmail uses the Date header.");

        GmailMessage added;
        try {
            added = await RunAsync(() => _client.InsertAsync(_userId, message.Content, labels, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false);
        } catch (MailboxUploadException exception) when (folder.Id is "SENT" or "DRAFT" && !_refusedLabels.Contains(folder.Id) &&
            exception.InnerException is GmailApiException { StatusCode: HttpStatusCode.BadRequest } refused && refused.ResponseContent.IndexOf("label", StringComparison.OrdinalIgnoreCase) >= 0) {
            _refusedLabels.Add(folder.Id);
            throw new MailboxUploadFolderChangedException();
        }
        return string.IsNullOrEmpty(added.Id) ? null : added.Id;
    }

    internal override Task<MailboxUploadSearch> FindAsync(MailboxUploadAttempt attempt, Func<string, bool> isKnown, CancellationToken cancellationToken) =>
        RunAsync(async () => {
            // The next upload starts after a message that is found here, so the same Message-ID can't match it twice.
            _position = null;
            if (attempt.Position != null) {
                List<string>? added = await GetAddedAsync(attempt.Position, cancellationToken).ConfigureAwait(false);
                if (added != null) {
                    string[] candidates = added.Where(id => !isKnown(id)).ToArray();
                    if (candidates.Length == 0) return MailboxUploadSearch.Missing;
                    if (attempt.MessageId == null) return MailboxUploadSearch.Unclear;
                    foreach (string id in candidates) {
                        if (await HasMessageIdAsync(id, attempt.MessageId, cancellationToken).ConfigureAwait(false)) return MailboxUploadSearch.Found;
                    }
                    return MailboxUploadSearch.Missing;
                }
            }
            // Gmail keeps the history for about a week. After that a match could be an older copy.
            if (attempt.MessageId == null) return MailboxUploadSearch.Unclear;
            IList<GmailMessage> found = await _client.ListAdvancedAsync(_userId, GetQuery(attempt.MessageId), null, true, 20, null, cancellationToken).ConfigureAwait(false);
            return found.All(item => item.Id != null && isKnown(item.Id)) ? MailboxUploadSearch.Missing : MailboxUploadSearch.Unclear;
        }, cancellationToken);

    internal override Task ReconnectAsync(CancellationToken cancellationToken) {
        // A label whose creation got no answer can exist by now.
        _labels = null;
        return Task.CompletedTask;
    }

    private async Task<List<string>?> GetAddedAsync(string position, CancellationToken cancellationToken) {
        var added = new List<string>();
        string? page = null;
        do {
            GmailApiClient.GmailHistoryListResponse history;
            try {
                history = await _client.ListHistoryAsync(_userId, position, historyTypes: new[] { "messageAdded" }, maxResults: 500, pageToken: page, cancellationToken: cancellationToken).ConfigureAwait(false);
            } catch (GmailApiException exception) when (exception.StatusCode == HttpStatusCode.NotFound) {
                return null;
            }
            foreach (GmailApiClient.GmailHistoryRecord record in history.History ?? new()) {
                added.AddRange((record.MessagesAdded ?? new()).Select(item => item.Message?.Id).OfType<string>());
            }
            page = history.NextPageToken;
        } while (!string.IsNullOrEmpty(page));
        return added;
    }

    private async Task<bool> HasMessageIdAsync(string id, string messageId, CancellationToken cancellationToken) {
        try {
            GmailMessage message = await _client.GetMessageWithOptionsAsync(_userId, id, "metadata", new[] { "Message-ID" }, null, cancellationToken).ConfigureAwait(false);
            return (message.Payload?.Headers ?? new()).Any(header => string.Equals(header.Name, "Message-ID", StringComparison.OrdinalIgnoreCase) && IsSameMessageId(header.Value, messageId));
        } catch (GmailApiException exception) when (exception.StatusCode == HttpStatusCode.NotFound) {
            // Someone deleted the message in the meantime.
            return false;
        }
    }

    private async Task<MailboxUploadTargetFolder> GetLabelAsync(string[] names, bool startsWithSystemFolder, bool create, CancellationToken cancellationToken) {
        _labels ??= (await _client.ListLabelsAsync(_userId, cancellationToken).ConfigureAwait(false))
            .Where(item => item.Id != null && item.Name != null && item.Type != "system")
            .GroupBy(item => item.Name!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        string fullName = string.Join("/", names);
        if (_labels.TryGetValue(fullName, out GmailLabel? label)) return new MailboxUploadTargetFolder(label.Name!, label.Id!, false);
        if (!create) return new MailboxUploadTargetFolder(fullName, string.Empty, true);
        // Gmail only shows a label below another one when that one exists too.
        for (int length = startsWithSystemFolder && names.Length > 1 ? 2 : 1; length <= names.Length; length++) {
            string name = string.Join("/", names.Take(length));
            if (_labels.ContainsKey(name)) continue;
            label = await _client.CreateLabelAsync(_userId, new GmailLabel { Name = name }, cancellationToken).ConfigureAwait(false);
            _labels[name] = label;
        }
        return new MailboxUploadTargetFolder(fullName, label!.Id!, true);
    }

    private static string? GetSystemLabel(MailboxUploadFolderRole role) => role switch {
        MailboxUploadFolderRole.Inbox => "INBOX",
        MailboxUploadFolderRole.Sent => "SENT",
        MailboxUploadFolderRole.Drafts => "DRAFT",
        MailboxUploadFolderRole.Trash => "TRASH",
        MailboxUploadFolderRole.Junk => "SPAM",
        _ => null
    };

    private static string GetQuery(string messageId) => "rfc822msgid:" + ImapSentMessageOperations.NormalizeMessageIdToken(messageId);

    private static bool IsRefusedName(Exception exception) => GetStatus(exception) is HttpStatusCode.BadRequest or HttpStatusCode.Conflict;

    private static HttpStatusCode? GetStatus(Exception exception) => exception switch {
        GmailApiException api => api.StatusCode,
#if NET5_0_OR_GREATER
        HttpRequestException http => http.StatusCode,
#endif
        _ => null
    };

    private static async Task<T> RunAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken) {
        try {
            try {
                return await action().ConfigureAwait(false);
            } catch (GmailAuthenticationException exception) when (exception.StatusCode == HttpStatusCode.Unauthorized) {
                // The client asked for a new token, when it has a way to do that.
                return await action().ConfigureAwait(false);
            }
        } catch (GmailAuthenticationException exception) {
            string answer = exception.ResponseContent;
            if (answer.IndexOf("rateLimitExceeded", StringComparison.OrdinalIgnoreCase) >= 0) {
                throw new MailboxUploadException(MailboxUploadFailure.Throttled, "Gmail asks to slow down.", exception);
            }
            throw new MailboxUploadException(MailboxUploadFailure.Stop, exception.StatusCode == HttpStatusCode.Unauthorized
                ? "Gmail does not accept the sign-in any more. Sign in again and run the same upload; it continues from the journal."
                : $"Gmail refused access: {Shorten(answer)}", exception);
        } catch (GmailApiException exception) when (exception.StatusCode != null) {
            int status = (int)exception.StatusCode.Value;
            string answer = $"{exception.Message} {Shorten(exception.ResponseContent)}";
            throw new MailboxUploadException(status == 429 ? MailboxUploadFailure.Throttled : status is >= 500 or 408 ? MailboxUploadFailure.NoAnswer : MailboxUploadFailure.Refused, answer, exception);
        } catch (Exception exception) when (!cancellationToken.IsCancellationRequested && exception is HttpRequestException or IOException or SocketException or OperationCanceledException or GmailApiException or InvalidDataException) {
            throw new MailboxUploadException(MailboxUploadFailure.NoAnswer, $"Gmail did not answer: {exception.Message}", exception);
        }
    }

    private static string Shorten(string value) => value.Length <= 500 ? value : value.Substring(0, 500);
}

/// <summary>The mailbox does not accept the chosen folder. Asking for the folder again gives another one.</summary>
internal sealed class MailboxUploadFolderChangedException : Exception { }
