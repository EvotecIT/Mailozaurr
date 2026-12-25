using MimeKit;
using OfficeIMO.Email;
using System.Management.Automation;

namespace Mailozaurr.PowerShell;

/// <summary>Turns pipeline input into a complete message that is sent as it is.</summary>
internal static class PowerShellPreparedMessage {
    private static readonly HashSet<string> MessageTypeNames = new(StringComparer.Ordinal) {
        "OfficeIMO.Email.EmailDocument", "OfficeIMO.Email.EmailCompositionResult", "MimeKit.MimeMessage", "Mailozaurr.MailFileMessage"
    };

    /// <summary>Whether the input is a complete message, not a description of a new one.</summary>
    internal static bool IsCompleteMessage(object? content) => Unwrap(content) is { } input && (
        input is PreparedMessage or FileInfo or string or ImapMessageInfo or ImapEmailMessage or Pop3MessageInfo or Pop3EmailMessage or GraphEmailMessage ||
        MessageTypeNames.Contains(input.GetType().FullName ?? string.Empty) ||
        input is MimeMessage);

    internal static PreparedMessage Resolve(SessionState sessionState, object content) {
        object input = Unwrap(content)!;
        switch (input) {
            case PreparedMessage prepared:
                return prepared;
            case EmailDocument document:
                return PreparedMailFile.FromEmailDocument(document);
            case EmailCompositionResult composed:
                return PreparedMailFile.FromEmailDocument(composed.Document);
            case MailFileMessage file:
                return PreparedMailFile.FromMailFile(file);
            case FileInfo file:
                return PreparedMailFile.Load(file.FullName);
            case string path:
                return PreparedMailFile.Load(PowerShellFileSystemPath.Resolve(sessionState, path));
        }
        if (PowerShellMimeMessageResolver.Resolve(input) is { } message) return PreparedMessage.FromMimeMessage(message);
        // The type matches by name only, so it comes from another copy of the library and can't be read here.
        throw new MessageContentException(
            $"The '{input.GetType().FullName}' object was created by a copy of its library that another module loaded. Save the message as an .eml file and pass the path.");
    }

    private static object? Unwrap(object? content) => content is PSObject wrapped ? wrapped.BaseObject : content;

    internal static MailboxAddress[] ToMailboxes(object[]? addresses) => (addresses ?? Array.Empty<object>()).Where(address => address != null).SelectMany(address => {
        MailboxAddress[] mailboxes = ClientSmtp.ConvertToMailboxAddress(AttachmentInputConverter.UnwrapPowerShellObject(address)).ToArray();
        return mailboxes.Length > 0 ? mailboxes : throw new PSArgumentException("An address needs an email address, or a hashtable with Name and Email.");
    }).ToArray();
}
