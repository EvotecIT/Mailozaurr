using System.Management.Automation;
using System.Threading;

namespace Mailozaurr.PowerShell;

public sealed partial class CmdletSendEmailMessage {
    // A complete message has its own body, and these can't be added without changing it.
    private static readonly string[] ComposeParameters = {
        nameof(HTML), nameof(Text), nameof(Attachment), nameof(InlineAttachment), nameof(Encoding), nameof(SeparateTo),
        nameof(DoNotSaveToSentItems), nameof(RequestReadReceipt), nameof(RequestDeliveryReceipt), nameof(ChunkSize),
        nameof(SignOrEncrypt), nameof(CertificatePath), nameof(CertificatePassword), nameof(CertificatePasswordAsSecureString),
        nameof(CertificateThumbprint), nameof(Certificate), nameof(PublicKeyPath), nameof(PrivateKeyPath), nameof(PrivateKeyPassword),
        nameof(PrivateKeyPasswordAsSecureString)
    };

    private PreparedMessage? _prepared;

    /// <summary>Returns the complete message given as content, or null when the content describes a new message.</summary>
    private PreparedMessage? ResolvePreparedMessage() {
        if (!PowerShellPreparedMessage.IsCompleteMessage(Content)) return null;

        string[] unsupported = ComposeParameters.Where(IsBound).Select(name => "-" + name).ToArray();
        if (unsupported.Length > 0) {
            throw new PSArgumentException(
                $"{string.Join(", ", unsupported)} can't be used with a complete message, which is sent as it is. Change the message first, or pass its content instead.");
        }
        // Left from an earlier message in the same pipeline.
        Subject = MyInvocation.BoundParameters.TryGetValue(nameof(Subject), out object? subject) ? subject as string : null;
        HTML = null;
        Text = null;
        Attachment = null;
        InlineAttachment = null;
        return PowerShellPreparedMessage.Resolve(SessionState, Content!);
    }

    private PreparedMessageOverrides CreateOverrides() => new() {
        From = IsBound(nameof(From)) ? PowerShellPreparedMessage.ToMailboxes(new[] { From! }).Single() : null,
        To = IsBound(nameof(To)) ? PowerShellPreparedMessage.ToMailboxes(To) : null,
        Cc = IsBound(nameof(Cc)) ? PowerShellPreparedMessage.ToMailboxes(Cc) : null,
        Bcc = IsBound(nameof(Bcc)) ? PowerShellPreparedMessage.ToMailboxes(Bcc) : null,
        ReplyTo = IsBound(nameof(ReplyTo)) ? PowerShellPreparedMessage.ToMailboxes(string.IsNullOrWhiteSpace(ReplyTo) ? null : new object[] { ReplyTo! }) : null,
        Subject = MyInvocation.BoundParameters.TryGetValue(nameof(Subject), out object? subject) ? subject as string ?? string.Empty : null,
        Priority = IsBound(nameof(Priority)) ? Priority : null,
        Headers = CloneExplicitHeaders()?.Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(header => header.Key.ToString()!, header => header.Value?.ToString() ?? string.Empty),
        ListUnsubscribe = _unsubscribe
    };

    private void ComposeMessage(Smtp smtp) {
        if (_prepared != null) smtp.UseMessage(_prepared);
        else smtp.CreateMessage(CancellationToken.None);
    }
}
