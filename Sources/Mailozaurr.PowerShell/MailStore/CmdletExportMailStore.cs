using OfficeIMO;
using OfficeIMO.Email;
using OfficeIMO.Email.Store;

namespace Mailozaurr.PowerShell;

/// <summary>
/// <para type="synopsis">Exports selected items from a PST, OST, OLM, Mbox, EMLX, or mailbox directory.</para>
/// <para type="description">Delegates to OfficeIMO.Email for EML, MSG, OFT, TNEF, Mbox, Maildir, or EMLX output. The source store remains read-only and the native preservation report is returned.</para>
/// <para type="description">Unsupported source metadata blocks export unless AllowLoss is specified: directory formats skip the affected messages, and Mbox writes no file. The preservation report retains conversion diagnostics.</para>
/// </summary>
/// <example>
///   <summary>Export an OST to EML files</summary>
///   <code>Export-MailStore -InputObject $data -OutputPath './export' -Format Eml</code>
/// </example>
/// <example>
///   <summary>Export a portable mailbox while accepting metadata loss</summary>
///   <code>Export-MailStore -InputObject $data -OutputPath './portable.mbox' -Format Mbox -AllowLoss</code>
///   <para>The returned preservation report includes warnings for source metadata that the destination cannot represent.</para>
/// </example>
/// <example>
///   <summary>Export one folder hierarchy to Mbox</summary>
///   <code>Export-MailStore -InputObject $data -OutputPath './archive.mbox' -Format Mbox -FolderId $folder.Id -IncludeDescendants</code>
/// </example>
[Cmdlet(VerbsData.Export, "MailStore", SupportsShouldProcess = true)]
[OutputType(typeof(EmailStoreExportReport))]
public sealed class CmdletExportMailStore : MailStoreCmdletBase {
    /// <summary>An Import-MailData result containing a store, or a native EmailStore.</summary>
    [Parameter(Mandatory = true)]
    [Alias("Store")]
    [ValidateNotNull]
    public object? InputObject { get; set; }

    /// <summary>Destination file or directory.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    [Alias("Path", "DestinationPath")]
    [ValidateNotNullOrEmpty]
    public string? OutputPath { get; set; }

    /// <summary>Output format: Eml, Msg, Oft, Tnef, Mbox, Maildir, or Emlx.</summary>
    [Parameter(Mandatory = true, Position = 1)]
    [ValidateSet("Eml", "Msg", "Oft", "Tnef", "Mbox", "Maildir", "Emlx")]
    public string Format { get; set; } = "Eml";

    /// <summary>Optional stable source folder identifier.</summary>
    [Parameter]
    public string? FolderId { get; set; }

    /// <summary>Includes descendants of FolderId.</summary>
    [Parameter]
    public SwitchParameter IncludeDescendants { get; set; }

    /// <summary>Includes folder-associated information items.</summary>
    [Parameter]
    public SwitchParameter IncludeAssociatedItems { get; set; }

    /// <summary>Includes recoverable items absent from normal folder tables.</summary>
    [Parameter]
    public SwitchParameter IncludeOrphanedItems { get; set; }

    /// <summary>Flattens folder hierarchy for directory-based output.</summary>
    [Parameter]
    public SwitchParameter Flatten { get; set; }

    /// <summary>Suppresses preservation-manifest output for directory-based exports.</summary>
    [Parameter]
    public SwitchParameter NoManifest { get; set; }

    /// <summary>Stops after the first item read or write failure.</summary>
    [Parameter]
    public SwitchParameter StopOnError { get; set; }

    /// <summary>Allows existing destination artifacts to be replaced.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <summary>Allows unsupported source metadata to be omitted from exported messages.</summary>
    [Parameter]
    public SwitchParameter AllowLoss { get; set; }

    /// <summary>Maximum source items attempted.</summary>
    [Parameter]
    [ValidateRange(1, int.MaxValue)]
    public int MaxItems { get; set; } = 100_000;

    /// <summary>Executes the selected OfficeIMO.Email export workflow.</summary>
    protected override Task ProcessRecordAsync() {
        string? outputPath = OutputPath;
        if (string.IsNullOrWhiteSpace(outputPath)) return Task.CompletedTask;
        try {
            EmailStore store = GetStore(InputObject);
            string destination = GetUnresolvedProviderPathFromPSPath(outputPath);
            if (!ShouldProcess(destination, $"Export mail store as {Format}")) return Task.CompletedTask;

            var scope = new EmailStoreScope {
                FolderId = ParseFolderId(FolderId),
                IncludeDescendants = IncludeDescendants.IsPresent,
                IncludeAssociatedItems = IncludeAssociatedItems.IsPresent,
                IncludeOrphanedItems = IncludeOrphanedItems.IsPresent
            };
            OfficeFileConflictPolicy fileConflict = Force.IsPresent
                ? OfficeFileConflictPolicy.Replace
                : OfficeFileConflictPolicy.Fail;
            OfficeLossPolicy lossPolicy = AllowLoss.IsPresent ? OfficeLossPolicy.Report : OfficeLossPolicy.Fail;
            // Nearly every received message has a DKIM signature. One that no longer matches is removed with a warning, also without -AllowLoss.
            const OfficeSignatureMutationPolicy signaturePolicy = OfficeSignatureMutationPolicy.RemoveInvalidatedSignatures;
            EmailStoreExportReport report;
            try {
                if (Format.Equals("Mbox", StringComparison.OrdinalIgnoreCase)) {
                    report = store.SaveAsMbox(destination, new EmailStoreMboxExportOptions {
                        Scope = scope,
                        MaxItems = MaxItems,
                        ContinueOnError = !StopOnError.IsPresent,
                        FileConflict = fileConflict,
                        LossPolicy = lossPolicy,
                        MessageOptions = { SignatureMutationPolicy = signaturePolicy }
                    }, CancelToken);
                } else if (Format.Equals("Maildir", StringComparison.OrdinalIgnoreCase) ||
                           Format.Equals("Emlx", StringComparison.OrdinalIgnoreCase)) {
                    report = store.SaveAsMailDirectory(destination, new EmailStoreMailDirectoryExportOptions {
                        Format = Format.Equals("Maildir", StringComparison.OrdinalIgnoreCase)
                            ? EmailStoreMailDirectoryFormat.Maildir
                            : EmailStoreMailDirectoryFormat.Emlx,
                        Scope = scope,
                        MaxItems = MaxItems,
                        PreserveFolderHierarchy = !Flatten.IsPresent,
                        WriteManifest = !NoManifest.IsPresent,
                        ContinueOnError = !StopOnError.IsPresent,
                        FileConflict = fileConflict,
                        LossPolicy = lossPolicy,
                        MessageOptions = { SignatureMutationPolicy = signaturePolicy }
                    }, CancelToken);
                } else {
                    bool isEml = Format.Equals("Eml", StringComparison.OrdinalIgnoreCase);
                    report = store.SaveAsMessages(destination, new EmailStoreExportOptions {
                        Format = Format.ToUpperInvariant() switch {
                            "EML" => EmailFileFormat.Eml,
                            "MSG" => EmailFileFormat.OutlookMsg,
                            "OFT" => EmailFileFormat.OutlookTemplate,
                            "TNEF" => EmailFileFormat.Tnef,
                            _ => throw new PSArgumentException($"Unsupported mail-store export format '{Format}'.")
                        },
                        Scope = scope,
                        MaxItems = MaxItems,
                        PreserveFolderHierarchy = !Flatten.IsPresent,
                        WriteManifest = !NoManifest.IsPresent,
                        ContinueOnError = !StopOnError.IsPresent,
                        FileConflict = fileConflict,
                        LossPolicy = lossPolicy,
                        // An Outlook file keeps the received header, so nothing is removed there.
                        MessageOptions = { SignatureMutationPolicy = isEml ? signaturePolicy : null }
                    }, CancelToken);
                }
            } catch (OfficeConversionException exception) when (exception.Report is EmailStoreExportReport refused) {
                // A refused loss still has a report that says which items were written and why others were not.
                report = refused;
            }
            WriteObject(report);
            WriteEmailDiagnostics(report.NativeDiagnostics, destination);
        } catch (OperationCanceledException) when (CancelToken.IsCancellationRequested) {
            throw;
        } catch (Exception exception) {
            WriteError(new ErrorRecord(exception, "MailStoreExportFailed", ErrorCategory.WriteError, outputPath));
        }
        return Task.CompletedTask;
    }
}
