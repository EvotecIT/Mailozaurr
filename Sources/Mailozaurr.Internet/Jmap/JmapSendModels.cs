namespace Mailozaurr;

/// <summary>Message to create and submit through JMAP.</summary>
public sealed class JmapOutgoingEmail {
    /// <summary>Sending identity. Without it, the identity matching <see cref="From"/> is used.</summary>
    public string? IdentityId { get; set; }

    /// <summary>Sender. Without it, the identity's own name and address are used.</summary>
    public JmapEmailAddress? From { get; set; }

    /// <summary>Primary recipients.</summary>
    public List<JmapEmailAddress> To { get; set; } = new();

    /// <summary>Carbon-copy recipients.</summary>
    public List<JmapEmailAddress> Cc { get; set; } = new();

    /// <summary>Blind-copy recipients. Addresses configured on the identity are added.</summary>
    public List<JmapEmailAddress> Bcc { get; set; } = new();

    /// <summary>Reply addresses. Without them, the identity's reply addresses are used.</summary>
    public List<JmapEmailAddress> ReplyTo { get; set; } = new();

    /// <summary>Subject.</summary>
    public string? Subject { get; set; }

    /// <summary>Plain-text body.</summary>
    public string? TextBody { get; set; }

    /// <summary>HTML body.</summary>
    public string? HtmlBody { get; set; }

    /// <summary>Additional headers. Address, subject and content headers have to be set with their own properties.</summary>
    public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Attachments and inline files.</summary>
    public List<JmapOutgoingAttachment> Attachments { get; set; } = new();
}

/// <summary>File sent with a JMAP message, from new content or an existing blob.</summary>
public sealed class JmapOutgoingAttachment {
    /// <summary>File name.</summary>
    public string? FileName { get; set; }

    /// <summary>MIME type.</summary>
    public string ContentType { get; set; } = "application/octet-stream";

    /// <summary>Whether the file is embedded in the HTML body.</summary>
    public bool IsInline { get; set; }

    /// <summary>Content id used by the HTML body, without angle brackets.</summary>
    public string? ContentId { get; set; }

    /// <summary>Blob already uploaded to the sending account. Takes precedence over <see cref="OpenContent"/>.</summary>
    public string? BlobId { get; set; }

    /// <summary>Opens the content to upload. The stream is disposed after the upload.</summary>
    public Func<Stream>? OpenContent { get; set; }
}

/// <summary>Complete RFC 5322 message with its envelope.</summary>
public sealed class JmapRawEmail {
    /// <summary>Identity to submit with. When empty, the one that matches <see cref="Sender"/> is used.</summary>
    public string? IdentityId { get; set; }

    /// <summary>Envelope sender address.</summary>
    public string Sender { get; set; } = string.Empty;

    /// <summary>Envelope recipient addresses, blind copies included.</summary>
    public IReadOnlyList<string> Recipients { get; set; } = Array.Empty<string>();

    /// <summary>Message-ID of the content, returned in the result.</summary>
    public string? MessageId { get; set; }

    /// <summary>Message with CRLF line ends and without a Bcc header.</summary>
    public byte[] Content { get; set; } = Array.Empty<byte>();
}

/// <summary>Blob stored by the JMAP server.</summary>
public sealed class JmapBlob {
    /// <summary>Account that owns the blob.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("accountId")]
    public string? AccountId { get; set; }

    /// <summary>Blob identifier.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("blobId")]
    public string? BlobId { get; set; }

    /// <summary>Stored MIME type.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("type")]
    public string? Type { get; set; }

    /// <summary>Stored size in bytes.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("size")]
    public long Size { get; set; }
}

/// <summary>What is known about a JMAP submission.</summary>
public enum JmapSendOutcome {
    /// <summary>The server accepted the submission. Individual recipients can still have failed.</summary>
    Submitted,
    /// <summary>Nothing was submitted.</summary>
    Rejected,
    /// <summary>The submission was sent but its result was lost. Don't send again without checking.</summary>
    Unconfirmed
}

/// <summary>Result of creating and submitting one message.</summary>
public sealed class JmapSendResult {
    /// <summary>What is known about the submission.</summary>
    public JmapSendOutcome Outcome { get; set; }

    /// <summary>Account used for sending.</summary>
    public string? AccountId { get; set; }

    /// <summary>Identity used for sending.</summary>
    public string? IdentityId { get; set; }

    /// <summary>Created Email object. With an unconfirmed outcome it stays in the mailbox for checking.</summary>
    public string? EmailId { get; set; }

    /// <summary>Message-ID without angle brackets.</summary>
    public string? MessageId { get; set; }

    /// <summary>Created EmailSubmission object.</summary>
    public string? SubmissionId { get; set; }

    /// <summary>JMAP or local error type for a rejected or unconfirmed outcome.</summary>
    public string? ErrorType { get; set; }

    /// <summary>Whether a rejected message can succeed later without changes.</summary>
    public bool IsTransient { get; set; }

    /// <summary>All recipients, including blind copies and those added by the identity.</summary>
    public List<string> Recipients { get; set; } = new();

    /// <summary>Recipients refused by the server or known to have failed permanently.</summary>
    public List<string> RejectedRecipients { get; set; } = new();

    /// <summary>Delivery status per recipient, when the server reports it.</summary>
    public List<JmapRecipientStatus> RecipientStatus { get; set; } = new();

    /// <summary>Problems that don't change the outcome, such as a sent message that stayed in Drafts.</summary>
    public List<string> FollowUpErrors { get; set; } = new();
}

/// <summary>Delivery status of one recipient.</summary>
public sealed class JmapRecipientStatus {
    /// <summary>Recipient address.</summary>
    public string Recipient { get; set; } = string.Empty;

    /// <summary>JMAP delivered state: queued, yes, no, or unknown.</summary>
    public string? Delivered { get; set; }

    /// <summary>SMTP reply for this recipient.</summary>
    public string? SmtpReply { get; set; }
}
