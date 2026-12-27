using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;
using OfficeIMO;
using OfficeIMO.Email;
using OfficeIMO.Email.Data;
using OfficeIMO.Email.Store;

namespace Mailozaurr.MailboxUpload;

/// <summary>One item of a source. Its content is read when it is needed.</summary>
internal sealed class MailboxUploadItem {
    private readonly Func<CancellationToken, MailboxUploadMessage>? _read;

    internal MailboxUploadItem(MailboxUploadSourceFolder folder, string? id, string? subject, Func<CancellationToken, MailboxUploadMessage>? read = null) {
        Folder = folder;
        Id = id;
        Subject = subject;
        _read = read;
    }

    internal MailboxUploadSourceFolder Folder { get; }
    internal string? Id { get; }
    internal string? Subject { get; }

    /// <summary>Tells this message from any other one, also after the source file changed.</summary>
    internal string Identity { get; set; } = string.Empty;
    internal DateTimeOffset? Date { get; set; }
    internal bool IsMail { get; set; } = true;
    internal bool IsDeleted { get; set; }

    /// <summary>Why the item can't be read.</summary>
    internal string? Error { get; set; }

    internal MailboxUploadMessage Read(CancellationToken cancellationToken) => _read!(cancellationToken);
}

/// <summary>Folder of a source. Single files have an empty path.</summary>
internal sealed class MailboxUploadSourceFolder {
    internal MailboxUploadSourceFolder(string sourcePath, IReadOnlyList<string> names, MailboxUploadFolderPath target) {
        SourcePath = sourcePath;
        Names = names;
        Path = string.Join("\\", names);
        Target = target;
    }

    internal string SourcePath { get; }
    internal IReadOnlyList<string> Names { get; }
    internal string Path { get; }
    internal MailboxUploadFolderPath Target { get; }
}

/// <summary>Reads message files, mbox files, stores and mailbox directories one message at a time.</summary>
internal static class MailboxUploadSource {
    private static readonly HashSet<string> MessageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".eml", ".mime" };

    private static readonly Regex BinaryEncoding = new(@"^content-transfer-encoding:\s*binary\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);

    // Outlook's reply history: replied, replied to all, forwarded.
    private static readonly MapiPropertyKey<int> LastVerb = new("PidTagLastVerbExecuted", 0x1081, MapiPropertyType.Integer32);

    internal static IEnumerable<MailboxUploadItem> Read(string path, Func<string, bool> isSelected, CancellationToken cancellationToken) {
        var root = new MailboxUploadSourceFolder(path, Array.Empty<string>(), new MailboxUploadFolderPath(MailboxUploadFolderRole.None, Array.Empty<string>()));
        return Guard(root, () => ReadCore(root, path, isSelected, cancellationToken));
    }

    private static IEnumerable<MailboxUploadItem> ReadCore(MailboxUploadSourceFolder root, string path, Func<string, bool> isSelected, CancellationToken cancellationToken) {
        if (Directory.Exists(path)) {
            using EmailStore directory = OpenStore(path, cancellationToken);
            foreach (MailboxUploadItem item in ReadStore(directory, path, isSelected, cancellationToken)) yield return item;
            yield break;
        }
        string extension = Path.GetExtension(path);
        if (MessageExtensions.Contains(extension)) {
            yield return FromBytes(root, null, StripEnvelopeLine(ReadFile(path)), null);
            yield break;
        }
        if (extension.Equals(".emlx", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".partial.emlx", StringComparison.OrdinalIgnoreCase)) {
            using EmailStore single = OpenStore(path, cancellationToken);
            foreach (EmailStoreItemReference reference in single.EnumerateItems(cancellationToken: cancellationToken)) {
                yield return ReadStoreItem(single, root, reference, holdsMime: true, cancellationToken);
            }
            yield break;
        }
        if (IsMbox(path, extension)) {
            foreach (MailboxUploadItem item in ReadMbox(path, isSelected, cancellationToken)) yield return item;
            yield break;
        }
        using EmailDataArtifact opened = EmailDataArtifact.Open(path, cancellationToken: cancellationToken);
        if (opened.Store != null) {
            foreach (MailboxUploadItem item in ReadStore(opened.Store, path, isSelected, cancellationToken)) yield return item;
        } else if (opened.Email != null) {
            yield return FromDocument(root, null, opened.Email, Hash(ReadFile(path)));
        } else {
            yield return new MailboxUploadItem(root, null, null) { IsMail = false };
        }
    }

    /// <summary>Turns an error of the reader into a failed item, because the rest of the source can't be read after it.</summary>
    private static IEnumerable<MailboxUploadItem> Guard(MailboxUploadSourceFolder folder, Func<IEnumerable<MailboxUploadItem>> read) {
        using IEnumerator<MailboxUploadItem> items = read().GetEnumerator();
        while (true) {
            string? error = null;
            bool more = false;
            try {
                more = items.MoveNext();
            } catch (Exception exception) when (IsReadError(exception)) {
                error = exception.Message;
            }
            if (error != null) {
                yield return new MailboxUploadItem(folder, null, null) { Error = $"The source can't be read any further: {error}" };
                yield break;
            }
            if (!more) yield break;
            yield return items.Current;
        }
    }

    internal static bool IsReadError(Exception exception) => exception is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or FormatException or
        OfficeLimitExceededException or MessageContentException or ArgumentException or InvalidOperationException or KeyNotFoundException or OverflowException;

    private static EmailStore OpenStore(string path, CancellationToken cancellationToken) => EmailStore.Open(path, cancellationToken: cancellationToken);

    private static IEnumerable<MailboxUploadItem> ReadStore(EmailStore store, string path, Func<string, bool> isSelected, CancellationToken cancellationToken) {
        bool holdsMime = store.Format is EmailStoreFormat.MailboxDirectory or EmailStoreFormat.Emlx or EmailStoreFormat.Mbox or EmailStoreFormat.Dbx or EmailStoreFormat.ZimbraTgz;
        string[] leftOut = store.Diagnostics.Where(IsMailLeftOut)
            .Select(finding => finding.Location == null ? finding.Message : $"{finding.Message} ({finding.Location})").ToArray();
        foreach (EmailStoreFolderInfo info in store.Folders) {
            // Search folders list messages of other folders.
            if (info.IsSearchFolder || IsRoot(info) && info.ItemCount == 0) continue;
            MailboxUploadSourceFolder folder = CreateFolder(store, info, path);
            // Messages at the top of a store, such as those of a Maildir, go to the Inbox.
            if (!isSelected(folder.Path.Length > 0 ? folder.Path : "Inbox")) continue;
            foreach (EmailStoreItemReference reference in store.EnumerateItems(new EmailStoreScope { FolderId = info.Id }, cancellationToken)) {
                yield return ReadStoreItem(store, folder, reference, holdsMime, cancellationToken);
            }
        }
        // Last, so that StopOnItemError still uploads what can be read.
        var root = new MailboxUploadSourceFolder(path, Array.Empty<string>(), new MailboxUploadFolderPath(MailboxUploadFolderRole.None, Array.Empty<string>()));
        foreach (string message in leftOut) yield return new MailboxUploadItem(root, null, null) { Error = message };
    }

    // Documents and other items of a Zimbra export that aren't mail don't make an upload incomplete.
    private static bool IsMailLeftOut(EmailDiagnostic finding) =>
        finding.LossKind is OfficeConversionLossKind.Omission or OfficeConversionLossKind.Failure && finding.Code != "EMAIL_STORE_ZIMBRA_ITEMS_UNSUPPORTED";

    private static MailboxUploadItem ReadStoreItem(EmailStore store, MailboxUploadSourceFolder folder, EmailStoreItemReference reference, bool holdsMime,
        CancellationToken cancellationToken) {
        string id = reference.Id.Value;
        try {
            if (holdsMime) {
                EmailDocument document = store.ReadItem(reference, cancellationToken).Document;
                if (store.TryReadOriginalMessage(reference, out byte[]? content, cancellationToken)) return FromBytes(folder, id, StripEnvelopeLine(content), document);
                return FromDocument(folder, id, document, Hash(GetSummaryText(document.MessageId, document.Date, document.ReceivedDate, document.Subject)),
                    // A MIME message is always mail, also when it carries a calendar. Only a Zimbra export has other items next to its messages.
                    isMime: store.Format != EmailStoreFormat.ZimbraTgz);
            }
            EmailStoreItemSummary summary = reference.Summary ?? store.ReadSummary(reference, cancellationToken);
            return new MailboxUploadItem(folder, id, summary.Subject, token => ToMessage(store.ReadItem(reference, token).Document)) {
                Identity = Hash(GetSummaryText(summary.MessageId, summary.SentAt, summary.ReceivedAt, summary.Subject)),
                Date = summary.ReceivedAt ?? summary.SentAt,
                IsMail = IsMail(summary.OutlookItemKind, summary.MessageClass),
                Error = summary.IsHeaderOnly == true ? "The store only has the headers of this message. Its content was never downloaded." : null
            };
        } catch (Exception exception) when (IsReadError(exception)) {
            return new MailboxUploadItem(folder, id, null) { Error = exception.Message };
        }
    }

    private static IEnumerable<MailboxUploadItem> ReadMbox(string path, Func<string, bool> isSelected, CancellationToken cancellationToken) {
        string name = Path.GetFileName(path);
        if (Path.GetExtension(name).ToLowerInvariant() is ".mbox" or ".mbx") name = Path.GetFileNameWithoutExtension(name);
        if (!isSelected(name)) yield break;
        var folder = new MailboxUploadSourceFolder(path, new[] { name }, new MailboxUploadFolderPath(GetRole(name), new[] { name }));
        if (new FileInfo(path).Length == 0) yield break;
        int index = 0;
        foreach (EmailMailboxEntry entry in ReadMboxEntries(path, cancellationToken)) {
            string id = "mbox:item:" + index++.ToString("D8", CultureInfo.InvariantCulture);
            yield return FromBytes(folder, id, entry.Document.RawSource ?? throw new InvalidDataException("The bytes of the message are not available."),
                entry.Document, entry.EnvelopeDate);
        }
    }

    private static IEnumerable<EmailMailboxEntry> ReadMboxEntries(string path, CancellationToken cancellationToken) {
        var options = new EmailMailboxLoadOptions {
            MaxInputBytes = long.MaxValue,
            MaxItems = int.MaxValue,
            LoadOptions = new EmailLoadOptions { PreserveRawSource = true }
        };
        return EmailMailbox.ReadMessages(path, options, cancellationToken).Select(result => result.Entry);
    }

    private static MailboxUploadItem FromBytes(MailboxUploadSourceFolder folder, string? id, byte[] content, EmailDocument? document, DateTimeOffset? envelopeDate = null) {
        document ??= EmailDocument.Load(new ReadOnlyMemory<byte>(content), new EmailLoadOptions { IncludeAttachmentContent = false });
        DateTimeOffset? date = document.ReceivedDate ?? envelopeDate ?? document.Date;
        return new MailboxUploadItem(folder, id, document.Subject, _ => {
            var message = new MailboxUploadMessage(ToCrlf(content));
            using var stream = new MemoryStream(message.Content, writable: false);
            HeaderList headers = HeaderList.Load(stream);
            if (headers.Count == 0) throw new InvalidDataException("The message has no headers.");
            SetHeaders(message, headers);
            SetState(message, document);
            message.Date = date;
            return message;
        }) {
            Identity = Hash(content),
            Date = date,
            // Thunderbird keeps deleted messages in the file until the folder is compacted.
            IsDeleted = IsSet(document, "Deleted") || HasFlag(GetThunderbirdStatus(document), 0x0008)
        };
    }

    private static MailboxUploadItem FromDocument(MailboxUploadSourceFolder folder, string? id, EmailDocument document, string identity, bool isMime = false) =>
        new(folder, id, document.Subject, _ => ToMessage(document)) {
            Identity = identity,
            Date = document.ReceivedDate ?? document.Date,
            IsMail = isMime || IsMail(document.OutlookItemKind, document.MessageClass),
            IsDeleted = IsSet(document, "Deleted")
        };

    private static MailboxUploadMessage ToMessage(EmailDocument document) {
        MimeMessage mime = PreparedMailFile.ConvertForStorage(document, out IReadOnlyList<string> losses);
        // The mailbox has its own place for these.
        foreach (string name in new[] { "Status", "X-Status", "X-Unsent" }) mime.Headers.RemoveAll(name);
        DateTimeOffset? date = document.ReceivedDate ?? document.Date;
        if (date is { } known && !mime.Headers.Contains(HeaderId.Date)) mime.Date = known;
        var message = new MailboxUploadMessage(MimeTransport.Serialize(mime)) { Date = date, Losses = losses };
        SetHeaders(message, mime.Headers);
        SetState(message, document);
        return message;
    }

    private static void SetHeaders(MailboxUploadMessage message, HeaderList headers) {
        message.MessageId = ImapSentMessageOperations.NormalizeMessageIdToken(headers[HeaderId.MessageId]);
        if (headers[HeaderId.Date] is { } date && MimeKit.Utils.DateUtils.TryParse(date, out DateTimeOffset sent)) message.SentDate = sent;
    }

    private static void SetState(MailboxUploadMessage message, EmailDocument document) {
        int? thunderbird = GetThunderbirdStatus(document);
        int? verb = document.Mapi.GetNullableValue(LastVerb);
        // Old mail without a read state would otherwise show up as thousands of unread messages.
        message.IsRead = document.MessageMetadata.IsRead ?? (thunderbird == null || HasFlag(thunderbird, 0x0001));
        message.IsAnswered = IsSet(document, "Answered") || verb is 102 or 103 || HasFlag(thunderbird, 0x0002);
        message.IsForwarded = IsSet(document, "Forwarded") || verb == 104 || HasFlag(thunderbird, 0x1000);
        message.IsFlagged = IsSet(document, "Flagged") || document.MessageMetadata.FollowUp.Status == OutlookFollowUpStatus.Flagged || HasFlag(thunderbird, 0x0004);
        message.IsDraft = document.MessageMetadata.IsDraft;
        message.Categories = document.MessageMetadata.Categories.ToArray();
    }

    /// <summary>Thunderbird's message flags, or null when the message has none.</summary>
    private static int? GetThunderbirdStatus(EmailDocument document) {
        string? value = document.Headers.FirstOrDefault(header => header.Name.Equals("X-Mozilla-Status", StringComparison.OrdinalIgnoreCase))?.Value;
        return int.TryParse(value?.Trim(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int status) ? status : null;
    }

    private static bool HasFlag(int? status, int flag) => (status.GetValueOrDefault() & flag) != 0;

    // OfficeIMO uses these names for the flags of every format.
    private static bool IsSet(EmailDocument document, string flag) => document.Properties.TryGetValue("Emlx:Flag:" + flag, out object? value) && value is true;

    private static bool IsMail(OutlookItemKind kind, string? messageClass) {
        // Meeting and task requests are messages about an appointment or a task.
        if (messageClass != null && (messageClass.StartsWith("IPM.Schedule.Meeting", StringComparison.OrdinalIgnoreCase) ||
            messageClass.StartsWith("IPM.TaskRequest", StringComparison.OrdinalIgnoreCase))) return true;
        return kind is OutlookItemKind.Message or OutlookItemKind.Unknown;
    }

    private static bool IsRoot(EmailStoreFolderInfo folder) =>
        folder.SpecialFolderKind is EmailStoreSpecialFolderKind.Root or EmailStoreSpecialFolderKind.IpmSubtree || folder.Id.Value == "directory:folder:.";

    private static MailboxUploadSourceFolder CreateFolder(EmailStore store, EmailStoreFolderInfo info, string sourcePath) {
        EmailStoreFolderInfo[] path = store.FolderCatalog.GetPath(info.Id).SkipWhile(IsRoot).ToArray();
        var role = MailboxUploadFolderRole.None;
        int start = 0;
        for (int index = 0; index < path.Length; index++) {
            // A name alone only counts at the top. "Projects\Sent" is an ordinary folder.
            if (index > 0 && !path[index].IsRoleFromSource) continue;
            MailboxUploadFolderRole found = GetRole(path[index].SpecialFolderKind);
            if (found == MailboxUploadFolderRole.None) continue;
            role = found;
            start = index;
        }
        string[] names = path.Select(folder => folder.Name).ToArray();
        return new MailboxUploadSourceFolder(sourcePath, names, new MailboxUploadFolderPath(role, names.Skip(start).ToArray()));
    }

    private static MailboxUploadFolderRole GetRole(EmailStoreSpecialFolderKind kind) => kind switch {
        EmailStoreSpecialFolderKind.Inbox => MailboxUploadFolderRole.Inbox,
        EmailStoreSpecialFolderKind.SentItems => MailboxUploadFolderRole.Sent,
        EmailStoreSpecialFolderKind.Drafts => MailboxUploadFolderRole.Drafts,
        EmailStoreSpecialFolderKind.DeletedItems => MailboxUploadFolderRole.Trash,
        EmailStoreSpecialFolderKind.JunkEmail => MailboxUploadFolderRole.Junk,
        EmailStoreSpecialFolderKind.Archive => MailboxUploadFolderRole.Archive,
        _ => MailboxUploadFolderRole.None
    };

    // File names of Thunderbird and other programs that keep one mbox file for each folder.
    private static MailboxUploadFolderRole GetRole(string name) => name.ToLowerInvariant() switch {
        "inbox" => MailboxUploadFolderRole.Inbox,
        "sent" or "sent items" or "sent messages" => MailboxUploadFolderRole.Sent,
        "drafts" => MailboxUploadFolderRole.Drafts,
        "trash" or "deleted items" or "deleted messages" => MailboxUploadFolderRole.Trash,
        "junk" or "spam" => MailboxUploadFolderRole.Junk,
        "archive" or "archives" => MailboxUploadFolderRole.Archive,
        _ => MailboxUploadFolderRole.None
    };

    private static bool IsMbox(string path, string extension) {
        if (extension.ToLowerInvariant() is ".mbox" or ".mbx" && new FileInfo(path).Length == 0) return true;
        using FileStream stream = File.OpenRead(path);
        var start = new byte[8];
        int read = 0, count;
        while (read < start.Length && (count = stream.Read(start, read, start.Length - read)) > 0) read += count;
        string text = Encoding.ASCII.GetString(start, 0, read);
        return text.StartsWith("From ", StringComparison.Ordinal) || text.StartsWith("???From ", StringComparison.Ordinal);
    }

    private static byte[] ReadFile(string path) {
        long limit = new EmailLoadOptions().MaxInputBytes;
        if (new FileInfo(path).Length > limit) throw new InvalidDataException($"The file is larger than the {limit / (1024 * 1024)} MB limit for message files.");
        return File.ReadAllBytes(path);
    }

    // Some programs save a message with the separator line of the mbox format.
    private static byte[] StripEnvelopeLine(byte[] content) {
        if (content.Length < 5 || Encoding.ASCII.GetString(content, 0, 5) != "From ") return content;
        int end = Array.IndexOf(content, (byte)'\n');
        return end < 0 ? content : content.Skip(end + 1).ToArray();
    }

    /// <summary>Mail protocols and signatures use CRLF. Files from other systems often have LF only.</summary>
    private static byte[] ToCrlf(byte[] content) {
        int missing = 0;
        for (int index = 0; index < content.Length; index++) {
            if (content[index] == '\n' && (index == 0 || content[index - 1] != '\r')) missing++;
        }
        if (missing == 0) return content;
        // A part with the binary encoding can hold LF bytes that are not line ends, so the parser has to find the line ends.
        if (BinaryEncoding.IsMatch(Encoding.GetEncoding("iso-8859-1").GetString(content))) return MimeTransport.Serialize(MimeTransport.Parse(content));
        var result = new byte[content.Length + missing];
        int position = 0;
        for (int index = 0; index < content.Length; index++) {
            if (content[index] == '\n' && (index == 0 || content[index - 1] != '\r')) result[position++] = (byte)'\r';
            result[position++] = content[index];
        }
        return result;
    }

    private static string GetSummaryText(string? messageId, DateTimeOffset? sent, DateTimeOffset? received, string? subject) =>
        string.Join("\n", messageId, sent?.UtcTicks.ToString(CultureInfo.InvariantCulture), received?.UtcTicks.ToString(CultureInfo.InvariantCulture), subject);

    internal static string Hash(string text) => Hash(Encoding.UTF8.GetBytes(text));

    internal static string Hash(byte[] content) {
        using var stream = new MemoryStream(content, writable: false);
        return Hash(stream);
    }

    internal static string Hash(Stream content) {
        using SHA256 sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(content), 0, 16).Replace("-", string.Empty);
    }
}
