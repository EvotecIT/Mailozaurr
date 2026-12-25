using System.Net.Http.Headers;

namespace Mailozaurr;

/// <summary>Creates requests for the Mailgun endpoint that takes a complete MIME message.</summary>
internal static class MailgunMimeRequest {
    internal static Uri GetEndpoint(string domain) => new($"https://api.mailgun.net/v3/{domain}/messages.mime");

    /// <summary>Names every envelope recipient in <c>to</c>, as the endpoint requires. The message itself has no Bcc header.</summary>
    internal static MultipartFormDataContent CreateContent(MimeMessage message) {
        var content = new MultipartFormDataContent();
        foreach (string recipient in MimeTransport.GetRecipients(message)) content.Add(new StringContent(recipient), "to");
        var mime = new ByteArrayContent(MimeTransport.WriteWithoutBcc(message));
        mime.Headers.ContentType = new MediaTypeHeaderValue("message/rfc822");
        content.Add(mime, "message", string.IsNullOrWhiteSpace(message.MessageId) ? "message.eml" : $"{message.MessageId}.eml");
        return content;
    }
}
