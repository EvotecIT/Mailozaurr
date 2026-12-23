using OfficeIMO;
using OfficeIMO.Email;
using OfficeIMO.Email.Data;
using OfficeIMO.Email.Store;
using System.Globalization;
using System.Text;

namespace Mailozaurr;

/// <summary>A message read from a local email file or offline archive. It keeps no file handle open.</summary>
/// <remarks>Saving and exporting reopen the source, which must be unchanged since the message was read.</remarks>
public sealed class MailSourceMessage {
    private readonly MailSourceFile _source;
    private readonly EmailStoreItemReference? _reference;

    internal MailSourceMessage(MailSourceFile source, EmailDocument document,
        EmailStoreItemReference? reference = null, string? folderPath = null,
        EmailStoreItemContentAvailability? availability = null) {
        _source = source;
        _reference = reference;
        Id = reference?.Id.Value ?? document.MessageId ?? "message";
        FolderPath = folderPath;
        Subject = document.Subject;
        From = document.From;
        To = Addresses(document, EmailRecipientKind.To);
        Cc = Addresses(document, EmailRecipientKind.Cc);
        Bcc = Addresses(document, EmailRecipientKind.Bcc);
        Date = document.Date;
        ReceivedDate = document.ReceivedDate;
        TextBody = document.Body.Text;
        HtmlBody = document.Body.Html;
        RtfBody = document.Body.Rtf;
        ContentAvailability = availability;
        Attachments = document.Attachments.Select((attachment, index) =>
            new MailSourceAttachment(this, attachment, index)).ToArray();
        ExportName = SanitizeName(Subject) + "-" + StableHash(SourcePath + "\n" + Id);
    }

    /// <summary>Stable item identifier within the source.</summary>
    public string Id { get; }
    /// <summary>Absolute local source path.</summary>
    public string SourcePath => _source.Path;
    /// <summary>Store folder path, or null for an individual file.</summary>
    public string? FolderPath { get; }
    /// <summary>Message subject.</summary>
    public string? Subject { get; }
    /// <summary>Represented author.</summary>
    public EmailAddress? From { get; }
    /// <summary>Primary recipients.</summary>
    public IReadOnlyList<EmailAddress> To { get; }
    /// <summary>Carbon-copy recipients.</summary>
    public IReadOnlyList<EmailAddress> Cc { get; }
    /// <summary>Blind-carbon-copy recipients.</summary>
    public IReadOnlyList<EmailAddress> Bcc { get; }
    /// <summary>Declared sent date.</summary>
    public DateTimeOffset? Date { get; }
    /// <summary>Received date when available.</summary>
    public DateTimeOffset? ReceivedDate { get; }
    /// <summary>Plain-text body alternative, when present.</summary>
    public string? TextBody { get; }
    /// <summary>Original HTML body alternative, when present. It is untrusted markup.</summary>
    public string? HtmlBody { get; }
    /// <summary>RTF body alternative, when present.</summary>
    public string? RtfBody { get; }
    /// <summary>Attachment descriptions without their content.</summary>
    public IReadOnlyList<MailSourceAttachment> Attachments { get; }
    /// <summary>Local-cache availability reported by the store reader; null for individual files.</summary>
    public EmailStoreItemContentAvailability? ContentAvailability { get; }
    /// <summary>File name stem built from the subject and source identity, used by batch exports.</summary>
    public string ExportName { get; }

    /// <summary>Reopens the source, passes the complete document to the operation and closes both.</summary>
    internal T UseDocument<T>(Func<EmailDocument, T> operation, CancellationToken cancellationToken = default) {
        _source.Validate();
        using EmailDataOpenResult data = _source.Open(content: true, cancellationToken);
        using EmailDocument document = _reference == null
            ? data.EmailDocument ?? throw new InvalidDataException("The source is no longer an email file.")
            : (data.Store ?? throw new InvalidDataException("The source is no longer a mail store."))
                .ReadItem(_reference, new EmailStoreItemReadOptions {
                    Parts = EmailStoreItemReadParts.All, PreferStreamingAttachmentContent = true
                }, cancellationToken).Document;
        _source.Validate();
        if (document.Subject != Subject || document.Body.Text != TextBody || document.Body.Html != HtmlBody ||
            document.Attachments.Count != Attachments.Count)
            throw new IOException("The source message changed after it was read. Read it again before exporting.");
        return operation(document);
    }

    /// <summary>Extracts selected top-level attachments, including hidden ones.</summary>
    internal EmailAttachmentExtractionResult SaveAttachments(string directory, IEnumerable<int> indexes,
        CancellationToken cancellationToken = default, string? fileNamePrefix = null) =>
        UseDocument(document => document.ExtractAttachments(directory, new EmailAttachmentExtractionOptions {
            IncludeHidden = true,
            SelectedAttachmentIndexes = indexes.ToArray(),
            FileNamePrefix = fileNamePrefix
        }, cancellationToken), cancellationToken);

    private static EmailAddress[] Addresses(EmailDocument document, EmailRecipientKind kind) =>
        document.Recipients.Where(recipient => recipient.Kind == kind).Select(recipient => recipient.Address).ToArray();

    // Export names stay the same between runs, so a repeated export finds its earlier files.
    private static string SanitizeName(string? value) {
        const int maxCharacters = 100;
        const int maxBytes = 120;
        const string fallback = "message";
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var name = new StringBuilder();
        int bytes = 0;
        bool replaced = false;
        foreach (char character in value!) {
            bool allowed = char.IsLetterOrDigit(character) || character is '-' or '_' or '.';
            if (!allowed && replaced) continue;
            char next = allowed ? character : '_';
            int length = next <= 0x7F ? 1 : next <= 0x7FF ? 2 : 3;
            if (name.Length >= maxCharacters || bytes + length > maxBytes) break;
            name.Append(next);
            bytes += length;
            replaced = !allowed;
        }
        string result = name.ToString().Trim(' ', '.');
        return result.Length == 0 ? fallback : result;
    }

    private static string StableHash(string value) {
        ulong hash = 14695981039346656037UL;
        foreach (byte item in Encoding.UTF8.GetBytes(value)) {
            hash ^= item;
            hash = unchecked(hash * 1099511628211UL);
        }
        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }
}

/// <summary>Attachment description tied to one source message. It holds no content.</summary>
public sealed class MailSourceAttachment {
    internal MailSourceAttachment(MailSourceMessage message, EmailAttachment attachment, int index) {
        Message = message;
        Index = index;
        FileName = attachment.FileName;
        ContentType = attachment.ContentType;
        ContentId = attachment.ContentId;
        ContentLocation = attachment.ContentLocation;
        IsInline = attachment.IsInline;
        IsHidden = attachment.IsHidden;
        Size = attachment.Length;
    }

    /// <summary>Owning source message.</summary>
    public MailSourceMessage Message { get; }
    /// <summary>Zero-based position in the source attachment collection.</summary>
    public int Index { get; }
    /// <summary>Original, untrusted filename.</summary>
    public string? FileName { get; }
    /// <summary>Declared media type.</summary>
    public string? ContentType { get; }
    /// <summary>Embedded resource identifier.</summary>
    public string? ContentId { get; }
    /// <summary>Embedded resource location.</summary>
    public string? ContentLocation { get; }
    /// <summary>Whether marked inline by the source.</summary>
    public bool IsInline { get; }
    /// <summary>Whether hidden by Outlook.</summary>
    public bool IsHidden { get; }
    /// <summary>Declared decoded size.</summary>
    public long Size { get; }
}
