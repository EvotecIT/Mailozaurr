using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Mailozaurr.Definitions;
using MimeKit;

namespace Mailozaurr.Tests;

public sealed class PreparedMessageTests {
    // Unusual on purpose: a rewrite would normalize the header case, the folding, the preamble and the odd trailing spaces.
    private const string SignedBody =
        "This is a preamble.\r\n" +
        "--sig\r\ncontent-type: multipart/alternative; boundary=alt\r\n\r\n" +
        "--alt\r\nContent-Type: text/plain\r\n\r\nPlain text  \r\n" +
        "--alt\r\nContent-Type: text/calendar; method=REQUEST;\r\n   charset=utf-8\r\n\r\nBEGIN:VCALENDAR\r\nMETHOD:REQUEST\r\nBEGIN:VEVENT\r\nUID:meeting-1@example.test\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n" +
        "--alt--\r\n" +
        "--sig\r\nContent-Type: application/pgp-signature\r\n\r\nnot checked here\r\n--sig--\r\n";

    private const string Received =
        "Return-Path: <bounce@example.test>\r\n" +
        "Received: from old.example.test by mx.example.test; Thu, 1 Jan 2026 10:00:00 +0000\r\n" +
        "Authentication-Results: mx.example.test; spf=pass\r\n" +
        "Resent-To: someone-else@example.test\r\n" +
        "X-Unsent: 1\r\n" +
        "From: Author <author@example.test>\r\n" +
        "To: One <one@example.test>\r\n" +
        "Cc: two@example.test\r\n" +
        "Bcc: hidden@example.test\r\n" +
        "Subject: Signed\r\n" +
        "Message-ID: <original@example.test>\r\n" +
        "Date: Thu, 1 Jan 2026 10:00:00 +0000\r\n" +
        "MIME-Version: 1.0\r\n" +
        "Content-Type: multipart/signed; boundary=sig; protocol=\"application/pgp-signature\"; micalg=pgp-sha256\r\n\r\n";

    [Fact]
    public async Task SmtpSendsAReceivedSignedMessageToItsOwnRecipientsWithoutChangingTheBody() {
        await using var server = new LoopbackSmtpServer();
        var smtp = new Smtp();
        smtp.UseMessage(PreparedMessage.FromMimeMessage(Parse(Received + SignedBody)));
        await smtp.ConnectAsync("127.0.0.1", server.Port, MailKit.Security.SecureSocketOptions.None);

        var result = await smtp.SendAsync();

        Assert.True(result.Status, result.Error);
        Assert.Equal(new[] { "one@example.test", "two@example.test", "hidden@example.test" }, Addresses(server.RecipientCommands));
        string sent = Encoding.ASCII.GetString(server.Messages.Single());
        int split = sent.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4;
        Assert.Equal(SignedBody, sent.Substring(split));
        string headers = sent.Substring(0, split);
        Assert.Contains("Message-ID: <original@example.test>", headers, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Date: Thu, 1 Jan 2026 10:00:00 +0000", headers);
        foreach (string removed in new[] { "Bcc", "hidden@", "Resent-", "Received", "Return-Path", "Authentication-Results", "X-Unsent" }) {
            Assert.DoesNotContain(removed, headers, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void SignedMessageAcceptsOtherRecipientsOnly() {
        var signed = PreparedMessage.FromMimeMessage(Parse(Received + SignedBody));

        foreach (var overrides in new[] {
            new PreparedMessageOverrides { Subject = "Changed" },
            new PreparedMessageOverrides { From = MailboxAddress.Parse("me@example.test") },
            new PreparedMessageOverrides { Headers = new Dictionary<string, string> { ["X-Test"] = "1" } }
        }) {
            Assert.Throws<MessageContentException>(() => signed.WithOverrides(overrides));
        }

        var redirected = signed.WithOverrides(new PreparedMessageOverrides { To = new[] { MailboxAddress.Parse("new@example.test") } });

        // The old Cc and Bcc must not get a copy of a message that was meant for somebody else.
        Assert.Equal(new[] { "new@example.test" }, redirected.Recipients.Select(recipient => recipient.Address));
        Assert.EndsWith(SignedBody, Encoding.ASCII.GetString(MimeTransport.WriteWithoutBcc(redirected.CreateMessage())));
        Assert.Equal(3, signed.Recipients.Count);
    }

    [Fact]
    public void OverridesReplaceHeadersAndDropTheOldTransportSignature() {
        var original = Parse("Sender: assistant@example.test\r\nFrom: old@example.test\r\nTo: one@example.test\r\nBcc: hidden@example.test\r\n" +
            "Subject: Old\r\nImportance: Low\r\nX-Priority: 5\r\nDKIM-Signature: v=1; d=example.test\r\n\r\nBody\r\n");

        var unchanged = PreparedMessage.FromMimeMessage(original);
        var prepared = unchanged.WithOverrides(new PreparedMessageOverrides {
            From = MailboxAddress.Parse("new@example.test"), Subject = "New", Priority = MessagePriority.High, Cc = new[] { MailboxAddress.Parse("copy@example.test") }
        });
        var message = prepared.CreateMessage();

        Assert.Empty(unchanged.Warnings);
        Assert.Single(prepared.Warnings);
        Assert.Null(message.Sender);
        Assert.Equal("new@example.test", message.From.ToString());
        Assert.Equal("New", message.Subject);
        Assert.Equal(MessageImportance.High, message.Importance);
        Assert.DoesNotContain(message.Headers, header => header.Id is HeaderId.XPriority or HeaderId.DkimSignature);
        Assert.Equal(new[] { "one@example.test", "copy@example.test", "hidden@example.test" }, message.GetRecipients().Select(recipient => recipient.Address));
        Assert.Equal("old@example.test", original.From.ToString());
        Assert.Throws<ArgumentException>(() => PreparedMessage.FromMimeMessage(original)
            .WithOverrides(new PreparedMessageOverrides { Headers = new Dictionary<string, string> { ["Bcc"] = "leak@example.test" } }));
    }

    [Fact]
    public void MessageWithHeadersOnlyIsRefused() {
        var headers = new MimeMessage((IEnumerable<Header>)new[] { new Header("From", "a@example.test"), new Header("To", "b@example.test") });

        Assert.Throws<MessageContentException>(() => PreparedMessage.FromMimeMessage(headers));
    }

    [Fact]
    public async Task GraphSendsMimeAndRefusesAMessageOverItsLimit() {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Accepted));
        using var graph = new Graph(handler) { AccessToken = "token", TokenType = "Bearer" };
        graph.UseMessage(PreparedMessage.FromMimeMessage(Parse(Received + SignedBody)));

        var result = await graph.SendMessageAsync();

        Assert.True(result.Status, result.Error);
        var request = Assert.Single(handler.Requests);
        Assert.EndsWith("/users/author@example.test/sendMail", Uri.UnescapeDataString(request.RequestUri!.AbsoluteUri));
        Assert.Equal("text/plain", request.Content!.Headers.ContentType!.MediaType);
        string mime = Encoding.ASCII.GetString(Convert.FromBase64String(await request.Content.ReadAsStringAsync()));
        Assert.EndsWith(SignedBody, mime);
        // Graph has no envelope: it reads Bcc from the message and removes it.
        Assert.Contains("Bcc: hidden@example.test", mime);

        var large = Message();
        ((Multipart)large.Body!).Add(new MimePart("application", "octet-stream") { Content = new MimeContent(new MemoryStream(new byte[3_000_000])), ContentTransferEncoding = ContentEncoding.Base64 });
        Assert.Throws<MessageContentException>(() => graph.UseMessage(PreparedMessage.FromMimeMessage(large)));
    }

    [Fact]
    public async Task MailgunNamesEveryRecipientAndHidesBcc() {
        var handler = new RecordingHandler();
        using var mailgun = new MailgunClient(handler) { Credentials = new NetworkCredential("api", "key"), Domain = "example.test" };
        mailgun.UseMessage(PreparedMessage.FromMimeMessage(Parse(Received + SignedBody)));

        var result = await mailgun.SendEmailAsync();

        Assert.True(result.Status, result.Error);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://api.mailgun.net/v3/example.test/messages.mime", request.RequestUri!.AbsoluteUri);
        AssertMailgunContent(await request.Content!.ReadAsStringAsync());
    }

    [Fact]
    public async Task QueuedMailgunMessageNamesEveryRecipientAndHidesBcc() {
        var handler = new RecordingHandler();
        using var http = new HttpClient(handler);
        var record = new PendingMessageRecord { MimeMessage = Convert.ToBase64String(Encoding.ASCII.GetBytes(Received + SignedBody)) };
        record.ProviderData[MailgunPendingMessageSender.DomainKey] = "example.test";
        record.ProviderData[MailgunPendingMessageSender.ApiKeyKey] = "key";

        await new MailgunPendingMessageSender(http).SendAsync(record, CancellationToken.None);

        AssertMailgunContent(await Assert.Single(handler.Requests).Content!.ReadAsStringAsync());
    }

    [Fact]
    public async Task SesNamesEveryRecipientAndHidesBcc() {
        var handler = new RecordingHandler();
        using var ses = new SesClient(handler) { Credentials = new NetworkCredential("id", "secret") };
        ses.UseMessage(PreparedMessage.FromMimeMessage(Parse(Received + SignedBody)));

        var result = await ses.SendEmailAsync();

        Assert.True(result.Status, result.Error);
        string body = await Assert.Single(handler.Requests).Content!.ReadAsStringAsync();
        var fields = body.Split('&').Select(field => field.Split('=')).ToDictionary(field => field[0], field => Uri.UnescapeDataString(field[1]));
        Assert.Equal("one@example.test", fields["Destinations.member.1"]);
        Assert.Equal("two@example.test", fields["Destinations.member.2"]);
        Assert.Equal("hidden@example.test", fields["Destinations.member.3"]);
        string mime = Encoding.ASCII.GetString(Convert.FromBase64String(fields["RawMessage.Data"]));
        Assert.EndsWith(SignedBody, mime);
        Assert.DoesNotContain("hidden@", mime);
    }

    [Fact]
    public async Task SendGridMapsTheWholeMessage() {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Accepted));
        using var sendGrid = new SendGridClient(handler) { Credentials = new NetworkCredential("", "key") };
        var message = Message();
        message.Headers.Add("X-Order", "42");
        message.ReplyTo.Add(MailboxAddress.Parse("reply@example.test"));
        sendGrid.UseMessage(PreparedMessage.FromMimeMessage(message));

        var result = await sendGrid.SendEmailAsync();

        Assert.True(result.Status, result.Error);
        using var json = JsonDocument.Parse(await Assert.Single(handler.Requests).Content!.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal("author@example.test", root.GetProperty("From").GetProperty("Email").GetString());
        Assert.Equal("reply@example.test", root.GetProperty("reply_to").GetProperty("Email").GetString());
        Assert.Equal("hidden@example.test", root.GetProperty("Personalizations")[0].GetProperty("Bcc")[0].GetProperty("Email").GetString());
        Assert.Equal(new[] { "Zażółć", "<p>Zażółć <img src=\"cid:logo\"><img src=\"logo.png\"></p>" }, root.GetProperty("Content").EnumerateArray().Select(part => part.GetProperty("Value").GetString()));
        Assert.Equal("42", root.GetProperty("Headers").GetProperty("X-Order").GetString());
        Assert.Equal("<original@example.test>", root.GetProperty("Headers").GetProperty("Message-Id").GetString());
        var files = root.GetProperty("Attachments").EnumerateArray().ToArray();
        Assert.Equal(new[] { "inline", "attachment" }, files.Select(file => file.GetProperty("Disposition").GetString()));
        Assert.Equal("logo", files[0].GetProperty("content_id").GetString());
        Assert.Equal("report.pdf", files[1].GetProperty("Filename").GetString());
        Assert.Equal(Convert.ToBase64String(new byte[] { 4, 5, 6 }), files[1].GetProperty("Content").GetString());
    }

    public static IEnumerable<object[]> UnmappableParts() {
        yield return new object[] { new Multipart("signed") { new TextPart("plain") { Text = "a" }, new TextPart("plain") { Text = "b" } }, "S/MIME or PGP" };
        yield return new object[] { new TextPart("calendar") { Text = "BEGIN:VCALENDAR" }, "calendar" };
        yield return new object[] { new MessagePart { Message = new MimeMessage { Body = new TextPart("plain") { Text = "x" } } }, "attached message" };
        yield return new object[] { new TextPart("plain") { Text = "second" }, "second 'text/plain' body" };
        yield return new object[] { new TextPart("html") { Text = "<p>details</p>" }, "second 'text/html' body" };
        yield return new object[] { new MimePart("image", "png") { Content = new MimeContent(new MemoryStream(new byte[] { 1 })), ContentId = "asset",
            FileName = "image.dat", ContentLocation = new Uri("logo.png", UriKind.Relative), ContentDisposition = new ContentDisposition(ContentDisposition.Inline) }, "logo.png" };
        yield return new object[] { TextFile("latin.txt", Encoding.GetEncoding("iso-8859-1"), "café"), "'charset' of a 'text/plain'" };
    }

    [Theory]
    [MemberData(nameof(UnmappableParts))]
    public void SendGridNamesWhatWouldBeLost(MimeEntity part, string loss) {
        using var sendGrid = new SendGridClient();
        var message = Message();
        ((Multipart)message.Body!).Add(part);

        var exception = Assert.Throws<MessageContentException>(() => sendGrid.UseMessage(PreparedMessage.FromMimeMessage(message)));

        Assert.Contains(loss, exception.Message);
    }

    [Fact]
    public void SendGridRefusesTextPartsThatAreShownTogether() {
        using var sendGrid = new SendGridClient();
        var message = Message();
        message.Body = new Multipart("mixed") { new TextPart("plain") { Text = "Introduction" }, new TextPart("html") { Text = "<p>Details</p>" } };

        Assert.Contains("separate text parts", Assert.Throws<MessageContentException>(() => sendGrid.UseMessage(PreparedMessage.FromMimeMessage(message))).Message);
    }

    [Fact]
    public void SendGridKeepsATextResourceOfTheHtmlBody() {
        using var sendGrid = new SendGridClient();
        var message = Message();
        message.Body = new MultipartRelated { new TextPart("html") { Text = "<a href=\"cid:notes\">notes</a>" }, new TextPart("plain") { Text = "notes", ContentId = "notes" } };

        sendGrid.UseMessage(PreparedMessage.FromMimeMessage(message));

        Assert.Equal("notes", Assert.Single(sendGrid.Attachments!).ContentId);
        Assert.True(string.IsNullOrEmpty(sendGrid.Text));
    }

    [Fact]
    public void MessageWithAnUnreadableAttachmentIsRefused() {
        var message = Message();
        ((MimePart)((Multipart)message.Body!)[1]).Content!.Stream!.Dispose();

        Assert.Throws<MessageContentException>(() => PreparedMessage.FromMimeMessage(message));
    }

    [Fact]
    public void SendGridAcceptsATextFileThatReadsTheSameWithoutItsCharset() {
        using var sendGrid = new SendGridClient();
        var message = Message();
        ((Multipart)message.Body!).Add(TextFile("plain.txt", Encoding.UTF8, "plain"));

        sendGrid.UseMessage(PreparedMessage.FromMimeMessage(message));

        Assert.Equal("text/plain", sendGrid.Attachments!.OfType<ByteArrayAttachmentDescriptor>().Single(file => file.FileName == "plain.txt").ContentType);
    }

    private static TextPart TextFile(string name, Encoding encoding, string text) {
        var part = new TextPart("plain") { FileName = name, ContentDisposition = new ContentDisposition(ContentDisposition.Attachment) { FileName = name } };
        part.SetText(encoding, text);
        return part;
    }

    private static void AssertMailgunContent(string content) {
        foreach (string recipient in new[] { "one@example.test", "two@example.test", "hidden@example.test" }) {
            Assert.Contains($"\r\n\r\n{recipient}\r\n", content);
        }
        Assert.Contains(SignedBody, content);
        Assert.DoesNotContain("Bcc:", content);
    }

    private static IEnumerable<string> Addresses(IEnumerable<string> commands) =>
        commands.Select(command => command.Substring(command.IndexOf('<') + 1).Split('>')[0]);

    private static MimeMessage Parse(string mime) => MimeMessage.Load(new MemoryStream(Encoding.ASCII.GetBytes(mime)));

    private static MimeMessage Message() {
        var message = new MimeMessage { Subject = "Report", MessageId = "original@example.test" };
        message.From.Add(MailboxAddress.Parse("author@example.test"));
        message.To.Add(MailboxAddress.Parse("one@example.test"));
        message.Bcc.Add(MailboxAddress.Parse("hidden@example.test"));
        var logo = new MimePart("image", "png") { Content = new MimeContent(new MemoryStream(new byte[] { 1, 2, 3 })), ContentTransferEncoding = ContentEncoding.Base64, ContentId = "logo" };
        var report = new MimePart("application", "pdf") { Content = new MimeContent(new MemoryStream(new byte[] { 4, 5, 6 })), ContentTransferEncoding = ContentEncoding.Base64, FileName = "report.pdf" };
        message.Body = new Multipart("mixed") {
            new MultipartAlternative { new TextPart("plain") { Text = "Zażółć" }, new MultipartRelated { new TextPart("html") { Text = "<p>Zażółć <img src=\"cid:logo\"><img src=\"logo.png\"></p>" }, logo } },
            report
        };
        return message;
    }
}
