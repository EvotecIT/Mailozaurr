using Mailozaurr.Definitions;
using MimeKit.Text;

namespace Mailozaurr;

/// <summary>Maps a complete message to the SendGrid API, which has no MIME input. Refuses what the API can't carry.</summary>
internal sealed class SendGridMessageMapper {
    // SendGrid creates these itself, and its new signature replaces an old one.
    private static readonly HashSet<string> OwnHeaders = new(StringComparer.OrdinalIgnoreCase) {
        "From", "Sender", "To", "Cc", "Bcc", "Reply-To", "Subject", "Date", "MIME-Version", "DKIM-Signature", "DomainKey-Signature"
    };

    private readonly SendGridClient _client;
    private readonly List<string> _losses = new();
    private bool _hasText;
    private bool _hasHtml;

    private SendGridMessageMapper(SendGridClient client) => _client = client;

    internal static void Apply(MimeMessage message, SendGridClient client) {
        var mapper = new SendGridMessageMapper(client);
        client.Text = string.Empty;
        client.Html = string.Empty;
        client.Attachments = new List<AttachmentDescriptor>();
        client.InlineAttachments = null;
        mapper.MapHeaders(message);
        mapper.MapEntity(message.Body, related: false);
        if (mapper._losses.Count > 0) {
            throw new MessageContentException(
                $"SendGrid does not accept complete messages, and this one would lose: {string.Join(", ", mapper._losses.Distinct())}. " +
                "Send it over SMTP, Graph, Gmail, Mailgun or Amazon SES instead.");
        }
    }

    private void MapHeaders(MimeMessage message) {
        if (message.From.Mailboxes.Count() != 1) _losses.Add("a From header without exactly one address");
        MailboxAddress? from = message.From.Mailboxes.FirstOrDefault();
        if (message.Sender != null && !string.Equals(message.Sender.Address, from?.Address, StringComparison.OrdinalIgnoreCase)) {
            _losses.Add("a Sender that differs from From");
        }
        if (message.ReplyTo.Mailboxes.Count() > 1) _losses.Add("more than one Reply-To address");

        _client.From = from == null ? null : Address(from);
        _client.To = message.To.Mailboxes.Select(Address).ToList();
        _client.Cc = message.Cc.Mailboxes.Select(Address).ToList();
        _client.Bcc = message.Bcc.Mailboxes.Select(Address).ToList();
        _client.ReplyTo = message.ReplyTo.Mailboxes.Select(Address).FirstOrDefault();
        _client.Subject = message.Subject;
        _client.Priority = MessagePriority.Normal;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Header header in message.Headers) {
            if (OwnHeaders.Contains(header.Field) || header.Field.StartsWith("Content-", StringComparison.OrdinalIgnoreCase)) continue;
            if (headers.ContainsKey(header.Field)) _losses.Add($"a repeated '{header.Field}' header");
            else headers.Add(header.Field, header.Value);
        }
        _client.Headers = headers;
    }

    private static object Address(MailboxAddress mailbox) => new SendGridEmailAddress {
        Email = mailbox.GetAddress(idnEncode: true),
        Name = string.IsNullOrWhiteSpace(mailbox.Name) ? null : mailbox.Name
    };

    private void MapEntity(MimeEntity? entity, bool related) {
        switch (entity) {
            case null:
                return;
            case Multipart multipart when multipart.ContentType.IsMimeType("multipart", "mixed") ||
                multipart.ContentType.IsMimeType("multipart", "related") || multipart.ContentType.IsMimeType("multipart", "alternative"):
                bool isRelated = multipart.ContentType.IsMimeType("multipart", "related");
                foreach (MimeEntity child in multipart) MapEntity(child, isRelated);
                return;
            case Multipart when MimeProtection.IsProtected(entity):
            case MimePart when MimeProtection.IsProtected(entity):
                _losses.Add("its S/MIME or PGP protection");
                return;
            case MessagePart:
                _losses.Add("an attached message");
                return;
            case TextPart text when text.ContentType.IsMimeType("text", "calendar") &&
                (!text.IsAttachment || text.ContentType.Parameters.Contains("method")):
                _losses.Add("the calendar part that makes it an invitation or a reply");
                return;
            case TextPart { IsAttachment: false } text when (text.IsHtml || text.IsPlain) && string.IsNullOrEmpty(text.FileName):
                MapBody(text);
                return;
            case MimePart part when part.IsAttachment || part.ContentId != null || !string.IsNullOrEmpty(part.FileName):
                MapFile(part, related);
                return;
            default:
                _losses.Add($"a '{entity.ContentType.MimeType}' part");
                return;
        }
    }

    private void MapBody(TextPart part) {
        ref bool mapped = ref (part.IsHtml ? ref _hasHtml : ref _hasText);
        if (mapped) {
            _losses.Add($"a second '{part.ContentType.MimeType}' body");
            return;
        }
        mapped = true;
        if (part.IsHtml) {
            _client.Html = part.Text;
        } else {
            // The API has no place for format=flowed, so the soft line breaks are resolved here.
            bool deleteSpace = string.Equals(part.ContentType.Parameters["delsp"], "yes", StringComparison.OrdinalIgnoreCase);
            _client.Text = part.IsFlowed ? new FlowedToText { DeleteSpace = deleteSpace }.Convert(part.Text) : part.Text;
        }
    }

    private void MapFile(MimePart part, bool related) {
        bool inline = !part.IsAttachment && (related || part.ContentDisposition?.Disposition == ContentDisposition.Inline);
        if (inline && string.IsNullOrEmpty(part.ContentId)) {
            _losses.Add("an inline part without a Content-ID");
            return;
        }
        if (part.Content == null) {
            _losses.Add("an attachment without content");
            return;
        }
        using var content = new MemoryStream();
        part.Content.DecodeTo(content);
        string fileName = !string.IsNullOrWhiteSpace(part.FileName) ? part.FileName! : part.ContentId ?? "attachment";
        _client.Attachments!.Add(new ByteArrayAttachmentDescriptor(content.ToArray(), fileName) {
            ContentType = part.ContentType.MimeType,
            ContentId = part.ContentId,
            ContentDisposition = new ContentDisposition(inline ? ContentDisposition.Inline : ContentDisposition.Attachment)
        });
    }
}
