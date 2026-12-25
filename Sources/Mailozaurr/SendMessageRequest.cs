namespace Mailozaurr;

/// <summary>
/// Request for sending or queueing a message.
/// </summary>
public sealed class SendMessageRequest {
    /// <summary>Profile identifier.</summary>
    public string ProfileId { get; set; } = string.Empty;

    /// <summary>Draft to send or queue.</summary>
    public DraftMessage Message { get; set; } = new();

    /// <summary>
    /// Complete message to send as it is, instead of <see cref="Message"/>. The profile's default sender is used only when it has no From.
    /// </summary>
    public PreparedMessage? PreparedMessage { get; set; }

    /// <summary>Optional provider sending identity. Only JMAP profiles support it.</summary>
    public string? IdentityId { get; set; }

    /// <summary>Whether a failed immediate send should be persisted for retry.</summary>
    public bool QueueOnFailure { get; set; }

    /// <summary>Optional scheduled send time for queue-capable implementations.</summary>
    public DateTimeOffset? NotBefore { get; set; }
}
