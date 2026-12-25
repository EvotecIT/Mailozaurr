using MimeKit;
using OfficeIMO;
using OfficeIMO.Email;

namespace Mailozaurr;

/// <summary>Bridges OfficeIMO email artifacts to Mailozaurr's MimeKit transport and security owner.</summary>
public static class MailFileMimeAdapter {
    /// <summary>Projects an OfficeIMO document to MimeKit while retaining structured write diagnostics.</summary>
    public static MailFileMimeMessageConversionResult ConvertToMimeMessage(EmailDocument document,
        EmailSaveOptions? options = null) {
        if (document == null) throw new ArgumentNullException(nameof(document));
        EmailSaveOptions effective = MailFileDocumentIO.ForFormat(options, EmailFileFormat.Eml)!;
        using FileStream stream = MailFileMimeTemporaryStorage.Create(asynchronous: false);
        EmailSaveReport report;
        try {
            report = document.Save(stream, effective);
        } catch (OfficeConversionException exception) when (exception.Report is EmailSaveReport refused) {
            return new MailFileMimeMessageConversionResult(null, refused);
        } catch (InvalidDataException) {
            return new MailFileMimeMessageConversionResult(null, CollectWriteErrors(document, effective));
        }
        stream.Position = 0;
        return new MailFileMimeMessageConversionResult(MimeMessage.Load(stream), report);
    }

    /// <summary>Asynchronously projects an OfficeIMO document to MimeKit while retaining write diagnostics.</summary>
    public static async Task<MailFileMimeMessageConversionResult> ConvertToMimeMessageAsync(
        EmailDocument document, EmailSaveOptions? options = null,
        CancellationToken cancellationToken = default) {
        if (document == null) throw new ArgumentNullException(nameof(document));
        EmailSaveOptions effective = MailFileDocumentIO.ForFormat(options, EmailFileFormat.Eml)!;
        using FileStream stream = MailFileMimeTemporaryStorage.Create(asynchronous: true);
        EmailSaveReport report;
        try {
            report = await document.SaveAsync(stream, effective, cancellationToken).ConfigureAwait(false);
        } catch (OfficeConversionException exception) when (exception.Report is EmailSaveReport refused) {
            return new MailFileMimeMessageConversionResult(null, refused);
        } catch (InvalidDataException) {
            return new MailFileMimeMessageConversionResult(null, CollectWriteErrors(document, effective));
        }
        stream.Position = 0;
        MimeMessage message = await MimeMessage.LoadAsync(stream, cancellationToken).ConfigureAwait(false);
        return new MailFileMimeMessageConversionResult(message, report);
    }

    // A write that fails while serializing throws without its report. Writing the message once more as a
    // mailbox entry returns the same diagnostics; the bytes are discarded.
    private static EmailSaveReport CollectWriteErrors(EmailDocument document, EmailSaveOptions options) {
        EmailSaveReport report = new EmailMailboxWriter(new EmailMailboxSaveOptions {
            MessageOptions = options,
            LossPolicy = OfficeLossPolicy.Report
        }).WriteEntries(new[] { new EmailMailboxEntry(document) }, Stream.Null);
        return report.HasErrors ? report : throw new InvalidDataException(
            "The email document could not be projected to MIME.");
    }

    /// <summary>Creates a MimeKit message from an OfficeIMO email or Outlook message document.</summary>
    public static MimeMessage ToMimeMessage(EmailDocument document) {
        MailFileMimeMessageConversionResult conversion = ConvertToMimeMessage(document);
        MailFileDiagnostics.ThrowIfErrors(
            conversion.Diagnostics, "The email document could not be projected to MIME");
        return conversion.Message ?? throw new InvalidDataException(
            "The email document did not produce a MIME message.");
    }

    /// <summary>Asynchronously creates a MimeKit message from an OfficeIMO document.</summary>
    public static async Task<MimeMessage> ToMimeMessageAsync(EmailDocument document,
        CancellationToken cancellationToken = default) {
        MailFileMimeMessageConversionResult conversion = await ConvertToMimeMessageAsync(
            document, cancellationToken: cancellationToken).ConfigureAwait(false);
        MailFileDiagnostics.ThrowIfErrors(
            conversion.Diagnostics, "The email document could not be projected to MIME");
        return conversion.Message ?? throw new InvalidDataException(
            "The email document did not produce a MIME message.");
    }

    /// <summary>Serializes a MimeKit message and parses it into an OfficeIMO document with structured diagnostics.</summary>
    /// <remarks>Dispose the result after using file-backed attachment content.</remarks>
    public static MailFileEmailDocumentConversionResult ConvertToEmailDocument(MimeMessage message,
        EmailLoadOptions? options = null, bool useFileBackedContent = true,
        CancellationToken cancellationToken = default) {
        if (message == null) throw new ArgumentNullException(nameof(message));
        EmailLoadOptions loadOptions = CreateLoadOptions(options, useFileBackedContent);
        using FileStream stream = MailFileMimeTemporaryStorage.Create(asynchronous: false);
        var bounded = new MailFileBoundedWriteStream(stream, loadOptions.MaxInputBytes);
        message.WriteTo(bounded, cancellationToken);
        bounded.Flush();
        stream.Position = 0;
        try {
            return new MailFileEmailDocumentConversionResult(
                MailFileDocumentIO.Load(stream, loadOptions, cancellationToken));
        } catch (MailFileLoadException exception) {
            throw exception.ToInvalidData("The MIME message could not be projected to an email document");
        }
    }

    /// <summary>Asynchronously serializes a MimeKit message and parses it into an OfficeIMO document.</summary>
    /// <remarks>Dispose the result after using file-backed attachment content.</remarks>
    public static async Task<MailFileEmailDocumentConversionResult> ConvertToEmailDocumentAsync(
        MimeMessage message, EmailLoadOptions? options = null, bool useFileBackedContent = true,
        CancellationToken cancellationToken = default) {
        if (message == null) throw new ArgumentNullException(nameof(message));
        EmailLoadOptions loadOptions = CreateLoadOptions(options, useFileBackedContent);
        using FileStream stream = MailFileMimeTemporaryStorage.Create(asynchronous: true);
        var bounded = new MailFileBoundedWriteStream(stream, loadOptions.MaxInputBytes);
        await message.WriteToAsync(bounded, cancellationToken).ConfigureAwait(false);
        await bounded.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Position = 0;
        try {
            return new MailFileEmailDocumentConversionResult(await MailFileDocumentIO.LoadAsync(
                stream, loadOptions, cancellationToken).ConfigureAwait(false));
        } catch (MailFileLoadException exception) {
            throw exception.ToInvalidData("The MIME message could not be projected to an email document");
        }
    }

    private static EmailLoadOptions CreateLoadOptions(EmailLoadOptions? options, bool useFileBackedContent) {
        EmailLoadOptions copy = options?.Clone() ?? new EmailLoadOptions();
        copy.ContentStorage = useFileBackedContent
            ? EmailReadContentStorage.TemporaryFiles
            : EmailReadContentStorage.Memory;
        copy.SourceName = "message.eml";
        return copy;
    }

    /// <summary>Attempts to parse a retained protected MSG payload as a MimeKit entity.</summary>
    public static bool TryGetProtectedMimeEntity(EmailDocument document, out MimeEntity? entity) {
        if (document == null) throw new ArgumentNullException(nameof(document));
        entity = null;
        EmailAttachment? payload = document.Protection.PayloadAttachment;
        string? contentTypeValue = payload?.ContentType;
        if (payload == null || string.IsNullOrWhiteSpace(contentTypeValue)) return false;
        try {
            ContentType contentType = ContentType.Parse(contentTypeValue!);
            using Stream stream = payload.OpenContentStream();
            if (contentType.IsMimeType("multipart", "*") && string.IsNullOrEmpty(contentType.Boundary)) {
                // Outlook names the type only. The boundary is in the headers at the start of the payload.
                entity = MimeEntity.Load(stream) as Multipart;
                return entity != null;
            }
            entity = MimeEntity.Load(contentType, stream);
            return true;
        } catch (ParseException) {
            return false;
        } catch (FormatException) {
            return false;
        } catch (IOException) {
            return false;
        }
    }
}
