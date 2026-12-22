using OfficeIMO.Email;

namespace Mailozaurr;

public sealed partial class MailFileMessage {
    /// <summary>Loads one EML, MSG, OFT, or TNEF file with the default Mailozaurr projection.</summary>
    public static MailFileMessage Load(string filePath, MailFileReaderOptions? options = null) =>
        GetMessageOrThrow(MailFileReader.Read(filePath, options));

    /// <summary>Loads one EML, MSG, OFT, or TNEF file from a file descriptor.</summary>
    public static MailFileMessage Load(FileInfo fileInfo, MailFileReaderOptions? options = null) =>
        GetMessageOrThrow(MailFileReader.Read(fileInfo, options));

    /// <summary>Asynchronously loads one EML, MSG, OFT, or TNEF file with the default Mailozaurr projection.</summary>
    public static async Task<MailFileMessage> LoadAsync(string filePath, MailFileReaderOptions? options = null,
        CancellationToken cancellationToken = default) {
        MailFileMessage message = await MailFileReader.ReadAsync(filePath, options, cancellationToken)
            .ConfigureAwait(false);
        return GetMessageOrThrow(message);
    }

    /// <summary>Asynchronously loads one EML, MSG, OFT, or TNEF file from a file descriptor.</summary>
    public static async Task<MailFileMessage> LoadAsync(FileInfo fileInfo, MailFileReaderOptions? options = null,
        CancellationToken cancellationToken = default) {
        MailFileMessage message = await MailFileReader.ReadAsync(fileInfo, options, cancellationToken)
            .ConfigureAwait(false);
        return GetMessageOrThrow(message);
    }

    /// <summary>Saves the message as EML, MSG, OFT, TNEF, or EMLX, inferred from the destination filename unless the options set a format.</summary>
    /// <remarks>An existing file is replaced unless the options set another <see cref="OfficeIMO.OfficeFileConflictPolicy"/>.</remarks>
    public EmailSaveReport Save(string filePath, EmailSaveOptions? options = null) =>
        MailFileDocumentIO.Save(OfficeDocument, filePath, options);

    /// <summary>Saves the message in the explicitly selected artifact format.</summary>
    public EmailSaveReport Save(string filePath, EmailFileFormat format, EmailSaveOptions? options = null) =>
        MailFileDocumentIO.Save(OfficeDocument, filePath, options, format);

    /// <summary>Asynchronously saves the message, inferring the format from the destination filename.</summary>
    public Task<EmailSaveReport> SaveAsync(string filePath, EmailSaveOptions? options = null,
        CancellationToken cancellationToken = default) =>
        MailFileDocumentIO.SaveAsync(OfficeDocument, filePath, options, null, cancellationToken);

    /// <summary>Asynchronously saves the message in the explicitly selected artifact format.</summary>
    public Task<EmailSaveReport> SaveAsync(string filePath, EmailFileFormat format,
        EmailSaveOptions? options = null, CancellationToken cancellationToken = default) =>
        MailFileDocumentIO.SaveAsync(OfficeDocument, filePath, options, format, cancellationToken);

    private static MailFileMessage GetMessageOrThrow(MailFileMessage message) {
        try {
            MailFileDiagnostics.ThrowIfErrors(message.Diagnostics, "The mail file could not be loaded");
            return message;
        } catch {
            message.Dispose();
            throw;
        }
    }
}
