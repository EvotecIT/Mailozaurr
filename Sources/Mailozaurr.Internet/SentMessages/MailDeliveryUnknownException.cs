namespace Mailozaurr;

/// <summary>Signals that a mail transport may have accepted a submission whose confirmation was lost.</summary>
public class MailDeliveryUnknownException : IOException {
    /// <summary>Creates an unknown-delivery signal with the diagnostic and original error, if available.</summary>
    public MailDeliveryUnknownException(string message, Exception? innerException = null)
        : base(message, innerException) { }
}
