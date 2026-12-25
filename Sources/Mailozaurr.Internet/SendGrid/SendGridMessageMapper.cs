using Mailozaurr.Definitions;
using MimeKit.Text;
using System.Text.RegularExpressions;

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
    private int _bodies;
    private readonly List<string> _locations = new();

    private SendGridMessageMapper(SendGridClient client) => _client = client;

    internal static void Apply(MimeMessage message, SendGridClient client) {
        var mapper = new SendGridMessageMapper(client);
        client.Text = string.Empty;
        client.Html = string.Empty;
        client.Attachments = new List<AttachmentDescriptor>();
        client.InlineAttachments = null;
        mapper.MapHeaders(message);
        mapper.MapEntity(message.Body, resource: false);
        mapper.CheckLocations();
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

    private void MapEntity(MimeEntity? entity, bool resource) {
        switch (entity) {
            case null:
                return;
            case MultipartRelated related when !resource:
                foreach (MimeEntity child in related) MapEntity(child, resource: child != related.Root);
                return;
            case MultipartAlternative alternative when !resource:
                foreach (MimeEntity child in alternative) MapEntity(child, resource: false);
                return;
            case Multipart mixed when !resource && mixed.ContentType.IsMimeType("multipart", "mixed"):
                MapMixed(mixed);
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
            case TextPart { IsAttachment: false } text when !resource && (text.IsHtml || text.IsPlain) && string.IsNullOrEmpty(text.FileName):
                MapBody(text);
                return;
            case MimePart part when part.IsAttachment || part.ContentId != null || !string.IsNullOrEmpty(part.FileName):
                MapFile(part, resource);
                return;
            default:
                _losses.Add($"a '{entity.ContentType.MimeType}' part");
                return;
        }
    }

    // These parts are shown one after the other. The API knows only a text and an HTML version of the same body.
    private void MapMixed(Multipart mixed) {
        int partsWithBody = 0;
        foreach (MimeEntity child in mixed) {
            int before = _bodies;
            MapEntity(child, resource: false);
            if (_bodies > before) partsWithBody++;
        }
        if (partsWithBody > 1) _losses.Add("the order of its separate text parts");
    }

    // A reference by location has no target in the API. Many programs add an unused location next to the Content-ID.
    private void CheckLocations() {
        foreach (string location in _locations) {
            if (Regex.IsMatch(_client.Html ?? string.Empty, $@"(?<![\w:./@-]){Regex.Escape(location)}(?![\w./@-])", RegexOptions.IgnoreCase)) {
                _losses.Add($"the inline part '{location}', which the body refers to by its location");
            }
        }
    }

    private void MapBody(TextPart part) {
        ref bool mapped = ref (part.IsHtml ? ref _hasHtml : ref _hasText);
        if (mapped) {
            _losses.Add($"a second '{part.ContentType.MimeType}' body");
            return;
        }
        mapped = true;
        _bodies++;
        if (part.IsHtml) {
            _client.Html = part.Text;
        } else {
            // The API has no place for format=flowed, so the soft line breaks are resolved here.
            bool deleteSpace = string.Equals(part.ContentType.Parameters["delsp"], "yes", StringComparison.OrdinalIgnoreCase);
            _client.Text = part.IsFlowed ? new FlowedToText { DeleteSpace = deleteSpace }.Convert(part.Text) : part.Text;
        }
    }

    private void MapFile(MimePart part, bool resource) {
        bool inline = !part.IsAttachment && (resource || part.ContentDisposition?.Disposition == ContentDisposition.Inline);
        if (inline && string.IsNullOrEmpty(part.ContentId)) {
            _losses.Add("an inline part without a Content-ID");
            return;
        }
        if (part.Content == null) {
            _losses.Add("an attachment without content");
            return;
        }
        if (part.ContentLocation is { OriginalString.Length: > 0 } location) _locations.Add(location.OriginalString);
        using var content = new MemoryStream();
        part.Content.DecodeTo(content);
        byte[] bytes = content.ToArray();
        // The API takes only the media type of a file. Its name has its own field.
        foreach (Parameter parameter in part.ContentType.Parameters) {
            string name = parameter.Name.ToLowerInvariant();
            if (name == "name" || name.StartsWith("x-", StringComparison.Ordinal) || name == "charset" && IsPlainAscii(part.ContentType, bytes)) continue;
            _losses.Add($"the '{name}' of a '{part.ContentType.MimeType}' attachment");
            return;
        }
        string fileName = !string.IsNullOrWhiteSpace(part.FileName) ? part.FileName! : part.ContentId ?? "attachment";
        _client.Attachments!.Add(new ByteArrayAttachmentDescriptor(bytes, fileName) {
            ContentType = part.ContentType.MimeType,
            ContentId = part.ContentId,
            ContentDisposition = new ContentDisposition(inline ? ContentDisposition.Inline : ContentDisposition.Attachment)
        });
    }

    // Such text reads the same without its charset.
    private static bool IsPlainAscii(ContentType type, byte[] content) =>
        type.CharsetEncoding is { } encoding && encoding.GetString(content) == Encoding.ASCII.GetString(content);
}
