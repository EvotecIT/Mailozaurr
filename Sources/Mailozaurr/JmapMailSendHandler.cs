
namespace Mailozaurr;

/// <summary>Sends normalized messages through JMAP EmailSubmission.</summary>
public sealed class JmapMailSendHandler : IMailSendHandler {
    private readonly IJmapSessionFactory _sessionFactory;

    /// <summary>Creates a JMAP send handler.</summary>
    public JmapMailSendHandler(IJmapSessionFactory sessionFactory) {
        _sessionFactory = sessionFactory ?? throw new ArgumentNullException(nameof(sessionFactory));
    }

    /// <inheritdoc />
    public MailProfileKind Kind => MailProfileKind.Jmap;

    /// <inheritdoc />
    public async Task<SendResult> SendAsync(MailProfile profile, SendMessageRequest request, CancellationToken cancellationToken = default) {
        ProviderMailSendHandlerSupport.Validate(profile, request, Kind);
        if (request.QueueOnFailure) {
            throw new NotSupportedException("JMAP sends can't be queued after a failure.");
        }
        if (request.PreparedMessage != null) {
            var raw = CreateRawEmail(profile, request);
            using var rawSession = await _sessionFactory.ConnectAsync(profile, cancellationToken).ConfigureAwait(false);
            return ToResult(profile, await rawSession.Client.SendRawEmailAsync(raw, rawSession.AccountId, cancellationToken).ConfigureAwait(false));
        }
        var email = CreateEmail(profile, request);
        using var session = await _sessionFactory.ConnectAsync(profile, cancellationToken).ConfigureAwait(false);
        return ToResult(profile, await session.Client.SendEmailAsync(email, session.AccountId, cancellationToken).ConfigureAwait(false));
    }

    private static JmapRawEmail CreateRawEmail(MailProfile profile, SendMessageRequest request) {
        var prepared = ProviderMailSendHandlerSupport.ResolvePreparedMessage(profile, request);
        var message = prepared.CreateMessage();
        return new JmapRawEmail {
            IdentityId = ResolveIdentityId(profile, request),
            Sender = prepared.Sender!.GetAddress(idnEncode: true),
            Recipients = MimeTransport.GetRecipients(message),
            MessageId = message.MessageId,
            Content = MimeTransport.WriteWithoutBcc(message)
        };
    }

    private static string? ResolveIdentityId(MailProfile profile, SendMessageRequest request) =>
        string.IsNullOrWhiteSpace(request.IdentityId)
            ? ProviderMailSendHandlerSupport.GetSetting(profile, MailProfileSettingsKeys.JmapIdentityId)
            : request.IdentityId!.Trim();

    private static JmapOutgoingEmail CreateEmail(MailProfile profile, SendMessageRequest request) {
        var draft = request.Message;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Same header the MIME-based handlers write for a non-normal priority.
        if (draft.Priority != MessagePriority.Normal) headers["Priority"] = draft.Priority == MessagePriority.High ? "urgent" : "non-urgent";
        foreach (var header in draft.Headers) {
            if (!string.IsNullOrWhiteSpace(header.Key) && !string.IsNullOrWhiteSpace(header.Value)) headers[header.Key.Trim()] = header.Value.Trim();
        }
        return new JmapOutgoingEmail {
            IdentityId = ResolveIdentityId(profile, request),
            From = ResolveSender(profile, draft),
            To = Addresses(draft.To),
            Cc = Addresses(draft.Cc),
            Bcc = Addresses(draft.Bcc),
            ReplyTo = Addresses(draft.ReplyTo),
            Subject = draft.Subject,
            TextBody = draft.TextBody,
            HtmlBody = draft.HtmlBody,
            Headers = headers,
            Attachments = ProviderMailSendHandlerSupport.Attachments(draft).Select(attachment => new JmapOutgoingAttachment {
                FileName = attachment.FileName,
                ContentType = attachment.ContentType ?? MimeKit.MimeTypes.GetMimeType(attachment.FileName ?? string.Empty),
                IsInline = attachment.ContentDisposition?.Disposition == MimeKit.ContentDisposition.Inline,
                ContentId = attachment.ContentId,
                OpenContent = attachment.OpenContentStream
            }).ToList()
        };
    }

    // Without a configured sender, the identity supplies the address.
    private static JmapEmailAddress? ResolveSender(MailProfile profile, DraftMessage draft) =>
        string.IsNullOrWhiteSpace(draft.From?.Address) &&
        string.IsNullOrWhiteSpace(profile.DefaultSender) && string.IsNullOrWhiteSpace(profile.DefaultMailbox)
            ? null
            : ToAddress(ProviderMailSendHandlerSupport.ResolveSender(profile, draft));

    private static List<JmapEmailAddress> Addresses(IEnumerable<MessageRecipient> recipients) =>
        recipients.Where(recipient => !string.IsNullOrWhiteSpace(recipient.Address)).Select(ToAddress).ToList();

    private static JmapEmailAddress ToAddress(MessageRecipient recipient) => new() { Name = recipient.Name, Email = recipient.Address.Trim() };

    private static SendResult ToResult(MailProfile profile, JmapSendResult result) {
        var rejected = result.RejectedRecipients.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var accepted = result.Outcome == JmapSendOutcome.Submitted
            ? result.Recipients.Except(rejected, StringComparer.OrdinalIgnoreCase).ToList()
            : new List<string>();
        var succeeded = accepted.Count > 0;
        var unconfirmed = result.Outcome == JmapSendOutcome.Unconfirmed;
        return new SendResult {
            Succeeded = succeeded,
            ProfileId = profile.Id,
            ProfileKind = profile.Kind,
            Code = succeeded ? null
                : unconfirmed ? "delivery_unconfirmed"
                : result.Outcome == JmapSendOutcome.Submitted ? "jmap_recipients_rejected" : "jmap_rejected",
            Message = succeeded
                ? rejected.Count == 0
                    ? "Message submitted successfully."
                    : $"Message submitted, but {rejected.Count} of {result.Recipients.Count} recipients were rejected."
                : unconfirmed
                    ? $"The JMAP server didn't confirm the submission ({result.ErrorType}). The message may have been sent, so check before sending it again."
                    : result.Outcome == JmapSendOutcome.Submitted
                        ? "Every recipient was rejected."
                        : $"The JMAP server didn't submit the message ({result.ErrorType}).",
            ProviderMessageId = result.Outcome == JmapSendOutcome.Rejected ? null : result.EmailId,
            ProviderSubmissionId = result.SubmissionId,
            IsTransient = result.IsTransient,
            DeliveryUnknown = unconfirmed,
            DeliveryRejected = !succeeded && !unconfirmed,
            AcceptedRecipients = accepted,
            RejectedRecipients = rejected,
            PostSendErrors = result.FollowUpErrors
        };
    }
}
