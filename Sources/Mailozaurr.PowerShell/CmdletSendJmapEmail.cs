using MimeKit;

namespace Mailozaurr.PowerShell;

/// <summary>Sends an email through a JMAP profile.</summary>
/// <remarks>
/// <para>The server has to advertise JMAP submission. Run Test-MailProfile with -Connection -Scope Send to check it.</para>
/// <para>Recipients refused on an accepted message are listed in RejectedRecipients and written as a warning.
/// The error id delivery_unconfirmed means the message may have been sent, so confirm the delivery before trying again.
/// The error's TargetObject has the ProviderMessageId of the created message. A copy that is missing from Sent, or still marked as a draft, doesn't prove it wasn't sent.</para>
/// </remarks>
/// <example>
///   <summary>Send a message with an attachment</summary>
///   <code>Send-JMAPEmail -ProfileId 'jmap-work' -To 'ops@example.com' -Subject 'Report' -Text 'Attached.' -Attachment '.\report.pdf'</code>
/// </example>
/// <example>
///   <summary>Send a message file as it is</summary>
///   <code>Send-JMAPEmail -ProfileId 'jmap-work' -Message '.\approved.eml'</code>
/// </example>
[Cmdlet(VerbsCommunications.Send, "JMAPEmail", SupportsShouldProcess = true)]
[OutputType(typeof(SendResult))]
public sealed class CmdletSendJmapEmail : MailApplicationCmdletBase {
    /// <summary>JMAP profile identifier.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    [Alias("Id")]
    public string? ProfileId { get; set; }

    /// <summary>
    /// <para>Complete message to send as it is: an EML, MSG, OFT or TNEF file path, the output of Import-MailFile, an OfficeIMO EmailDocument or composed reply, or a MimeKit MimeMessage.</para>
    /// <para>From, To, Cc, Bcc, ReplyTo, Subject and Headers override it, and -To replaces every recipient of the message. On a signed or encrypted message only the recipients can be overridden.</para>
    /// </summary>
    [Parameter(ValueFromPipeline = true)]
    public object? Message { get; set; }

    /// <summary>Recipients, as an address or "Name &lt;address&gt;".</summary>
    [Parameter]
    public string[] To { get; set; } = Array.Empty<string>();

    /// <summary>Carbon-copy recipients.</summary>
    [Parameter]
    public string[] Cc { get; set; } = Array.Empty<string>();

    /// <summary>Blind-copy recipients.</summary>
    [Parameter]
    public string[] Bcc { get; set; } = Array.Empty<string>();

    /// <summary>Sender. The default is the profile's sender or the identity's address.</summary>
    [Parameter]
    public string? From { get; set; }

    /// <summary>Reply addresses.</summary>
    [Parameter]
    public string[] ReplyTo { get; set; } = Array.Empty<string>();

    /// <summary>Subject.</summary>
    [Parameter]
    public string? Subject { get; set; }

    /// <summary>Plain-text body.</summary>
    [Parameter]
    public string? Text { get; set; }

    /// <summary>HTML body.</summary>
    [Parameter]
    [Alias("Body")]
    public string? HTML { get; set; }

    /// <summary>Files to attach. Wildcards are supported.</summary>
    [Parameter]
    [Alias("Attachments")]
    public string[] Attachment { get; set; } = Array.Empty<string>();

    /// <summary>Additional headers.</summary>
    [Parameter]
    public IDictionary? Headers { get; set; }

    /// <summary>Sending identity from Get-JMAPIdentity. The default is the profile's jmapIdentityId, then the identity that matches the sender.</summary>
    [Parameter]
    public string? IdentityId { get; set; }

    /// <inheritdoc />
    protected override async Task ProcessRecordAsync() {
        PreparedMessage? prepared;
        try {
            prepared = ResolvePreparedMessage();
        } catch (MessageContentException exception) {
            // One message of several in the pipeline. Nothing was sent for it.
            WriteError(new ErrorRecord(exception, "MessageNotSent", ErrorCategory.InvalidData, Message));
            return;
        }

        // Paths need the pipeline thread, so resolve them before anything is awaited.
        var files = new List<string>();
        foreach (string pattern in Attachment) {
            string[] matches = PowerShellFileSystemPath.ResolveInputFiles(this, new[] { pattern });
            // The missing file is reported already, and the message would be incomplete without it.
            if (matches.Length == 0) return;
            files.AddRange(matches);
        }

        string profileId = ProfileId!.Trim();
        MailProfile? profile = await Application.ProfileStore.GetByIdAsync(profileId, CancelToken).ConfigureAwait(false);
        if (profile == null) {
            WriteProfileNotFound(profileId);
            return;
        }
        if (profile.Kind != MailProfileKind.Jmap) {
            throw new PSNotSupportedException($"Profile '{profileId}' is not a JMAP profile.");
        }

        var request = new SendMessageRequest { ProfileId = profileId, PreparedMessage = prepared, IdentityId = IdentityId };
        if (prepared == null) request.Message = CreateDraft(profileId, files);
        string recipients = prepared == null
            ? string.Join(", ", To.Concat(Cc).Concat(Bcc))
            : string.Join(", ", prepared.Recipients.Select(recipient => recipient.Address));
        if (!ShouldProcess(recipients, $"Send email with profile '{profileId}'")) return;
        SendResult result;
        try {
            result = await Application.Send.SendAsync(request, CancelToken).ConfigureAwait(false);
        } catch (MessageContentException exception) {
            WriteError(new ErrorRecord(exception, "MessageNotSent", ErrorCategory.InvalidData, Message));
            return;
        }
        // First, so that -WarningAction Stop can't hide that the message was sent.
        WriteOperationResult(result, result);
        if (result.Succeeded && result.RejectedRecipients.Count > 0) {
            WriteWarning($"Rejected recipients: {string.Join(", ", result.RejectedRecipients)}");
        }
        foreach (string warning in result.PostSendErrors.Concat(result.Warnings)) WriteWarning(warning);
    }

    private PreparedMessage? ResolvePreparedMessage() {
        if (!IsBound(nameof(Message))) return null;
        if (IsBound(nameof(Text)) || IsBound(nameof(HTML)) || IsBound(nameof(Attachment))) {
            throw new PSArgumentException("-Text, -HTML and -Attachment can't be used with a complete message, which is sent as it is. Change the message first.");
        }
        if (!PowerShellPreparedMessage.IsCompleteMessage(Message)) {
            throw new MessageContentException("-Message needs a complete message: a message file path, a loaded mail file, an EmailDocument or a MimeMessage.");
        }
        MimeKit.MailboxAddress[]? Addresses(string name, string[] values) => IsBound(name) ? PowerShellPreparedMessage.ToMailboxes(values) : null;
        return PowerShellPreparedMessage.Resolve(SessionState, Message!).WithOverrides(new PreparedMessageOverrides {
            From = string.IsNullOrWhiteSpace(From) ? null : PowerShellPreparedMessage.ToMailboxes(new object[] { From! }).Single(),
            To = Addresses(nameof(To), To),
            Cc = Addresses(nameof(Cc), Cc),
            Bcc = Addresses(nameof(Bcc), Bcc),
            ReplyTo = Addresses(nameof(ReplyTo), ReplyTo),
            Subject = IsBound(nameof(Subject)) ? Subject ?? string.Empty : null,
            Headers = Headers?.Cast<DictionaryEntry>().ToDictionary(header => header.Key.ToString()!, header => header.Value?.ToString() ?? string.Empty)
        });
    }

    private bool IsBound(string parameterName) => MyInvocation.BoundParameters.ContainsKey(parameterName);

    private DraftMessage CreateDraft(string profileId, IEnumerable<string> files) {
        var message = new DraftMessage {
            ProfileId = profileId,
            From = string.IsNullOrWhiteSpace(From) ? null : ToRecipient(From!),
            To = To.Select(ToRecipient).ToList(),
            Cc = Cc.Select(ToRecipient).ToList(),
            Bcc = Bcc.Select(ToRecipient).ToList(),
            ReplyTo = ReplyTo.Select(ToRecipient).ToList(),
            Subject = Subject,
            TextBody = Text,
            HtmlBody = HTML,
            Attachments = files.Select(path => new DraftAttachment { Path = path }).ToList()
        };
        if (Headers != null) {
            foreach (DictionaryEntry header in Headers) message.Headers[header.Key.ToString()!] = header.Value?.ToString() ?? string.Empty;
        }
        return message;
    }

    private static MessageRecipient ToRecipient(string value) {
        MailboxAddress address = MailboxAddress.Parse(value);
        return new MessageRecipient { Name = address.Name, Address = address.Address };
    }
}
