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
[Cmdlet(VerbsCommunications.Send, "JMAPEmail", SupportsShouldProcess = true)]
[OutputType(typeof(SendResult))]
public sealed class CmdletSendJmapEmail : MailApplicationCmdletBase {
    /// <summary>JMAP profile identifier.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    [Alias("Id")]
    public string? ProfileId { get; set; }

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

        if (!ShouldProcess(string.Join(", ", To.Concat(Cc).Concat(Bcc)), $"Send email with profile '{profileId}'")) return;
        SendResult result = await Application.Send.SendAsync(
            new SendMessageRequest { ProfileId = profileId, Message = message, IdentityId = IdentityId }, CancelToken).ConfigureAwait(false);
        if (result.Succeeded && result.RejectedRecipients.Count > 0) {
            WriteWarning($"Rejected recipients: {string.Join(", ", result.RejectedRecipients)}");
        }
        foreach (string error in result.PostSendErrors) WriteWarning(error);
        WriteOperationResult(result, result);
    }

    private static MessageRecipient ToRecipient(string value) {
        MailboxAddress address = MailboxAddress.Parse(value);
        return new MessageRecipient { Name = address.Name, Address = address.Address };
    }
}
