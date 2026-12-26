using MimeKit;

namespace Mailozaurr.MailboxUpload;

/// <summary>Wraps stored bytes in the message object an IMAP append needs, so that the same bytes go out.</summary>
internal static class ImapUploadMimeMessage {
    /// <exception cref="MailboxUploadException">The bytes can't be kept.</exception>
    internal static MimeMessage Create(byte[] content) {
        byte[] expected = EndWithNewLine(content);
        try {
            MimeMessage message = MimeTransport.Parse(content);
            if (IsSame(message, expected)) return message;
            // Unusual structures are written back differently, so the body goes out as one piece behind the same headers.
            if (message.Body != null && FindBody(content) is int body) {
                var part = new MimePart { Content = new MimeContent(new MemoryStream(content, body, content.Length - body, writable: false)) };
                part.Headers.Clear();
                foreach (Header header in message.Body.Headers) part.Headers.Add(header);
                message.Body = part;
                if (IsSame(message, expected)) return message;
            }
        } catch (Exception exception) when (exception is FormatException or InvalidOperationException or ArgumentException) {
            throw new MailboxUploadException(MailboxUploadFailure.Refused, $"The message is not valid MIME: {exception.Message}", exception);
        }
        throw new MailboxUploadException(MailboxUploadFailure.Refused, "The message has a structure that can't be uploaded over IMAP without changing it.");
    }

    /// <summary>MailKit ends every appended message with a line end.</summary>
    internal static byte[] EndWithNewLine(byte[] content) =>
        content.Length > 0 && content[content.Length - 1] == '\n' ? content : content.Concat(new[] { (byte)'\r', (byte)'\n' }).ToArray();

    // The options MailKit uses for an append.
    private static bool IsSame(MimeMessage message, byte[] expected) {
        FormatOptions options = FormatOptions.Default.Clone();
        options.NewLineFormat = NewLineFormat.Dos;
        options.EnsureNewLine = true;
        using var output = new MemoryStream(expected.Length);
        message.WriteTo(options, output);
        return output.Length == expected.Length && output.GetBuffer().Take(expected.Length).SequenceEqual(expected);
    }

    private static int? FindBody(byte[] content) {
        for (int index = 0; index + 3 < content.Length; index++) {
            if (content[index] == '\r' && content[index + 1] == '\n' && content[index + 2] == '\r' && content[index + 3] == '\n') return index + 4;
        }
        return null;
    }
}
