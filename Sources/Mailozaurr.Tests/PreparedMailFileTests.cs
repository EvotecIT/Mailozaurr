using System.Text;
using MimeKit;
using MimeKit.Cryptography;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using OfficeIMO.Email;

namespace Mailozaurr.Tests;

public sealed class PreparedMailFileTests : IDisposable {
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ComposedReplyKeepsBodyThreadAndRecipients() {
        using var original = MailFileReader.Read(Write("in.eml", "From: Author <author@example.test>\r\nTo: me@example.test\r\nSubject: Report\r\n" +
            "Message-ID: <original@example.test>\r\nDate: Thu, 1 Jan 2026 10:00:00 +0000\r\n\r\nORIGINAL-TEXT\r\n"));
        var reply = original.OfficeDocument.Reply(new EmailAddress("me@example.test"), "REPLY-TEXT");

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
            SaveSignedMsg(path, entity);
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
        message.OfficeDocument.Body.Text = "Changed";
        Assert.Throws<MessageContentException>(() => PreparedMailFile.FromMailFile(message));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SignedMsg_ComparesItsBodyWithWhatWasLoadedNotWithTheFileOfToday(bool deleted) {
        string path = Path.Combine(_folder, "signed.msg");
        SaveSignedMsg(path, SignedEntity);
        using var message = MailFileReader.Read(path);
        File.Delete(path);
        if (!deleted) SaveSignedMsg(path, SignedEntity, "Another message");

        Assert.Contains("SIGNED-TEXT", Encoding.ASCII.GetString(MimeTransport.WriteWithoutBcc(PreparedMailFile.FromMailFile(message).CreateMessage())));

        message.OfficeDocument.Body.Text = "Changed";
        Assert.Throws<MessageContentException>(() => PreparedMailFile.FromMailFile(message));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SignedMsg_RefusesAnAddedAttachmentOrRtfBodyThatWouldNotBeSent(bool attachment) {
        string path = Path.Combine(_folder, "signed.msg");
        SaveSignedMsg(path, SignedEntity);
        using var message = MailFileReader.Read(path);

        if (attachment) message.OfficeDocument.AddAttachment(new EmailAttachment { FileName = "added.txt", ContentType = "text/plain", Content = new byte[] { 1 }, Length = 1 });
        else message.OfficeDocument.Body.Rtf = @"{\rtf1 Changed}";

        Assert.Throws<MessageContentException>(() => PreparedMailFile.FromMailFile(message));
    }

    private const string SignedEntity = "Content-Type: multipart/signed; boundary=sig; protocol=\"application/pkcs7-signature\"; micalg=sha-256\r\n\r\n" +
        "--sig\r\nContent-Type: text/plain\r\n\r\nSIGNED-TEXT\r\n--sig\r\nContent-Type: application/pkcs7-signature; name=smime.p7s\r\n" +
        "Content-Transfer-Encoding: base64\r\n\r\nQUJD\r\n--sig--\r\n";

    // Outlook stores the signed part whole and names its type without the boundary.
    private static void SaveSignedMsg(string path, string entity, string? text = null) {
        byte[] payload = Encoding.ASCII.GetBytes(entity);
        var document = EmailDocument.Create();
        document.MessageClass = "IPM.Note.SMIME.MultipartSigned";
        document.Subject = "Signed";
        document.Body.Text = text;
        document.From = new EmailAddress("author@example.test");
        document.AddRecipient(EmailRecipientKind.To, new EmailAddress("one@example.test"));
        document.AddAttachment(new EmailAttachment { FileName = "smime.p7m", ContentType = "multipart/signed", Content = payload, Length = payload.Length });
        document.Save(path, new EmailSaveOptions { Format = EmailFileFormat.OutlookMsg });
    }

    [Theory]
    [InlineData(false, "\r\n")]
    [InlineData(false, "\n")]
    [InlineData(true, "\r\n")]
    [InlineData(true, "\n")]
    public async Task SignatureIsStillValidAfterSendingAFileWithAnyLineEnds(bool pgp, string newLine) {
        using var keys = TemporaryPgpKeyPair.Create("author@example.test", "secret");
        var body = new Multipart("mixed") {
            new TextPart("plain") { Text = "Signed text\r\n.dot at the start\r\n\r\nlast line" },
            new MimePart("application", "octet-stream") { FileName = "data.bin", Content = new MimeContent(new MemoryStream(new byte[] { 0, 10, 13, 10, 255 })) }
        };
        using var source = new MimeMessage { Subject = "Signed", Body = pgp ? SignPgp(body, keys) : MultipartSigned.Create(new TemporarySecureMimeContext(), Signer(), body) };
        source.From.Add(MailboxAddress.Parse("author@example.test"));
        source.To.Add(MailboxAddress.Parse("one@example.test"));
        string text = Encoding.ASCII.GetString(MimeTransport.WriteWithoutBcc(source));
        string path = Write("signed.eml", text.Replace("\r\n", newLine));
        using var loaded = MailFileReader.Read(path);

        await using var server = new LoopbackSmtpServer();
        foreach (var prepared in new[] { PreparedMailFile.Load(path), PreparedMailFile.FromMailFile(loaded) }) {
            var smtp = new Smtp();
            smtp.UseMessage(prepared);
            await smtp.ConnectAsync("127.0.0.1", server.Port, MailKit.Security.SecureSocketOptions.None);
            var result = await smtp.SendAsync();
            Assert.True(result.Status, result.Error);
        }

        Assert.Equal(2, server.Messages.Count);
        foreach (byte[] sent in server.Messages) {
            Assert.True(IsSignatureValid(sent, pgp ? keys : null));
            Assert.False(IsSignatureValid(Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(sent).Replace("Signed text", "Forged text")), pgp ? keys : null));
        }
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    public void SignedBinaryPartKeepsItsBytes(string newLine) {
        byte[] binary = { 0, 10, 1, 13, 10, 2, 13, 3, 10, 10, 255 };
        byte[] Part(string end) => Encoding.ASCII.GetBytes($"Content-Type: application/octet-stream{end}Content-Transfer-Encoding: binary{end}{end}").Concat(binary).ToArray();
        // The signature covers the headers with CRLF, and the binary content unchanged.
        using var context = new TemporarySecureMimeContext();
        var signature = (MimePart)context.Sign(Signer(), new MemoryStream(Part("\r\n")));
        using var signatureBytes = new MemoryStream();
        signature.Content!.DecodeTo(signatureBytes);
        string head = "From: author@example.test\nTo: one@example.test\nSubject: Signed\nMIME-Version: 1.0\n" +
            "Content-Type: multipart/signed; boundary=sig; protocol=\"application/pkcs7-signature\"; micalg=sha-256\n\n--sig\n";
        string tail = "\n--sig\nContent-Type: application/pkcs7-signature; name=smime.p7s\nContent-Transfer-Encoding: base64\n\n" +
            Convert.ToBase64String(signatureBytes.ToArray()) + "\n--sig--\n";
        string path = Path.Combine(_folder, "binary.eml");
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes(head.Replace("\n", newLine)).Concat(Part(newLine)).Concat(Encoding.ASCII.GetBytes(tail.Replace("\n", newLine))).ToArray());
        using var loaded = MailFileReader.Read(path);

        foreach (var prepared in new[] { PreparedMailFile.Load(path), PreparedMailFile.FromMailFile(loaded) }) {
            byte[] sent = MimeTransport.WriteWithoutBcc(prepared.CreateMessage());

            Assert.True(IsSignatureValid(sent, null));
            Assert.Contains(BitConverter.ToString(Part("\r\n")), BitConverter.ToString(sent));
        }
    }

    private static MultipartSigned SignPgp(MimeEntity body, TemporaryPgpKeyPair keys) {
        using var context = new EphemeralOpenPgpContext(keys.PassPhrase);
        using (var secret = File.OpenRead(keys.PrivateKeyPath)) {
            context.Import(new Org.BouncyCastle.Bcpg.OpenPgp.PgpSecretKeyRingBundle(new Org.BouncyCastle.Bcpg.ArmoredInputStream(secret)));
        }
        return MultipartSigned.Create(context, new MailboxAddress(null, "author@example.test"), DigestAlgorithm.Sha256, body);
    }

    private static CmsSigner Signer() {
        var random = new SecureRandom();
        var generator = new RsaKeyPairGenerator();
        generator.Init(new KeyGenerationParameters(random, 2048));
        AsymmetricCipherKeyPair keys = generator.GenerateKeyPair();
        var name = new X509Name("CN=author@example.test");
        var certificate = new X509V3CertificateGenerator();
        certificate.SetSerialNumber(BigInteger.One);
        certificate.SetIssuerDN(name);
        certificate.SetSubjectDN(name);
        certificate.SetNotBefore(DateTime.UtcNow.AddDays(-1));
        certificate.SetNotAfter(DateTime.UtcNow.AddDays(1));
        certificate.SetPublicKey(keys.Public);
        return new CmsSigner(new[] { certificate.Generate(new Asn1SignatureFactory("SHA256WITHRSA", keys.Private, random)) }, keys.Private) {
            DigestAlgorithm = DigestAlgorithm.Sha256
        };
    }

    private static bool IsSignatureValid(byte[] mime, TemporaryPgpKeyPair? keys) {
        using var message = MimeMessage.Load(new MemoryStream(mime));
        if (keys != null) return MimeKitUtils.VerifyPgpSignature(message, keys.PublicKeyPath);
        try {
            return MimeKitUtils.VerifySmimeSignature(message);
        } catch (DigitalSignatureVerifyException) {
            return false;
        }
    }

    [Fact]
    public void LoadedFileIsSentAsItIsUntilItsDocumentChanges() {
        const string body = "This is a preamble.\r\n--x\r\ncontent-type: text/plain\r\n\r\nBODY-TEXT  \r\n--x--\r\n";
        using var message = MailFileReader.Read(Write("in.eml", "From: author@example.test\r\nTo: one@example.test\r\nSubject: Report\r\n" +
            "MIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=x\r\n\r\n" + body));

        Assert.EndsWith(body, Encoding.ASCII.GetString(MimeTransport.WriteWithoutBcc(PreparedMailFile.FromMailFile(message).CreateMessage())));
        message.OfficeDocument.AddHeader("X-Order", "42");
        Assert.Equal("42", PreparedMailFile.FromMailFile(message).CreateMessage().Headers["X-Order"]);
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
    public async Task SendingAnOutlookFileOfASignedMessageReportsTheRemovedSignature() {
        using var source = MailFileReader.Read(Write("in.eml", "DKIM-Signature: v=1; a=rsa-sha256; d=example.test; s=a; h=from; bh=AAAA; b=BBBB\r\n" +
            "From: author@example.test\r\nTo: one@example.test\r\nSubject: Report\r\n\r\nBody\r\n"));
        string msg = Path.Combine(_folder, "out.msg");
        source.OfficeDocument.Save(msg, new EmailSaveOptions { Format = EmailFileFormat.OutlookMsg });
        var inbox = new InMemoryMailInbox();
        var profiles = new InMemoryMailProfileStore();
        await profiles.SaveAsync(new MailProfile { Id = "mail", DisplayName = "Mail", Kind = MailProfileKind.Smtp });
        var service = new RoutedMailSendService(profiles, new[] { inbox.CreateSendHandler(MailProfileKind.Smtp) });

        var result = await service.SendAsync(new SendMessageRequest { ProfileId = "mail", PreparedMessage = PreparedMailFile.Load(msg) });

        Assert.True(result.Succeeded, result.Message);
        Assert.Contains("DKIM", Assert.Single(result.Warnings));
    }

    [Fact]
    public async Task SendingASignedMessageWithTheSenderOfTheProfileReportsTheRemovedSignature() {
        string path = Write("signed.eml", "DKIM-Signature: v=1; a=rsa-sha256; d=example.test; s=a; h=to; bh=AAAA; b=BBBB\r\n" +
            "To: one@example.test\r\nSubject: Report\r\n\r\nBody\r\n");
        var inbox = new InMemoryMailInbox();
        var profiles = new InMemoryMailProfileStore();
        await profiles.SaveAsync(new MailProfile { Id = "mail", DisplayName = "Mail", Kind = MailProfileKind.Smtp, DefaultSender = "default@example.test" });
        var service = new RoutedMailSendService(profiles, new[] { inbox.CreateSendHandler(MailProfileKind.Smtp) });

        var result = await service.SendAsync(new SendMessageRequest { ProfileId = "mail", PreparedMessage = PreparedMailFile.Load(path) });

        Assert.True(result.Succeeded, result.Message);
        Assert.Contains("DKIM", Assert.Single(result.Warnings));
    }

    [Fact]
    public async Task AnInvalidRequestIsRefusedBeforeACustomHandlerSendsAndItsWarningsAreKept() {
        string path = Write("signed.eml", "DKIM-Signature: v=1; a=rsa-sha256; d=example.test; s=a; h=to; bh=AAAA; b=BBBB\r\n" +
            "To: one@example.test\r\nSubject: Report\r\n\r\nBody\r\n");
        var handler = new WarningHandler();
        var profiles = new InMemoryMailProfileStore();
        await profiles.SaveAsync(new MailProfile { Id = "mail", DisplayName = "Mail", Kind = MailProfileKind.Smtp, DefaultSender = "default@example.test" });
        var service = new RoutedMailSendService(profiles, new[] { handler });

        await Assert.ThrowsAsync<ArgumentException>(() => service.SendAsync(new SendMessageRequest {
            ProfileId = "mail", PreparedMessage = PreparedMailFile.Load(path), Message = new DraftMessage { TextBody = "Lost" }
        }));
        Assert.Equal(0, handler.Sent);

        var result = await service.SendAsync(new SendMessageRequest { ProfileId = "mail", PreparedMessage = PreparedMailFile.Load(path) });

        Assert.Equal(1, handler.Sent);
        Assert.Contains(result.Warnings, warning => warning.Contains("DKIM"));
        Assert.Contains("From the handler", result.Warnings);
    }

    private sealed class WarningHandler : IMailSendHandler {
        internal int Sent { get; private set; }
        public MailProfileKind Kind => MailProfileKind.Smtp;
        public Task<SendResult> SendAsync(MailProfile profile, SendMessageRequest request, CancellationToken cancellationToken = default) {
            Sent++;
            return Task.FromResult(new SendResult { Succeeded = true, Warnings = new[] { "From the handler" } });
        }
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
        await Assert.ThrowsAsync<ArgumentException>(() => service.SendAsync(new SendMessageRequest {
            ProfileId = "mail", PreparedMessage = PreparedMailFile.Load(path), Message = new DraftMessage { Priority = MessagePriority.High }
        }));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => inbox.CreateSendHandler(MailProfileKind.Smtp).SendAsync(
            profile, new SendMessageRequest { ProfileId = "mail", PreparedMessage = PreparedMailFile.Load(path) }, cancelled.Token));
        Assert.Single(inbox.Messages);
    }

    private string Write(string name, string content) {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes(content));
        return path;
    }
}
