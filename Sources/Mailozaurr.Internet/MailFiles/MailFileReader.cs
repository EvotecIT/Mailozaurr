using OfficeIMO.Email;

namespace Mailozaurr;

/// <summary>Reads EML, MSG, OFT, and TNEF files into compatibility fields and their rich owner models.</summary>
public static class MailFileReader {
    /// <summary>Reads a mail file from a path.</summary>
    public static MailFileMessage Read(string path, MailFileReaderOptions? options = null) {
        if (string.IsNullOrWhiteSpace(path)) {
            throw new ArgumentException("Value cannot be null or whitespace.", nameof(path));
        }
        return Read(new FileInfo(path), options);
    }

    /// <summary>Reads a mail file from a file descriptor.</summary>
    public static MailFileMessage Read(FileInfo fileInfo, MailFileReaderOptions? options = null) {
        ValidateFile(fileInfo);
        options ??= new MailFileReaderOptions();
        MailFileFormat format = ResolveFormat(fileInfo);
        EmailLoadOptions officeOptions = ResolveOfficeOptions(options);
        MailFileDocumentLoad load;
        try {
            load = MailFileDocumentIO.Load(fileInfo.FullName, officeOptions);
        } catch (MailFileLoadException exception) {
            throw CreateLoadFailure(exception, format, fileInfo.FullName);
        }
        return Complete(fileInfo.FullName, format, load, options, officeOptions);
    }

    /// <summary>Asynchronously reads a mail file from a path.</summary>
    public static Task<MailFileMessage> ReadAsync(string path, MailFileReaderOptions? options = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(path)) {
            throw new ArgumentException("Value cannot be null or whitespace.", nameof(path));
        }
        return ReadAsync(new FileInfo(path), options, cancellationToken);
    }

    /// <summary>Asynchronously reads a mail file from a file descriptor.</summary>
    public static async Task<MailFileMessage> ReadAsync(FileInfo fileInfo, MailFileReaderOptions? options = null,
        CancellationToken cancellationToken = default) {
        ValidateFile(fileInfo);
        options ??= new MailFileReaderOptions();
        MailFileFormat format = ResolveFormat(fileInfo);
        EmailLoadOptions officeOptions = ResolveOfficeOptions(options);
        MailFileDocumentLoad load;
        try {
            load = await MailFileDocumentIO.LoadAsync(fileInfo.FullName, officeOptions, cancellationToken)
                .ConfigureAwait(false);
        } catch (MailFileLoadException exception) {
            throw CreateLoadFailure(exception, format, fileInfo.FullName);
        }
        return Complete(fileInfo.FullName, format, load, options, officeOptions);
    }

    /// <summary>Attempts to read a mail file and returns an error message on failure.</summary>
    public static bool TryRead(string path, out MailFileMessage? message, out string? error,
        MailFileReaderOptions? options = null) {
        message = null;
        error = null;
        if (string.IsNullOrWhiteSpace(path)) {
            error = "File path is empty.";
            return false;
        }
        if (!File.Exists(path)) {
            error = $"File {path} doesn't exist.";
            return false;
        }
        try {
            MailFileMessage candidate = Read(path, options);
            if (MailFileDiagnostics.TryGetError(
                candidate.Diagnostics,
                "The mail file could not be read",
                out error)) {
                candidate.Dispose();
                return false;
            }
            message = candidate;
            return true;
        } catch (NotSupportedException) {
            error = $"File {path} is not a supported EML, MSG, OFT, or TNEF file.";
            return false;
        } catch (Exception ex) {
            error = $"File {path} is not a supported mail file or another error occurred. Error: {ex.Message}";
            return false;
        }
    }

    private static MailFileMessage Complete(string path, MailFileFormat format, MailFileDocumentLoad load,
        MailFileReaderOptions options, EmailLoadOptions officeOptions) {
        try {
            EnsureExpectedFormat(load.Document.Format, format, path);
            MailFileSignatureInfo signature = options.VerifySignature
                ? MailFileSignatureProjection.Evaluate(load.Document, ResolveSecurityProvider(options), officeOptions)
                : default;
            return new MailFileMessage(path, format, load, signature, options);
        } catch {
            load.Document.Dispose();
            throw;
        }
    }

    // A file whose content belongs to another format is reported as a mismatch before any other read error.
    private static Exception CreateLoadFailure(MailFileLoadException exception, MailFileFormat format, string path) {
        try {
            EnsureExpectedFormat(exception.Report.Format, format, path);
        } catch (FormatException mismatch) {
            return mismatch;
        }
        return exception.ToInvalidData("The mail file could not be read");
    }

    private static OfficeIMO.Security.IOfficeSecurityProvider ResolveSecurityProvider(
        MailFileReaderOptions options) => options.SecurityProvider ?? throw new InvalidOperationException(
        "Mail-file signature verification requires an explicit IOfficeSecurityProvider.");

    private static EmailLoadOptions ResolveOfficeOptions(MailFileReaderOptions options) =>
        options.OfficeReaderOptions ?? new EmailLoadOptions {
            IncludeAttachmentContent = options.IncludeAttachments && options.IncludeAttachmentContent
        };

    private static void ValidateFile(FileInfo fileInfo) {
        if (fileInfo == null) throw new ArgumentNullException(nameof(fileInfo));
        if (!File.Exists(fileInfo.FullName)) throw new FileNotFoundException("Mail file not found.", fileInfo.FullName);
    }

    private static MailFileFormat ResolveFormat(FileInfo fileInfo) {
        if (fileInfo.Extension.Equals(".msg", StringComparison.OrdinalIgnoreCase)) return MailFileFormat.Msg;
        if (fileInfo.Extension.Equals(".oft", StringComparison.OrdinalIgnoreCase)) return MailFileFormat.OutlookTemplate;
        if (fileInfo.Extension.Equals(".eml", StringComparison.OrdinalIgnoreCase)) return MailFileFormat.Eml;
        if (fileInfo.Extension.Equals(".tnef", StringComparison.OrdinalIgnoreCase) ||
            fileInfo.Extension.Equals(".dat", StringComparison.OrdinalIgnoreCase)) return MailFileFormat.Tnef;
        throw new NotSupportedException($"Unsupported mail file extension '{fileInfo.Extension}'.");
    }

    private static void EnsureExpectedFormat(EmailFileFormat actual, MailFileFormat format, string path) {
        bool valid = format switch {
            MailFileFormat.Msg => actual == EmailFileFormat.OutlookMsg,
            MailFileFormat.Eml => actual == EmailFileFormat.Eml,
            MailFileFormat.OutlookTemplate => actual == EmailFileFormat.OutlookTemplate,
            MailFileFormat.Tnef => actual == EmailFileFormat.Tnef,
            _ => false
        };
        if (!valid) throw new FormatException($"File '{path}' content does not match its {format} extension.");
    }
}
