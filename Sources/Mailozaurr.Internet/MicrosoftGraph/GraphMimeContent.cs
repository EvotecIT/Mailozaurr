namespace Mailozaurr;

/// <summary>Encodes MIME messages for the Graph sendMail action.</summary>
internal static class GraphMimeContent {
    internal const string MediaType = "text/plain";
    internal const int MaxBytes = 4_000_000;

    /// <summary>Returns the base64 body. It keeps Bcc, because Graph takes the recipients from the message and hides them itself.</summary>
    /// <exception cref="MessageContentException">The body is over the Graph limit.</exception>
    internal static string Create(MimeMessage message) {
        using var mime = new MemoryStream();
        FormatOptions format = FormatOptions.Default.Clone();
        format.NewLineFormat = NewLineFormat.Dos;
        message.WriteTo(format, mime);
        // The size of the base64 text, checked before it is created.
        if ((mime.Length + 2) / 3 * 4 > MaxBytes) {
            throw new MessageContentException(
                $"The message has {mime.Length / 1_000_000d:0.0} MB and Microsoft Graph accepts about 3 MB for a complete message. Send it over SMTP instead.");
        }
        return Convert.ToBase64String(mime.GetBuffer(), 0, (int)mime.Length);
    }
}
