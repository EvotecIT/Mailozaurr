using OfficeIMO;
using OfficeIMO.Email;
using OfficeIMO.Email.AddressBook;
using OfficeIMO.Email.Data;
using OfficeIMO.Email.Store;

namespace Mailozaurr.PowerShell;

/// <summary>Shared PowerShell-only adaptation for OfficeIMO.Email store workflows.</summary>
public abstract class MailStoreCmdletBase : AsyncPSCmdlet {
    /// <summary>Resolves either a unified email-data result or a native open store.</summary>
    protected static EmailStore GetStore(object? inputObject) {
        object? value = inputObject is PSObject psObject ? psObject.BaseObject : inputObject;
        return value switch {
            EmailStore store => store,
            EmailDataArtifact { Store: not null } result => result.Store,
            EmailDataArtifact result => throw new PSArgumentException(
                $"The imported artifact is '{result.Kind}', not a mailbox store."),
            null => throw new PSArgumentNullException(nameof(inputObject)),
            _ => throw new PSArgumentException(
                "InputObject must be an EmailDataArtifact containing a store or an EmailStore.")
        };
    }

    /// <summary>Resolves an imported email or its native document.</summary>
    protected static EmailDocument GetEmailDocument(object? inputObject) {
        object? value = inputObject is PSObject psObject ? psObject.BaseObject : inputObject;
        return value switch {
            EmailDocument document => document,
            EmailDataArtifact { Email: not null } result => result.Email,
            EmailDataArtifact result => throw new PSArgumentException(
                $"The imported artifact is '{result.Kind}', not an email document."),
            null => throw new PSArgumentNullException(nameof(inputObject)),
            _ => throw new PSArgumentException(
                "InputObject must be an EmailDocument or an Import-MailData result containing one.")
        };
    }

    /// <summary>Resolves an imported Offline Address Book or its native open address book.</summary>
    protected static OfflineAddressBook GetAddressBook(object? inputObject) {
        object? value = inputObject is PSObject psObject ? psObject.BaseObject : inputObject;
        return value switch {
            OfflineAddressBook addressBook => addressBook,
            EmailDataArtifact { AddressBook: not null } result => result.AddressBook!,
            EmailDataArtifact result => throw new PSArgumentException(
                $"The imported artifact is '{result.Kind}', not an Offline Address Book."),
            null => throw new PSArgumentNullException(nameof(inputObject)),
            _ => throw new PSArgumentException(
                "InputObject must be an OfflineAddressBook or an Import-MailData result containing one.")
        };
    }

    /// <summary>Reads an optional folder identifier. A blank value selects every folder.</summary>
    protected static EmailStoreFolderId? ParseFolderId(string? folderId) =>
        EmailStoreFolderId.TryParse(folderId, out EmailStoreFolderId id) ? id : null;

    /// <summary>Writes native OfficeIMO diagnostics without replacing the structured report.</summary>
    protected void WriteEmailDiagnostics(IEnumerable<EmailDiagnostic> diagnostics, object? target) {
        foreach (EmailDiagnostic diagnostic in diagnostics) {
            string message = $"{diagnostic.Code}: {diagnostic.Message}";
            if (diagnostic.Severity == OfficeDiagnosticSeverity.Error) {
                WriteError(new ErrorRecord(
                    new InvalidDataException(message),
                    diagnostic.Code,
                    ErrorCategory.InvalidData,
                    target));
            } else if (diagnostic.Severity == OfficeDiagnosticSeverity.Warning) {
                WriteWarning(message);
            } else {
                WriteVerbose(message);
            }
        }
    }
}
