using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;

namespace Mailozaurr.MailboxUpload;

/// <summary>Uploads into an IMAP mailbox, including Microsoft 365 with an OAuth sign-in.</summary>
public sealed class ImapMailboxUploadTarget : MailboxUploadTarget {
    private static readonly Regex SuggestedBackoff = new(@"Suggested Backoff Time:\s*(\d+)\s*milliseconds", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private readonly string _mailbox;
    private readonly Func<CancellationToken, Task<ImapClient>>? _reconnect;
    private readonly Dictionary<string, List<IMailFolder>> _children = new(StringComparer.Ordinal);
    private ImapClient _client;
    private IMailFolder? _open;

    /// <summary>Uses a signed-in client. It is not disposed.</summary>
    /// <param name="client">Connected and authenticated client.</param>
    /// <param name="mailbox">Name of the mailbox, such as its address. The journal belongs to this name.</param>
    /// <param name="reconnect">
    /// Opens a new signed-in client after the connection was lost. The caller disposes the clients. Without it, the upload stops and
    /// continues from the journal the next time.
    /// </param>
    public ImapMailboxUploadTarget(ImapClient client, string mailbox, Func<CancellationToken, Task<ImapClient>>? reconnect = null) {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        if (string.IsNullOrWhiteSpace(mailbox)) throw new ArgumentException("A mailbox name is required.", nameof(mailbox));
        _mailbox = mailbox;
        _reconnect = reconnect;
    }

    internal override Task<string> GetMailboxAsync(CancellationToken cancellationToken) => Task.FromResult(_mailbox);

    internal override Task<MailboxUploadTargetFolder> GetFolderAsync(MailboxUploadFolderPath path, bool create, CancellationToken cancellationToken) =>
        RunAsync(async () => {
            IMailFolder? parent = null;
            int index = 0;
            if (path.Role != MailboxUploadFolderRole.None && await FindSpecialFolderAsync(path.Role, cancellationToken).ConfigureAwait(false) is { } special) {
                parent = special;
                index = 1;
            }
            parent ??= _client.PersonalNamespaces.Count > 0 ? _client.GetFolder(_client.PersonalNamespaces[0]) : _client.Inbox;
            char separator = parent.DirectorySeparator != '\0' ? parent.DirectorySeparator : _client.Inbox.DirectorySeparator;
            bool isNew = false;
            string fullName = parent.FullName;
            for (; index < path.Names.Count; index++) {
                string name = ToFolderName(path.Names[index], separator);
                IMailFolder? child = isNew && !create ? null : await FindChildAsync(parent, name, cancellationToken).ConfigureAwait(false);
                fullName = child?.FullName ?? (fullName.Length == 0 ? name : fullName + separator + name);
                if (child == null) {
                    isNew = true;
                    if (!create) continue;
                    child = await parent.CreateAsync(name, true, cancellationToken).ConfigureAwait(false)
                        ?? throw new MailboxUploadException(MailboxUploadFailure.Refused, $"The server did not create the folder '{fullName}'.");
                    _children[parent.FullName].Add(child);
                    try {
                        // Many mail programs only show subscribed folders.
                        await child.SubscribeAsync(cancellationToken).ConfigureAwait(false);
                    } catch (ImapCommandException) {
                        // The folder works without it.
                    }
                }
                parent = child;
            }
            return new MailboxUploadTargetFolder(fullName, fullName, isNew);
        }, cancellationToken);

    internal override Task<bool> ContainsAsync(MailboxUploadTargetFolder folder, string messageId, CancellationToken cancellationToken) =>
        RunAsync(async () => (await SearchAsync(await OpenAsync(folder.Id, cancellationToken).ConfigureAwait(false), messageId, cancellationToken).ConfigureAwait(false)).Count > 0, cancellationToken);

    internal override Task<string?> GetPositionAsync(MailboxUploadTargetFolder folder, CancellationToken cancellationToken) =>
        RunAsync<string?>(async () => {
            IMailFolder open = await OpenAsync(folder.Id, cancellationToken).ConfigureAwait(false);
            uint next = await GetNextUidAsync(open, cancellationToken).ConfigureAwait(false);
            return next == 0 ? null : string.Format(CultureInfo.InvariantCulture, "{0}:{1}", open.UidValidity, next);
        }, cancellationToken);

    internal override byte[] GetSentBytes(byte[] content) => ImapUploadMimeMessage.EndWithNewLine(content);

    internal override Task<string?> UploadAsync(MailboxUploadTargetFolder folder, MailboxUploadMessage message, Action<string> note, CancellationToken cancellationToken) {
        MimeKit.MimeMessage mime = ImapUploadMimeMessage.Create(message.Content);
        return RunAsync<string?>(async () => {
            IMailFolder open = await OpenAsync(folder.Id, cancellationToken).ConfigureAwait(false);
            if ((open.AppendLimit ?? _client.AppendLimit) is uint limit && message.Content.LongLength > limit) {
                throw new MailboxUploadException(MailboxUploadFailure.Refused, $"The message has {message.Content.LongLength:N0} bytes. The server accepts up to {limit:N0}.");
            }
            MessageFlags flags = MessageFlags.None;
            if (message.IsRead) flags |= MessageFlags.Seen;
            if (message.IsFlagged) flags |= MessageFlags.Flagged;
            if (message.IsAnswered) flags |= MessageFlags.Answered;
            if (message.IsDraft) flags |= MessageFlags.Draft;
            var request = new AppendRequest(mime, flags, GetKeywords(open, message, note));
            if (message.Date is { } date) request.InternalDate = date;
            else note("No date was found, so the server uses the time of the upload.");

            UniqueId? uid = await open.AppendAsync(MimeKit.FormatOptions.Default, request, cancellationToken).ConfigureAwait(false);
            if (uid is not { } added) return null;
            return GetServerId(folder.Id, added.Validity != 0 ? added.Validity : open.UidValidity, added.Id);
        }, cancellationToken);
    }

    internal override Task<MailboxUploadSearchResult> FindAsync(MailboxUploadAttempt attempt, Func<string, bool> isKnown, CancellationToken cancellationToken) =>
        RunAsync(async () => {
            IMailFolder open;
            try {
                await _client.NoOpAsync(cancellationToken).ConfigureAwait(false);
                open = await OpenAsync(attempt.Folder, cancellationToken).ConfigureAwait(false);
            } catch (FolderNotFoundException) {
                // Someone can have renamed it with the message inside.
                return MailboxUploadSearchResult.Unclear;
            }
            string[] position = attempt.Position?.Split(':') ?? Array.Empty<string>();
            // Without the position, or in a folder that was made again, a match could be an older copy.
            if (position.Length != 2 || !uint.TryParse(position[0], out uint validity) || !uint.TryParse(position[1], out uint first) || validity != open.UidValidity) return MailboxUploadSearchResult.Unclear;

            uint next = await GetNextUidAsync(open, cancellationToken).ConfigureAwait(false);
            IList<IMessageSummary> added = await open.FetchAsync(new UniqueIdRange(validity, first, uint.MaxValue),
                MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Size, cancellationToken).ConfigureAwait(false);
            bool unclear = next == 0;
            var present = new HashSet<uint>();
            foreach (IMessageSummary item in added) {
                // A range that starts after the last message still returns that message.
                if (item.UniqueId.Id < first) continue;
                present.Add(item.UniqueId.Id);
                string id = GetServerId(attempt.Folder, validity, item.UniqueId.Id);
                if (isKnown(id)) continue;
                bool isOther = HasOtherMessageId(attempt, item.Envelope?.MessageId);
                if (item.Size == attempt.Size || IsSameMessageId(item.Envelope?.MessageId, attempt.MessageId)) {
                    try {
                        using Stream content = await open.GetStreamAsync(item.UniqueId, string.Empty, cancellationToken).ConfigureAwait(false);
                        if (MailboxUploadSource.Hash(content) == attempt.ContentHash) return MailboxUploadSearchResult.Found(id);
                    } catch (MessageNotFoundException) {
                        isOther = false;
                    }
                }
                unclear |= !isOther;
            }
            // A new message that is gone again could have been this one, moved by a rule or by someone.
            for (uint uid = first; uid < next && !unclear; uid++) unclear = !present.Contains(uid) && !isKnown(GetServerId(attempt.Folder, validity, uid));
            return unclear ? MailboxUploadSearchResult.Unclear : MailboxUploadSearchResult.Missing;
        }, cancellationToken);

    internal override async Task ReconnectAsync(CancellationToken cancellationToken) {
        if (_client.IsConnected && _client.IsAuthenticated) return;
        if (_reconnect == null) {
            throw new MailboxUploadException(MailboxUploadFailure.Stop, "The connection to the IMAP server was lost. Connect again and run the same upload; it continues from the journal.");
        }
        try {
            _client = await _reconnect(cancellationToken).ConfigureAwait(false);
        } catch (MailKit.Security.AuthenticationException exception) {
            throw new MailboxUploadException(MailboxUploadFailure.Stop, $"The connection to the IMAP server was lost and the server does not accept the sign-in any more. Connect again and run the same upload; it continues from the journal. {exception.Message}", exception);
        } catch (Exception exception) when (!cancellationToken.IsCancellationRequested) {
            throw new MailboxUploadException(MailboxUploadFailure.NoAnswer, $"The connection to the IMAP server was lost and could not be opened again: {exception.Message}", exception);
        }
        _open = null;
        _children.Clear();
    }

    private async Task<IMailFolder> OpenAsync(string fullName, CancellationToken cancellationToken) {
        if (_open is { IsOpen: true } && _open.FullName == fullName) return _open;
        IMailFolder folder = await _client.GetFolderAsync(fullName, cancellationToken).ConfigureAwait(false);
        if (!folder.IsOpen || folder.Access != FolderAccess.ReadWrite) {
            // Only a writable folder tells which keywords it keeps.
            await folder.OpenAsync(FolderAccess.ReadWrite, cancellationToken).ConfigureAwait(false);
        }
        return _open = folder;
    }

    // Asked each time, because other programs add messages too.
    private static async Task<uint> GetNextUidAsync(IMailFolder folder, CancellationToken cancellationToken) {
        await folder.StatusAsync(StatusItems.UidNext, cancellationToken).ConfigureAwait(false);
        return folder.UidNext?.Id ?? 0;
    }

    private static async Task<IReadOnlyList<UniqueId>> SearchAsync(IMailFolder folder, string messageId, CancellationToken cancellationToken) {
        string id = ImapSentMessageOperations.NormalizeMessageIdToken(messageId)!;
        IList<UniqueId> found = await folder.SearchAsync(SearchQuery.HeaderContains("Message-ID", id), cancellationToken).ConfigureAwait(false);
        if (found.Count == 0) return Array.Empty<UniqueId>();
        // The search also matches longer ids that contain this one.
        IList<IMessageSummary> summaries = await folder.FetchAsync(found, MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope, cancellationToken).ConfigureAwait(false);
        return summaries.Where(item => IsSameMessageId(item.Envelope?.MessageId, id)).Select(item => item.UniqueId).ToArray();
    }

    private async Task<IMailFolder?> FindChildAsync(IMailFolder parent, string name, CancellationToken cancellationToken) {
        if (!_children.TryGetValue(parent.FullName, out List<IMailFolder>? children)) {
            children = (await parent.GetSubfoldersAsync(false, cancellationToken).ConfigureAwait(false)).ToList();
            _children[parent.FullName] = children;
        }
        return children.FirstOrDefault(folder => folder.Name == name) ??
            children.FirstOrDefault(folder => string.Equals(folder.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<IMailFolder?> FindSpecialFolderAsync(MailboxUploadFolderRole role, CancellationToken cancellationToken) {
        if (role == MailboxUploadFolderRole.Inbox) return _client.Inbox;
        SpecialFolder special = role switch {
            MailboxUploadFolderRole.Sent => SpecialFolder.Sent,
            MailboxUploadFolderRole.Drafts => SpecialFolder.Drafts,
            MailboxUploadFolderRole.Trash => SpecialFolder.Trash,
            MailboxUploadFolderRole.Junk => SpecialFolder.Junk,
            _ => SpecialFolder.Archive
        };
        if ((_client.Capabilities.Contains(ImapCapability.SpecialUse) || _client.Capabilities.Contains(ImapCapability.XList)) && _client.GetFolder(special) is { } marked) return marked;

        // Servers without SPECIAL-USE have these folders by name, at the top or below the Inbox.
        string[] names = role switch {
            MailboxUploadFolderRole.Sent => new[] { "Sent", "Sent Items", "Sent Messages", "Sent Mail" },
            MailboxUploadFolderRole.Drafts => new[] { "Drafts", "Draft" },
            MailboxUploadFolderRole.Trash => new[] { "Trash", "Deleted Items", "Deleted Messages", "Bin" },
            MailboxUploadFolderRole.Junk => new[] { "Junk", "Junk Email", "Junk E-mail", "Spam", "Bulk Mail" },
            _ => new[] { "Archive", "Archives" }
        };
        IMailFolder root = _client.PersonalNamespaces.Count > 0 ? _client.GetFolder(_client.PersonalNamespaces[0]) : _client.Inbox;
        foreach (IMailFolder parent in root.FullName == _client.Inbox.FullName ? new[] { root } : new[] { root, _client.Inbox }) {
            foreach (string name in names) {
                if (await FindChildAsync(parent, name, cancellationToken).ConfigureAwait(false) is { } folder) return folder;
            }
        }
        return null;
    }

    private static string ToFolderName(string name, char separator) {
        var result = new StringBuilder(name.Length);
        // '*' and '%' are wildcards in folder lists.
        foreach (char character in name.Trim()) result.Append(character == separator || character is '*' or '%' || char.IsControl(character) ? '_' : character);
        return result.Length == 0 ? "_" : result.ToString();
    }

    private static HashSet<string> GetKeywords(IMailFolder folder, MailboxUploadMessage message, Action<string> note) {
        var keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool acceptsNew = (folder.PermanentFlags & MessageFlags.UserDefined) != 0;
        bool lost = false;
        foreach (string category in message.IsForwarded ? message.Categories.Concat(new[] { "$Forwarded" }) : message.Categories) {
            // A keyword is an ASCII word without spaces and list characters.
            string keyword = new(category.Trim().Select(character => character is ' ' or '(' or ')' or '{' or '%' or '*' or '"' or '\\' or ']' ? '_' : character).ToArray());
            bool valid = keyword.Length > 0 && keyword.All(character => character is > ' ' and < (char)127);
            if (valid && (acceptsNew || folder.PermanentKeywords.Contains(keyword))) keywords.Add(keyword);
            else if (category != "$Forwarded") lost = true;
        }
        if (lost) note("Categories the folder does not accept as keywords were left out.");
        return keywords;
    }

    private static string GetServerId(string folder, uint validity, uint uid) => string.Format(CultureInfo.InvariantCulture, "{0}:{1}:{2}", validity, uid, folder);

    private static async Task<T> RunAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken) {
        try {
            return await action().ConfigureAwait(false);
        } catch (ImapCommandException exception) {
            throw Translate(exception);
        } catch (FolderNotFoundException exception) {
            throw new MailboxUploadException(MailboxUploadFailure.Refused, $"The folder '{exception.FolderName}' was not found.", exception);
        } catch (Exception exception) when (!cancellationToken.IsCancellationRequested && exception is IOException or SocketException or TimeoutException or OperationCanceledException or
            ImapProtocolException or ServiceNotConnectedException or ServiceNotAuthenticatedException) {
            throw new MailboxUploadException(MailboxUploadFailure.NoAnswer, $"The connection to the IMAP server was lost: {exception.Message}", exception);
        }
    }

    private static MailboxUploadException Translate(ImapCommandException exception) {
        string answer = string.IsNullOrWhiteSpace(exception.ResponseText) ? exception.Message : exception.ResponseText;
        Match backoff = SuggestedBackoff.Match(answer);
        if (backoff.Success) {
            double wait = double.Parse(backoff.Groups[1].Value, CultureInfo.InvariantCulture);
            return new MailboxUploadException(MailboxUploadFailure.Throttled, answer, exception, TimeSpan.FromMilliseconds(Math.Min(wait, 600_000)));
        }
        bool Has(ImapResponseCodeType type) => exception.ResponseCodes.Any(code => code.Type == type);
        // Older servers only say it in the text.
        if (Has(ImapResponseCodeType.OverQuota) || answer.IndexOf("quota", StringComparison.OrdinalIgnoreCase) >= 0) {
            return new MailboxUploadException(MailboxUploadFailure.Stop, $"The mailbox is full: {answer}", exception);
        }
        if (Has(ImapResponseCodeType.InUse) || Has(ImapResponseCodeType.Unavailable) || Has(ImapResponseCodeType.TempFail)) {
            return new MailboxUploadException(MailboxUploadFailure.Throttled, answer, exception);
        }
        return new MailboxUploadException(MailboxUploadFailure.Refused, $"The server refused it: {answer}", exception);
    }
}
