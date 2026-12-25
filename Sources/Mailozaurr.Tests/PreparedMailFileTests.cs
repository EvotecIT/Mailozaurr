using System.Text;
using MimeKit;
using OfficeIMO.Email;

namespace Mailozaurr.Tests;

public sealed class PreparedMailFileTests : IDisposable {
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ComposedReplyKeepsBodyThreadAndRecipients() {
        using var original = MailFileReader.Read(Write("in.eml", "From: Author <author@example.test>\r\nTo: me@example.test\r\nSubject: Report\r\n" +
            "Message-ID: <original@example.test>\r\nDate: Thu, 1 Jan 2026 10:00:00 +0000\r\n\r\nORIGINAL-TEXT\r\n"));
        var reply = EmailComposer.Reply(original.OfficeDocument, new EmailAddress("me@example.test"), "REPLY-TEXT");

        var message = PreparedMailFile.FromEmailDocument(reply.Document).CreateMessage();

        Assert.Equal("author@example.test", Assert.Single(message.GetRecipients()).Address);
        Assert.Equal("original@example.test", message.InReplyTo);
        Assert.Contains("REPLY-TEXT", message.TextBody);
        Assert.Contains("ORIGINAL-TEXT", message.TextBody);
    }

    [Fact]
    public void MsgFileKeepsBodiesAttachmentsAndBcc() {
        using var source = MailFileReader.Read(Write("in.eml", "From: author@example.test\r\nTo: one@example.test\r\nBcc: hidden@example.test\r\nSubject: Report\r\n" +
            "MIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=x\r\n\r\n--x\r\nContent-Type: text/html\r\n\r\n<p>HTML-TEXT</p>\r\n" +
            "--x\r\nContent-Type: application/pdf\r\nContent-Disposition: attachment; filename=report.pdf\r\nContent-Transfer-Encoding: base64\r\n\r\nQUJD\r\n--x--\r\n"));
        string msg = Path.Combine(_folder, "out.msg");
        source.OfficeDocument.Save(msg, new EmailSaveOptions { Format = EmailFileFormat.OutlookMsg });

        var message = PreparedMailFile.Load(msg).CreateMessage();

        Assert.Contains("HTML-TEXT", message.HtmlBody);
        var attachment = Assert.IsAssignableFrom<MimePart>(Assert.Single(message.Attachments));
        using var content = new MemoryStream();
        attachment.Content!.DecodeTo(content);
        Assert.Equal("ABC", Encoding.ASCII.GetString(content.ToArray()));
        Assert.Equal(new[] { "one@example.test", "hidden@example.test" }, message.GetRecipients().Select(recipient => recipient.Address));
    }

    [Theory]
    [InlineData("signed.eml")]
    [InlineData("signed.msg")]
    public void LoadedSignedMessageKeepsItsSignedContent(string name) {
        const string signed = "--sig\r\ncontent-type: text/plain; charset=us-ascii\r\n\r\nSIGNED-TEXT  \r\n\r\n--sig\r\n";
        const string entity = "Content-Type: multipart/signed; boundary=sig; protocol=\"application/pkcs7-signature\"; micalg=sha-256\r\n\r\n" + signed +
            "Content-Type: application/pkcs7-signature; name=smime.p7s\r\nContent-Transfer-Encoding: base64\r\n\r\nQUJD\r\n--sig--\r\n";
        string path = Path.Combine(_folder, name);
        if (name == "signed.eml") {
            Write(name, "From: author@example.test\r\nTo: one@example.test\r\nSubject: Signed\r\nMIME-Version: 1.0\r\n" + entity);
        } else {
            // Outlook stores the signed part whole and names its type without the boundary.
            byte[] payload = Encoding.ASCII.GetBytes(entity);
            var document = EmailDocument.Create();
            document.MessageClass = "IPM.Note.SMIME.MultipartSigned";
            document.Subject = "Signed";
            document.From = new EmailAddress("author@example.test");
            document.AddRecipient(EmailRecipientKind.To, new EmailAddress("one@example.test"));
            document.AddAttachment(new EmailAttachment { FileName = "smime.p7m", ContentType = "multipart/signed", Content = payload, Length = payload.Length });
            document.Save(path, new EmailSaveOptions { Format = EmailFileFormat.OutlookMsg });
        }
        using var message = MailFileReader.Read(path);

        var prepared = PreparedMailFile.FromMailFile(message);

        Assert.True(prepared.IsProtected);
        Assert.Equal("Signed", prepared.Subject);
        Assert.Equal("one@example.test", Assert.Single(prepared.Recipients).Address);
        Assert.Contains(signed, Encoding.ASCII.GetString(MimeTransport.WriteWithoutBcc(prepared.CreateMessage())));

        // The change can't be signed again, so sending the old text would hide it.
        message.OfficeDocument.Subject = "Changed";
        if (name == "signed.eml") Assert.Throws<MessageContentException>(() => PreparedMailFile.FromMailFile(message));
    }

    [Fact]
    public void LoadedFileIsSentAsItIsUntilItsDocumentChanges() {
        const string body = "This is a preamble.\r\n--x\r\ncontent-type: text/plain\r\n\r\nBODY-TEXT  \r\n--x--\r\n";
        using var message = MailFileReader.Read(Write("in.eml", "From: author@example.test\r\nTo: one@example.test\r\nSubject: Report\r\n" +
            "MIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=x\r\n\r\n" + body));

        Assert.EndsWith(body, Encoding.ASCII.GetString(MimeTransport.WriteWithoutBcc(PreparedMailFile.FromMailFile(message).CreateMessage())));
        message.OfficeDocument.Body.Text = "CHANGED-TEXT";

        Assert.Contains("CHANGED-TEXT", PreparedMailFile.FromMailFile(message).CreateMessage().TextBody);
    }

    [Theory]
    [InlineData("notes.txt", "From: a@example.test\r\n\r\nBody")]
    [InlineData("empty.eml", "")]
    [InlineData("broken.msg", "not a compound file")]
    public void FileThatIsNoMessageIsRefused(string name, string content) {
        string path = Write(name, content);

        Assert.Contains(name, Assert.Throws<MessageContentException>(() => PreparedMailFile.Load(path)).Message);
    }

    [Fact]
    public async Task ProfileSendUsesTheFileAndAddsOnlyAMissingSender() {
        string path = Write("draft.eml", "To: one@example.test\r\nSubject: Report\r\n\r\nBody\r\n");
        var profile = new MailProfile { Id = "mail", DisplayName = "Mail", Kind = MailProfileKind.Smtp, DefaultSender = "default@example.test" };
        var inbox = new InMemoryMailInbox();
        var profiles = new InMemoryMailProfileStore();
        await profiles.SaveAsync(profile);
        var service = new RoutedMailSendService(profiles, new[] { inbox.CreateSendHandler(MailProfileKind.Smtp) });

        var result = await service.SendAsync(new SendMessageRequest { ProfileId = "mail", PreparedMessage = PreparedMailFile.Load(path) });

        Assert.True(result.Succeeded, result.Message);
        var sent = Assert.Single(inbox.Messages);
        Assert.Equal("default@example.test", sent.Sender);
        // A draft next to it would be dropped without notice.
        await Assert.ThrowsAsync<ArgumentException>(() => service.SendAsync(new SendMessageRequest {
            ProfileId = "mail", PreparedMessage = PreparedMailFile.Load(path), Message = new DraftMessage { TextBody = "Lost" }
        }));
    }

    private string Write(string name, string content) {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes(content));
        return path;
    }
}
