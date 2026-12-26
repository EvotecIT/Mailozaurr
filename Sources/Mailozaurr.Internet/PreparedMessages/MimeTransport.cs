namespace Mailozaurr;

/// <summary>Serializes MIME messages for transports that take a complete message and a separate recipient list.</summary>
internal static class MimeTransport {
    /// <summary>Copies a message without re-encoding its content.</summary>
    internal static MimeMessage Copy(MimeMessage message) => Parse(Write(message, hideBcc: false));

    internal static MimeMessage Parse(byte[] mime) => MimeMessage.Load(new MemoryStream(mime, writable: false));

    /// <summary>Writes the message with CRLF line ends and without Bcc, whose recipients belong to the envelope.</summary>
    internal static byte[] WriteWithoutBcc(MimeMessage message) => Write(message, hideBcc: true);

    /// <summary>Writes the complete message with CRLF line ends.</summary>
    internal static byte[] Serialize(MimeMessage message) => Write(message, hideBcc: false);

    /// <summary>Envelope addresses from To, Cc and Bcc, with international domains in their ASCII form.</summary>
    internal static IReadOnlyList<string> GetRecipients(MimeMessage message) =>
        message.GetRecipients(onlyUnique: true).Select(mailbox => mailbox.GetAddress(idnEncode: true)).ToArray();

    private static byte[] Write(MimeMessage message, bool hideBcc) {
        FormatOptions format = FormatOptions.Default.Clone();
        format.NewLineFormat = NewLineFormat.Dos;
        if (hideBcc) {
            format.HiddenHeaders.Add(HeaderId.Bcc);
            format.HiddenHeaders.Add(HeaderId.ResentBcc);
        }
        using var buffer = new MemoryStream();
        message.WriteTo(format, buffer);
        return buffer.ToArray();
    }
}
