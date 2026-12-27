using MimeKit;
using OfficeIMO;
using OfficeIMO.Email;

namespace Mailozaurr;

/// <summary>Creates a <see cref="PreparedMessage"/> from a message file or an OfficeIMO document.</summary>
public static class PreparedMailFile {
    // The limit OfficeIMO applies to the other formats.
    private static readonly long MaxEmlBytes = new EmailLoadOptions().MaxInputBytes;

    /// <summary>Loads an EML, MSG, OFT or TNEF file. The body of an EML file is kept byte for byte.</summary>
    /// <param name="path">File to send.</param>
    /// <exception cref="MessageContentException">The file can't be read, is not a message, or can't be sent without losing content.</exception>
    public static PreparedMessage Load(string path) {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A file path is required.", nameof(path));
        var file = new FileInfo(path);
        string extension = file.Extension.ToLowerInvariant();
        if (extension is not (".eml" or ".msg" or ".oft" or ".tnef")) {
            throw new MessageContentException($"'{path}' is not a message file. Use an .eml, .msg, .oft or .tnef file.");
        }
        if (!file.Exists) throw new MessageContentException($"The message file '{path}' was not found.");
        try {
            if (extension == ".eml") return PreparedMessage.FromMimeMessage(LoadEml(file));
            using MailFileMessage loaded = MailFileReader.Read(file);
            return FromMailFile(loaded);
        } catch (Exception exception) when (exception is IOException or InvalidDataException or FormatException or UnauthorizedAccessException or NotSupportedException) {
            throw new MessageContentException($"The message file '{path}' can't be read: {exception.Message}", exception);
        }
    }

    /// <summary>Loads a message file and replaces the addresses, subject, priority and headers that are set in <paramref name="overrides"/>.</summary>
    /// <param name="path">File to send.</param>
    /// <param name="overrides">Values to replace. To replaces every recipient of the message. Empty lists and the Normal priority keep the values of the file; use <see cref="PreparedMessage.WithOverrides"/> to clear them. A body or an attachment is refused.</param>
    /// <exception cref="MessageContentException">The file can't be sent as it is, or the overrides would change its content.</exception>
    public static PreparedMessage Load(string path, DraftMessage overrides) {
        if (overrides == null) throw new ArgumentNullException(nameof(overrides));
        if (!string.IsNullOrEmpty(overrides.TextBody) || !string.IsNullOrEmpty(overrides.HtmlBody) || overrides.Attachments.Count > 0) {
            throw new MessageContentException("A message file is sent as it is, so a body or an attachment can't be added to it.");
        }
        return Load(path).WithOverrides(new PreparedMessageOverrides {
            From = overrides.From == null ? null : ProviderMailSendHandlerSupport.ToMailboxAddress(overrides.From),
            To = Addresses(overrides.To),
            Cc = Addresses(overrides.Cc),
            Bcc = Addresses(overrides.Bcc),
            ReplyTo = Addresses(overrides.ReplyTo),
            Subject = overrides.Subject,
            Priority = overrides.Priority == MessagePriority.Normal ? null : overrides.Priority,
            Headers = overrides.Headers.Count == 0 ? null : overrides.Headers
        });
    }

    /// <summary>Uses a loaded message file.</summary>
    /// <param name="message">Message to send. It is not modified.</param>
    /// <exception cref="MessageContentException">The file was not read completely, or can't be sent without losing content.</exception>
    public static PreparedMessage FromMailFile(MailFileMessage message) {
        if (message == null) throw new ArgumentNullException(nameof(message));
        ThrowIfErrors(message.OfficeLoadReport.NativeDiagnostics, "The message file was not read completely");
        // The loaded document does not keep the bytes of the file, so they come from the file while both still say the same.
        if (message.Format == MailFileFormat.Eml && LoadUnchangedSource(message) is { } source) return PreparedMessage.FromMimeMessage(source);
        PreparedMessage prepared = FromEmailDocument(message.OfficeDocument);
        if (prepared.IsProtected && (message.HasChangedBody || message.HasChangedAttachments)) {
            throw new MessageContentException("The body or attachments of the signed or encrypted message were changed, and its protected content can't be written again. Send the original file, or make a new message.");
        }
        return prepared;
    }

    private static MimeMessage? LoadUnchangedSource(MailFileMessage message) {
        if (!File.Exists(message.FilePath)) return null;
        try {
            MimeMessage source = LoadEml(new FileInfo(message.FilePath));
            // Both sides come from the same reader, so the platform's line ends make no difference.
            using MailFileMessage current = MailFileReader.Read(message.FilePath);
            return EmailSemanticComparer.Compare(message.OfficeDocument, current.OfficeDocument, new EmailSemanticComparisonOptions { Profile = EmailSemanticComparisonProfile.Strict }).IsMatch ? source : null;
        } catch (Exception exception) when (exception is IOException or InvalidDataException or FormatException or UnauthorizedAccessException or MessageContentException) {
            return null;
        }
    }

    /// <summary>Uses an OfficeIMO document, such as a composed reply, a forward or a meeting message.</summary>
    /// <param name="document">Document to send. It is not modified.</param>
    /// <exception cref="MessageContentException">The document can't be written as MIME without losing content.</exception>
    public static PreparedMessage FromEmailDocument(EmailDocument document) {
        if (document == null) throw new ArgumentNullException(nameof(document));
        const string failure = "The message can't be sent without losing content";
        MailFileMimeMessageConversionResult conversion;
        try {
            conversion = Convert(document, OfficeLossPolicy.Fail);
            if (conversion.Message == null) {
                // Every Outlook file has mailbox metadata, such as a conversation index, that no sent message carries.
                string[] losses = Errors(conversion.Diagnostics).Select(item => item.Code)
                    .Where(code => code != EmailDiagnosticCodes.SourceMetadataNotRepresentedInEml).Distinct().ToArray();
                if (losses.Length == 0) {
                    conversion = Convert(document, OfficeLossPolicy.Report);
                } else if (losses.Length == 1 && losses[0] == EmailDiagnosticCodes.ProtectedContentRewrite &&
                    MailFileMimeAdapter.TryGetProtectedMimeEntity(document, out MimeEntity? payload) && IsComplete(payload)) {
                    return FromProtectedPayload(document, payload!);
                }
            }
        } catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or NotSupportedException) {
            throw new MessageContentException($"{failure}: {exception.Message}", exception);
        }
        ThrowIfErrors(conversion.Diagnostics, failure);
        return PreparedMessage.FromMimeMessage(conversion.Message ?? throw new MessageContentException(failure + "."), RemovesSignature(conversion));
    }

    /// <summary>Converts a document for storage in a mailbox. What can't be kept is listed, not refused.</summary>
    internal static MimeMessage ConvertForStorage(EmailDocument document, out IReadOnlyList<string> losses) {
        MailFileMimeMessageConversionResult conversion = Convert(document, OfficeLossPolicy.Report);
        if (conversion.Message == null) {
            ThrowIfErrors(conversion.Diagnostics, "The message can't be converted");
            throw new MessageContentException("The message can't be converted.");
        }
        IEnumerable<EmailDiagnostic> lost = conversion.Diagnostics.Where(item => item.Severity != OfficeDiagnosticSeverity.Information &&
            item.Code != EmailDiagnosticCodes.SourceMetadataNotRepresentedInEml);
        if (conversion.Diagnostics.Any(item => item.Code == EmailDiagnosticCodes.ProtectedContentRewrite) &&
            MailFileMimeAdapter.TryGetProtectedMimeEntity(document, out MimeEntity? payload) && IsComplete(payload)) {
            SetProtectedPayload(conversion.Message, payload!);
            lost = lost.Where(item => item.Code != EmailDiagnosticCodes.ProtectedContentRewrite);
        }
        losses = lost.Select(item => item.Message).Distinct().ToArray();
        return conversion.Message;
    }

    // An Outlook file keeps the protected MIME part whole, so only the headers have to be written around it.
    private static PreparedMessage FromProtectedPayload(EmailDocument document, MimeEntity payload) {
        MailFileMimeMessageConversionResult conversion = Convert(document, OfficeLossPolicy.Report);
        if (conversion.Message == null) {
            ThrowIfErrors(conversion.Diagnostics, "The protected message can't be sent");
            throw new MessageContentException("The protected message can't be sent. Use its .eml file.");
        }
        SetProtectedPayload(conversion.Message, payload);
        return PreparedMessage.FromMimeMessage(conversion.Message, RemovesSignature(conversion));
    }

    private static bool RemovesSignature(MailFileMimeMessageConversionResult conversion) =>
        conversion.Diagnostics.Any(item => item.Code == "EMAIL_TRANSPORT_SIGNATURE_INVALIDATED");

    private static void SetProtectedPayload(MimeMessage message, MimeEntity payload) {
        if (payload is MimePart part) {
            // The file holds the decoded content.
            part.ContentTransferEncoding = ContentEncoding.Base64;
            part.FileName ??= "smime.p7m";
        }
        message.Body = payload;
    }

    private static MailFileMimeMessageConversionResult Convert(EmailDocument document, OfficeLossPolicy lossPolicy) =>
        MailFileMimeAdapter.ConvertToMimeMessage(document, new EmailSaveOptions {
            LossPolicy = lossPolicy,
            // An unchanged document is written from its original bytes.
            PreserveRawSource = true,
            // The recipients of the envelope come from the headers. PreparedMessage keeps Bcc away from the other recipients.
            IncludeBccHeader = true,
            SignatureMutationPolicy = OfficeSignatureMutationPolicy.RemoveInvalidatedSignatures
        });

    private static MailboxAddress[]? Addresses(List<MessageRecipient> recipients) =>
        recipients.Count == 0 ? null : recipients.Select(ProviderMailSendHandlerSupport.ToMailboxAddress).ToArray();

    private static MimeMessage LoadEml(FileInfo file) {
        if (file.Length > MaxEmlBytes) {
            throw new MessageContentException($"'{file.FullName}' is larger than the {MaxEmlBytes / (1024 * 1024)} MB limit for message files.");
        }
        MimeMessage message = MimeMessage.Load(file.FullName);
        return message.Headers.Count > 0 ? message : throw new MessageContentException($"'{file.FullName}' has no message headers.");
    }

    private static bool IsComplete(MimeEntity? payload) =>
        MimeProtection.IsProtected(payload) && payload is not Multipart { Count: < 2 } && payload is not MimePart { Content: null };

    private static IEnumerable<EmailDiagnostic> Errors(IReadOnlyList<EmailDiagnostic> diagnostics) =>
        diagnostics.Where(item => item.Severity == OfficeDiagnosticSeverity.Error);

    private static void ThrowIfErrors(IReadOnlyList<EmailDiagnostic> diagnostics, string context) {
        string[] errors = Errors(diagnostics).Select(item => item.Message).ToArray();
        if (errors.Length > 0) throw new MessageContentException($"{context}: {string.Join(" ", errors)}");
    }
}
