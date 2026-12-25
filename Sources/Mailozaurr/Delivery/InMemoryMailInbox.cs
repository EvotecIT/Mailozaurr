using MimeKit;

namespace Mailozaurr;

/// <summary>Captures outgoing mail in memory so applications can test their mail code without a server.</summary>
/// <remarks>
/// Use <see cref="CreateDeliveryEngine"/> for <see cref="MailDeliveryEngine"/> routes,
/// <see cref="MailApplicationBuilder.UseInMemoryInbox"/> for a composed application, or
/// <see cref="CreateSendHandler"/> for one provider. Messages are accepted unless a response is queued with
/// <see cref="Enqueue"/> or a recipient is listed with <see cref="RejectRecipient"/>. Instances are thread-safe.
/// </remarks>
public sealed class InMemoryMailInbox {
    private readonly object _sync = new();
    private readonly List<InMemoryMailSubmission> _submissions = new();
    private readonly Queue<InMemoryMailResponse> _responses = new();
    private readonly HashSet<string> _rejectedRecipients = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every submission in order, including rejected, throttled, timed-out and uncertain ones.</summary>
    public IReadOnlyList<InMemoryMailSubmission> Submissions {
        get { lock (_sync) return _submissions.ToArray(); }
    }

    /// <summary>Submissions that reached at least one recipient, including uncertain ones that were delivered.</summary>
    public IReadOnlyList<InMemoryMailSubmission> Messages {
        get { lock (_sync) return _submissions.Where(submission => submission.Delivered).ToArray(); }
    }

    /// <summary>Queues responses for the next submissions, one each. Later submissions are accepted again.</summary>
    public InMemoryMailInbox Enqueue(params InMemoryMailResponse[] responses) {
        if (responses == null || responses.Any(response => response == null)) throw new ArgumentNullException(nameof(responses));
        lock (_sync) {
            foreach (var response in responses) _responses.Enqueue(response);
        }
        return this;
    }

    /// <summary>Rejects every otherwise accepted submission addressed to this recipient, as an SMTP server does for an unknown mailbox.</summary>
    public InMemoryMailInbox RejectRecipient(string address) {
        if (string.IsNullOrWhiteSpace(address)) throw new ArgumentException("A recipient address is required.", nameof(address));
        lock (_sync) _rejectedRecipients.Add(address.Trim());
        return this;
    }

    /// <summary>Removes captured submissions, queued responses and rejected recipients.</summary>
    public void Clear() {
        lock (_sync) {
            _submissions.Clear();
            _responses.Clear();
            _rejectedRecipients.Clear();
        }
    }

    /// <summary>Creates a delivery engine whose routes, retries and failover run normally but submit to this inbox.</summary>
    /// <remarks>Configuration is validated as in production. Credential references are neither resolved nor checked.</remarks>
    public MailDeliveryEngine CreateDeliveryEngine(MailDeliveryConfiguration configuration) => new(this, configuration);

    /// <summary>Creates a send handler that submits messages for one provider kind to this inbox.</summary>
    /// <remarks>Failures are returned, never queued, even when <see cref="SendMessageRequest.QueueOnFailure"/> is set.</remarks>
    public IMailSendHandler CreateSendHandler(MailProfileKind kind) => new Handler(this, kind);

    internal SendResult Submit(MailProfile profile, MimeMessage message) {
        var recipients = message.GetRecipients(onlyUnique: true).Select(mailbox => mailbox.Address).ToArray();
        lock (_sync) {
            var response = _responses.Count > 0 ? _responses.Dequeue() : InMemoryMailResponse.Accept();
            if (response.Outcome == InMemoryMailOutcome.Accepted && recipients.Any(_rejectedRecipients.Contains)) {
                response = InMemoryMailResponse.RejectRecipients(recipients.Where(_rejectedRecipients.Contains).ToArray());
            }
            var rejected = recipients.Where(address => response.Recipients.Contains(address, StringComparer.OrdinalIgnoreCase)).ToArray();
            var accepted = response.Delivers
                ? recipients.Except(rejected, StringComparer.OrdinalIgnoreCase).ToArray()
                : Array.Empty<string>();
            var outcome = response.Outcome;
            // A partial rejection that leaves nobody to deliver to is a rejection of the whole message.
            if (outcome == InMemoryMailOutcome.Accepted && accepted.Length == 0) outcome = InMemoryMailOutcome.Rejected;
            _submissions.Add(new InMemoryMailSubmission(profile, message, outcome, recipients, accepted, rejected));

            bool uncertain = outcome == InMemoryMailOutcome.Uncertain;
            bool succeeded = outcome == InMemoryMailOutcome.Accepted;
            return new SendResult {
                Succeeded = succeeded,
                ProfileId = profile.Id,
                ProfileKind = profile.Kind,
                ProviderMessageId = succeeded || uncertain ? message.MessageId : null,
                Message = succeeded ? "Message captured by the in-memory inbox." : response.Message,
                IsTransient = outcome is InMemoryMailOutcome.Throttled or InMemoryMailOutcome.TimedOut,
                DeliveryUnknown = uncertain,
                DeliveryRejected = !succeeded && !uncertain,
                AcceptedRecipients = succeeded ? accepted : Array.Empty<string>(),
                RejectedRecipients = rejected
            };
        }
    }

    private sealed class Handler(InMemoryMailInbox inbox, MailProfileKind kind) : IMailSendHandler {
        public MailProfileKind Kind { get; } = kind;

        public async Task<SendResult> SendAsync(MailProfile profile, SendMessageRequest request, CancellationToken cancellationToken = default) {
            ProviderMailSendHandlerSupport.Validate(profile, request, Kind);
            using var message = await ProviderMailSendHandlerSupport.CreateMimeMessageAsync(
                new DraftMimeMessageFactory(), profile, request, cancellationToken).ConfigureAwait(false);
            return inbox.Submit(profile, message);
        }
    }
}

/// <summary>How the in-memory inbox answered one submission.</summary>
public enum InMemoryMailOutcome {
    /// <summary>Accepted for at least one recipient.</summary>
    Accepted,
    /// <summary>Refused permanently. Nothing was delivered.</summary>
    Rejected,
    /// <summary>Refused for now by a rate limit. Nothing was delivered and a retry may succeed.</summary>
    Throttled,
    /// <summary>The connection timed out before the message was submitted, so a retry is safe.</summary>
    TimedOut,
    /// <summary>The confirmation was lost after submission, so the sender can't know whether it was delivered.</summary>
    Uncertain
}

/// <summary>One simulated provider response for <see cref="InMemoryMailInbox.Enqueue"/>.</summary>
public sealed class InMemoryMailResponse {
    private InMemoryMailResponse(InMemoryMailOutcome outcome, string message, bool delivers = false, IReadOnlyList<string>? recipients = null) {
        Outcome = outcome;
        Message = message;
        Delivers = delivers;
        Recipients = recipients ?? Array.Empty<string>();
    }

    internal InMemoryMailOutcome Outcome { get; }
    internal string Message { get; }
    internal bool Delivers { get; }
    internal IReadOnlyList<string> Recipients { get; }

    /// <summary>Accepts the message for every recipient.</summary>
    public static InMemoryMailResponse Accept() => new(InMemoryMailOutcome.Accepted, string.Empty, delivers: true);

    /// <summary>Refuses the message permanently.</summary>
    public static InMemoryMailResponse Reject(string message = "The message was rejected.") => new(InMemoryMailOutcome.Rejected, message);

    /// <summary>Refuses the whole message because of these recipients, as SMTP delivery does.</summary>
    public static InMemoryMailResponse RejectRecipients(params string[] addresses) =>
        new(InMemoryMailOutcome.Rejected, "A recipient was rejected.", recipients: ValidateRecipients(addresses));

    /// <summary>Accepts the message for everyone except these recipients, as providers with per-recipient results do.</summary>
    public static InMemoryMailResponse AcceptExcept(params string[] addresses) =>
        new(InMemoryMailOutcome.Accepted, "Every recipient was rejected.", delivers: true, ValidateRecipients(addresses));

    /// <summary>Refuses the message with a transient rate limit.</summary>
    public static InMemoryMailResponse Throttle() => new(InMemoryMailOutcome.Throttled, "The provider is limiting requests.");

    /// <summary>Times out before submission.</summary>
    public static InMemoryMailResponse TimeOut() => new(InMemoryMailOutcome.TimedOut, "The connection timed out before the message was submitted.");

    /// <summary>Loses the confirmation after submission.</summary>
    /// <param name="delivered">Whether the message reached its recipients anyway.</param>
    public static InMemoryMailResponse LoseConfirmation(bool delivered = true) =>
        new(InMemoryMailOutcome.Uncertain, "The provider did not confirm whether it accepted the message.", delivered);

    private static string[] ValidateRecipients(string[] addresses) {
        if (addresses == null || addresses.Length == 0 || addresses.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("At least one recipient address is required.", nameof(addresses));
        return addresses.Select(address => address.Trim()).ToArray();
    }
}

/// <summary>One message captured by <see cref="InMemoryMailInbox"/>, as it would have been sent.</summary>
public sealed class InMemoryMailSubmission {
    private readonly byte[] _mime;

    internal InMemoryMailSubmission(MailProfile profile, MimeMessage message, InMemoryMailOutcome outcome,
        IReadOnlyList<string> recipients, IReadOnlyList<string> accepted, IReadOnlyList<string> rejected) {
        ProfileId = profile.Id;
        ProfileKind = profile.Kind;
        Outcome = outcome;
        Sender = message.Sender?.Address ?? message.From.Mailboxes.FirstOrDefault()?.Address;
        Recipients = recipients;
        DeliveredTo = accepted;
        RejectedRecipients = rejected;
        MessageId = message.MessageId;
        Subject = message.Subject;
        TextBody = message.TextBody;
        HtmlBody = message.HtmlBody;
        // Blind-copy recipients belong to the envelope and must not reach the other recipients.
        var format = FormatOptions.Default.Clone();
        format.HiddenHeaders.Add(HeaderId.Bcc);
        format.HiddenHeaders.Add(HeaderId.ResentBcc);
        using var buffer = new MemoryStream();
        message.WriteTo(format, buffer);
        _mime = buffer.ToArray();
        Attachments = message.BodyParts.OfType<MimePart>()
            .Where(part => part.IsAttachment || !string.IsNullOrEmpty(part.FileName) || part is not TextPart && part.ContentId != null)
            .Select(part => new InMemoryMailAttachment(part))
            .ToArray();
    }

    /// <summary>Profile used for the submission.</summary>
    public string ProfileId { get; }
    /// <summary>Provider the profile stands for.</summary>
    public MailProfileKind ProfileKind { get; }
    /// <summary>How the inbox answered.</summary>
    public InMemoryMailOutcome Outcome { get; }
    /// <summary>Whether the message reached at least one recipient.</summary>
    public bool Delivered => DeliveredTo.Count > 0;
    /// <summary>Envelope sender. Null when a JMAP identity would supply it.</summary>
    public string? Sender { get; }
    /// <summary>Envelope recipients, including blind copies.</summary>
    public IReadOnlyList<string> Recipients { get; }
    /// <summary>Envelope recipients the message reached.</summary>
    public IReadOnlyList<string> DeliveredTo { get; }
    /// <summary>Envelope recipients that were refused.</summary>
    public IReadOnlyList<string> RejectedRecipients { get; }
    /// <summary>Message-ID without angle brackets.</summary>
    public string? MessageId { get; }
    /// <summary>Decoded subject.</summary>
    public string? Subject { get; }
    /// <summary>Decoded plain-text body.</summary>
    public string? TextBody { get; }
    /// <summary>Decoded HTML body.</summary>
    public string? HtmlBody { get; }
    /// <summary>Attachments and inline files with decoded content.</summary>
    public IReadOnlyList<InMemoryMailAttachment> Attachments { get; }

    /// <summary>Returns a copy of the MIME content as sent, without the Bcc header.</summary>
    public byte[] GetMime() => (byte[])_mime.Clone();

    /// <summary>Parses the MIME content. The caller disposes the returned message.</summary>
    public MimeMessage OpenMessage() => MimeMessage.Load(new MemoryStream(_mime, writable: false));
}

/// <summary>One attachment captured by <see cref="InMemoryMailInbox"/>.</summary>
public sealed class InMemoryMailAttachment {
    private readonly byte[] _content;

    internal InMemoryMailAttachment(MimePart part) {
        FileName = part.FileName;
        ContentType = part.ContentType.MimeType;
        IsInline = !part.IsAttachment;
        ContentId = part.ContentId;
        using var buffer = new MemoryStream();
        part.Content?.DecodeTo(buffer);
        _content = buffer.ToArray();
    }

    /// <summary>File name.</summary>
    public string? FileName { get; }
    /// <summary>MIME type.</summary>
    public string ContentType { get; }
    /// <summary>Whether the file is embedded in the HTML body.</summary>
    public bool IsInline { get; }
    /// <summary>Content id used by the HTML body.</summary>
    public string? ContentId { get; }

    /// <summary>Returns a copy of the decoded content.</summary>
    public byte[] GetContent() => (byte[])_content.Clone();
}
