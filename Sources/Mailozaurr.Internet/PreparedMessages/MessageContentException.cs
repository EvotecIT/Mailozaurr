namespace Mailozaurr;

/// <summary>Refuses a message that could not be sent without losing or altering part of it. Nothing was sent.</summary>
public sealed class MessageContentException : InvalidOperationException {
    /// <summary>Creates the exception.</summary>
    /// <param name="message">What would be lost, and what to do instead.</param>
    /// <param name="innerException">Underlying failure, when there is one.</param>
    public MessageContentException(string message, Exception? innerException = null) : base(message, innerException) { }
}
