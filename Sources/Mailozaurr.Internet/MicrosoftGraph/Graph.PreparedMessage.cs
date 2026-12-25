namespace Mailozaurr;

public partial class Graph {
    private MimeMessage? _preparedMessage;

    /// <summary>MIME message as the base64 text that Graph accepts instead of a JSON message.</summary>
    internal string? PreparedMimeContent { get; private set; }

    /// <summary>Sends a complete message as MIME instead of building one from the properties of this client.</summary>
    /// <remarks>
    /// The message is sent from the mailbox of its sender and always saved to Sent Items. Graph limits a MIME request to 4 MB,
    /// so attachments can't use an upload session.
    /// </remarks>
    /// <param name="message">Message to send.</param>
    /// <exception cref="MessageContentException">The message has no sender or no recipients, or is too large for Graph.</exception>
    public void UseMessage(PreparedMessage message) {
        if (message == null) throw new ArgumentNullException(nameof(message));
        MimeMessage mime = message.CreateMessage();
        PreparedMimeContent = GraphMimeContent.Create(mime);
        _preparedMessage = mime;
        From = message.Sender!.Address;
        To = mime.To.Mailboxes.ToArray<object>();
        Cc = mime.Cc.Mailboxes.ToArray<object>();
        Bcc = mime.Bcc.Mailboxes.ToArray<object>();
        Subject = mime.Subject ?? string.Empty;
    }

    private void EnsureNoPreparedMessage(string operation) {
        if (_preparedMessage != null) {
            throw new InvalidOperationException($"A prepared message is sent as it is and can't be used to {operation}. Use SendMessageAsync.");
        }
    }
}
