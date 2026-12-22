using MimeKit;
using OfficeIMO.Email;

namespace Mailozaurr;

/// <summary>Result of projecting an OfficeIMO artifact document into a MimeKit message.</summary>
public sealed class MailFileMimeMessageConversionResult {
    internal MailFileMimeMessageConversionResult(MimeMessage? message, EmailSaveReport officeSaveReport) {
        Message = message;
        OfficeSaveReport = officeSaveReport ?? throw new ArgumentNullException(nameof(officeSaveReport));
    }

    /// <summary>Converted message, or null when OfficeIMO reported a blocking serialization error.</summary>
    public MimeMessage? Message { get; }

    /// <summary>OfficeIMO save report containing byte count, preservation state, and fidelity diagnostics.</summary>
    public EmailSaveReport OfficeSaveReport { get; }

    /// <summary>Structured OfficeIMO preservation and fidelity diagnostics.</summary>
    public IReadOnlyList<EmailDiagnostic> Diagnostics => OfficeSaveReport.NativeDiagnostics;

    /// <summary>True when conversion produced at least one error diagnostic.</summary>
    public bool HasErrors => OfficeSaveReport.HasErrors;

    /// <summary>True when OfficeIMO emitted the preserved source rather than regenerating MIME.</summary>
    public bool UsedPreservedSource => OfficeSaveReport.UsedPreservedSource;

    /// <summary>Number of MIME bytes handed to MimeKit.</summary>
    public long BytesWritten => OfficeSaveReport.BytesWritten;
}

/// <summary>Result of parsing a MimeKit message into an OfficeIMO artifact document.</summary>
/// <remarks>Dispose the result after using file-backed attachment content.</remarks>
public sealed class MailFileEmailDocumentConversionResult : IDisposable {
    private bool _disposed;

    internal MailFileEmailDocumentConversionResult(MailFileDocumentLoad load) {
        if (load == null) throw new ArgumentNullException(nameof(load));
        Document = load.Document;
        OfficeLoadReport = load.Report;
        UsesFileBackedContent = HasFileBackedContent(load.Document);
    }

    /// <summary>Converted OfficeIMO email document, which owns file-backed attachment content.</summary>
    public EmailDocument Document { get; }

    /// <summary>OfficeIMO load report containing diagnostics, byte count, and processing budget.</summary>
    public EmailLoadReport OfficeLoadReport { get; }

    /// <summary>Structured OfficeIMO parsing and preservation diagnostics.</summary>
    public IReadOnlyList<EmailDiagnostic> Diagnostics => OfficeLoadReport.NativeDiagnostics;

    /// <summary>True when parsing produced at least one error diagnostic.</summary>
    public bool HasErrors => OfficeLoadReport.HasErrors;

    /// <summary>Number of serialized MIME bytes consumed by OfficeIMO.</summary>
    public long BytesRead => OfficeLoadReport.BytesRead;

    /// <summary>Aggregate bounded-resource evidence from the OfficeIMO reader.</summary>
    public EmailProcessingBudgetSnapshot ProcessingBudget => OfficeLoadReport.ProcessingBudget;

    /// <summary>True when retained attachment content is backed by disposable temporary storage.</summary>
    public bool UsesFileBackedContent { get; }

    /// <summary>Releases file-backed attachment content owned by the OfficeIMO document.</summary>
    public void Dispose() {
        if (_disposed) return;
        Document.Dispose();
        _disposed = true;
    }

    private static bool HasFileBackedContent(EmailDocument document) =>
        document.Attachments.Any(attachment => attachment.ContentSource != null ||
            (attachment.EmbeddedDocument != null && HasFileBackedContent(attachment.EmbeddedDocument)));
}
