using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;

namespace Mailozaurr;

/// <summary>
/// Represents a message pending to be sent.
/// </summary>
public sealed class PendingMessageRecord {
    private int attemptCount;

    [JsonIgnore]
    internal bool IsLeaseAwareEnvelope { get; set; }

    /// <summary>Identifier of the message.</summary>
    public string MessageId { get; set; } = string.Empty;

    /// <summary>Time at which the message was queued.</summary>
    public DateTimeOffset Timestamp { get; set; }

    /// <summary>Time when the next send attempt should occur.</summary>
    public DateTimeOffset NextAttemptAt { get; set; }

    /// <summary>
    /// Time at which the sender reported acceptance. An accepted record only needs
    /// queue cleanup and must not be submitted to the provider again.
    /// </summary>
    public DateTimeOffset? DeliveryAcceptedAt { get; set; }
    /// <summary>Time a submission lost confirmation. Clear only after reconciling delivery; automatic retries are suspended.</summary>
    public DateTimeOffset? DeliveryUnknownAt { get; set; }
    /// <summary>Failures in completion notifications after confirmed acceptance. These must not trigger a resend.</summary>
    public List<string> PostSendErrors { get; set; } = new();

    /// <summary>
    /// Time when a terminal failure was durably recorded on the active queue.
    /// A marked record must only be copied to dead-letter storage and removed.
    /// </summary>
    public DateTimeOffset? DeadLetteredAt { get; set; }

    /// <summary>Terminal reason awaiting or already copied to dead-letter storage.</summary>
    public PendingMessageDropReason? DeadLetterReason { get; set; }

    /// <summary>Attempt number associated with the terminal failure.</summary>
    public int? DeadLetterAttempt { get; set; }

    /// <summary>Exception type captured for a terminal failure.</summary>
    public string? DeadLetterExceptionType { get; set; }

    /// <summary>Error text captured for a terminal failure.</summary>
    public string? DeadLetterErrorMessage { get; set; }

    /// <summary>Expiry of an active processing lease, when one is held.</summary>
    public DateTimeOffset? ProcessingLeaseUntil { get; set; }

    /// <summary>Identity of the worker that owns the current processing lease.</summary>
    public string? ProcessingLeaseId { get; set; }

    /// <summary>Number of times delivery has been attempted.</summary>
    public int AttemptCount {
        get => Volatile.Read(ref attemptCount);
        set => Volatile.Write(ref attemptCount, value);
    }

    /// <summary>Base64-encoded MIME message.</summary>
    public string MimeMessage { get; set; } = string.Empty;

    /// <summary>SMTP server used when the message was queued.</summary>
    public string? Server { get; set; }

    /// <summary>Port of the SMTP server.</summary>
    public int? Port { get; set; }

    /// <summary>User name for authentication.</summary>
    public string? UserName { get; set; }

    /// <summary>
    /// Protected password. Read it with <see cref="UnprotectPassword"/>.
    /// </summary>
    /// <remarks>
    /// A password queued by <see cref="Smtp"/> only works with the server, port, user name, TLS, certificate and proxy settings the record had then.
    /// One that an application protected itself with <see cref="ICredentialProtector.Protect"/> works too, but isn't protected against a change of these settings.
    /// </remarks>
    public string? Password { get; set; }

    /// <summary>Returns the password for the SMTP server, for a sender of your own.</summary>
    /// <param name="protector">Protector the password was stored with. The default one when omitted.</param>
    /// <returns>The password, or an empty text when the record has none.</returns>
    /// <exception cref="InvalidOperationException">The settings of the record were changed after the password was stored. Let it pass, and the queue keeps the message.</exception>
    public string UnprotectPassword(ICredentialProtector? protector = null) =>
        PendingSmtpSecret.Unprotect(this, PendingSmtpSecret.Server, Password, protector ?? CredentialProtection.Default);

    /// <summary>
    /// Provider that should handle the queued message.
    /// </summary>
    public EmailProvider Provider { get; set; } = EmailProvider.None;

    private Dictionary<string, string>? providerData;

    /// <summary>
    /// Arbitrary provider-specific fields required to resume delivery.
    /// </summary>
    public Dictionary<string, string> ProviderData {
        get => providerData ??= new Dictionary<string, string>();
        set => providerData = value ?? new Dictionary<string, string>();
    }

    /// <summary>
    /// Atomically increments <see cref="AttemptCount"/> and returns the updated value.
    /// </summary>
    public int IncrementAttemptCount() => Interlocked.Increment(ref attemptCount);

    /// <summary>
    /// Atomically sets <see cref="AttemptCount"/> to the specified value.
    /// </summary>
    /// <param name="value">Value assigned to the attempt counter.</param>
    /// <returns>The previous value stored in the attempt counter.</returns>
    public int ExchangeAttemptCount(int value) => Interlocked.Exchange(ref attemptCount, value);

    /// <summary>
    /// Creates a detached copy of this record.
    /// </summary>
    public PendingMessageRecord Clone() => new() {
        MessageId = MessageId,
        Timestamp = Timestamp,
        NextAttemptAt = NextAttemptAt,
        DeliveryAcceptedAt = DeliveryAcceptedAt,
        DeliveryUnknownAt = DeliveryUnknownAt,
        PostSendErrors = new List<string>(PostSendErrors),
        DeadLetteredAt = DeadLetteredAt,
        DeadLetterReason = DeadLetterReason,
        DeadLetterAttempt = DeadLetterAttempt,
        DeadLetterExceptionType = DeadLetterExceptionType,
        DeadLetterErrorMessage = DeadLetterErrorMessage,
        ProcessingLeaseUntil = ProcessingLeaseUntil,
        ProcessingLeaseId = ProcessingLeaseId,
        AttemptCount = AttemptCount,
        MimeMessage = MimeMessage,
        Server = Server,
        Port = Port,
        UserName = UserName,
        Password = Password,
        Provider = Provider,
        IsLeaseAwareEnvelope = IsLeaseAwareEnvelope,
        ProviderData = new Dictionary<string, string>(ProviderData)
    };
}
