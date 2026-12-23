using OfficeIMO;
using OfficeIMO.Email;

namespace Mailozaurr;

/// <summary>Loads and saves OfficeIMO documents while keeping their native reports.</summary>
internal static class MailFileDocumentIO {
    internal static MailFileDocumentLoad Load(string path, EmailLoadOptions options) =>
        Load(options, effective => EmailDocument.Load(path, effective));

    internal static MailFileDocumentLoad Load(Stream stream, EmailLoadOptions options,
        CancellationToken cancellationToken) =>
        Load(options, effective => EmailDocument.Load(stream, effective, cancellationToken));

    internal static Task<MailFileDocumentLoad> LoadAsync(string path, EmailLoadOptions options,
        CancellationToken cancellationToken) =>
        LoadAsync(options, effective => EmailDocument.LoadAsync(path, effective, cancellationToken));

    internal static Task<MailFileDocumentLoad> LoadAsync(Stream stream, EmailLoadOptions options,
        CancellationToken cancellationToken) =>
        LoadAsync(options, effective => EmailDocument.LoadAsync(stream, effective, cancellationToken));

    /// <summary>Saves in one format. Refused saves throw <see cref="InvalidDataException"/> with the diagnostic code.</summary>
    internal static EmailSaveReport Save(EmailDocument document, string path, EmailSaveOptions? options,
        EmailFileFormat? format = null) {
        try {
            return document.Save(path, ForFormat(options, format));
        } catch (OfficeConversionException exception) {
            throw new InvalidDataException(exception.Message, exception);
        }
    }

    /// <inheritdoc cref="Save"/>
    internal static async Task<EmailSaveReport> SaveAsync(EmailDocument document, string path,
        EmailSaveOptions? options, EmailFileFormat? format, CancellationToken cancellationToken) {
        try {
            return await document.SaveAsync(path, ForFormat(options, format), cancellationToken).ConfigureAwait(false);
        } catch (OfficeConversionException exception) {
            throw new InvalidDataException(exception.Message, exception);
        }
    }

    /// <summary>Copies the caller's options with the requested format, or returns them when no format is requested.</summary>
    internal static EmailSaveOptions? ForFormat(EmailSaveOptions? options, EmailFileFormat? format) {
        if (!format.HasValue) return options;
        EmailSaveOptions copy = options?.Clone() ?? new EmailSaveOptions();
        copy.Format = format;
        return copy;
    }

    private static MailFileDocumentLoad Load(EmailLoadOptions options, Func<EmailLoadOptions, EmailDocument> load) {
        EmailLoadReport? report = null;
        EmailLoadOptions effective = Capture(options, value => report = value);
        try {
            return new MailFileDocumentLoad(load(effective), report!);
        } catch (IOException exception) when (report is { HasErrors: true }) {
            throw new MailFileLoadException(report, exception);
        }
    }

    private static async Task<MailFileDocumentLoad> LoadAsync(EmailLoadOptions options,
        Func<EmailLoadOptions, Task<EmailDocument>> load) {
        EmailLoadReport? report = null;
        EmailLoadOptions effective = Capture(options, value => report = value);
        try {
            EmailDocument document = await load(effective).ConfigureAwait(false);
            return new MailFileDocumentLoad(document, report!);
        } catch (IOException exception) when (report is { HasErrors: true }) {
            throw new MailFileLoadException(report, exception);
        }
    }

    // OfficeIMO delivers the report before it refuses a file, so a failed load keeps its diagnostics.
    private static EmailLoadOptions Capture(EmailLoadOptions options, Action<EmailLoadReport> capture) {
        Action<OfficeConversionReport>? callerReport = options.OnReport;
        EmailLoadOptions copy = options.Clone();
        copy.OnReport = report => {
            if (report is EmailLoadReport loadReport) capture(loadReport);
            callerReport?.Invoke(report);
        };
        return copy;
    }
}

/// <summary>One loaded document together with the report of the load.</summary>
internal sealed class MailFileDocumentLoad {
    internal MailFileDocumentLoad(EmailDocument document, EmailLoadReport report) {
        Document = document;
        Report = report;
    }

    internal EmailDocument Document { get; }

    internal EmailLoadReport Report { get; }
}

/// <summary>A file that OfficeIMO refused after reporting why.</summary>
internal sealed class MailFileLoadException : Exception {
    internal MailFileLoadException(EmailLoadReport report, Exception innerException)
        : base(innerException.Message, innerException) {
        Report = report;
    }

    internal EmailLoadReport Report { get; }

    internal InvalidDataException ToInvalidData(string context) =>
        MailFileDiagnostics.TryGetError(Report.NativeDiagnostics, context, out string? error)
            ? new InvalidDataException(error, InnerException)
            : new InvalidDataException(context + ".", InnerException);
}
