using MailKit.Security;
using MimeKit;
using MimeKit.Cryptography;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace Mailozaurr.Tests;

/// <summary>Verifies DKIM and unsubscribe headers on the bytes a server receives.</summary>
public sealed class SmtpDkimTests {
    private const string LongUrl = "https://lists.example.com/unsubscribe?recipient=0123456789012345678901234567890123456789&list=weekly-product-news&token=abcdefghijklmnopqrstuvwxyz";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReceivedMessage_PassesDkimVerification(bool smimeSigned) {
        var keys = CreateKeys();
        await using var server = new LoopbackSmtpServer();
        var smtp = CreateSmtp(keys.PrivatePem);
        smtp.ListUnsubscribe = new ListUnsubscribeOptions("unsubscribe@example.com", LongUrl, oneClick: true);
        Assert.True((await smtp.ConnectAsync("127.0.0.1", server.Port, SecureSocketOptions.None)).Status);
        smtp.CreateMessage();
        if (smimeSigned) {
            using var signer = TemporarySmimeCertificate.CreateSelfSigned("CN=sender@example.com");
            Assert.True(smtp.Sign(signer).Status);
        }

        var result = await smtp.SendAsync();

        Assert.True(result.Status, result.Error);
        using var received = Load(Assert.Single(server.Messages));
        AssertVerifies(received, keys.Public);
        Assert.Equal($"<mailto:unsubscribe@example.com>, <{LongUrl}>", Unfold(received.Headers["List-Unsubscribe"]!));
        Assert.Equal("List-Unsubscribe=One-Click", received.Headers["List-Unsubscribe-Post"]);
        var signature = received.Headers[HeaderId.DkimSignature]!.Replace(" ", string.Empty).Replace("\t", string.Empty).ToLowerInvariant();
        Assert.Contains(":list-unsubscribe", signature);
        Assert.Contains(":list-unsubscribe-post", signature);
        if (smimeSigned) Assert.IsType<MultipartSigned>(received.Body);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueuedMessage_IsDeliveredSignedThroughItsProxy(bool processedWithoutTheSmtpInstance) {
        var keys = CreateKeys();
        await using var server = new LoopbackSmtpServer(contentCode: 451);
        await using var proxy = new LoopbackProxyServer();
        var directory = Path.Combine(Path.GetTempPath(), "mailozaurr-dkim-" + Guid.NewGuid().ToString("N"));
        try {
            var repository = new FilePendingMessageRepository(new PendingMessageRepositoryOptions { DirectoryPath = directory });
            var smtp = CreateSmtp(keys.PrivatePem);
            smtp.PendingMessageRepository = repository;
            smtp.ErrorAction = ActionPreference.Continue;
            smtp.Proxy = MailProxyOptions.Parse($"socks5://127.0.0.1:{proxy.Port}", new System.Net.NetworkCredential("relay", "proxy-secret"));
            Assert.True((await smtp.ConnectAsync("mail.invalid", server.Port, SecureSocketOptions.None)).Status);
            var failed = await smtp.SendAsync();
            Assert.True(failed.Queued, failed.Error);
            smtp.Disconnect();

            var stored = string.Concat(Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
            Assert.DoesNotContain("PRIVATE KEY", stored);
            Assert.DoesNotContain(keys.PrivatePem.Split('\n')[1].Trim(), stored);
            Assert.DoesNotContain("proxy-secret", stored);

            server.ContentCode = 250;
            if (processedWithoutTheSmtpInstance) {
                var factory = new PendingMessageSenderFactory(new[] {
                    new KeyValuePair<EmailProvider, IPendingMessageSender>(EmailProvider.None, new SmtpPendingMessageSender())
                });
                await new PendingMessageProcessor(repository, factory) { ProviderFilter = EmailProvider.None }.ProcessAsync();
            } else {
                smtp.Dkim = null;
                smtp.Proxy = null;
                await smtp.ProcessPendingMessagesAsync();
            }

            Assert.Equal(1, server.Accepted);
            using var delivered = Load(server.Messages.Last());
            AssertVerifies(delivered, keys.Public);
            Assert.Equal(2, proxy.Targets.Count);
            Assert.All(proxy.Targets, target => Assert.Equal($"mail.invalid:{server.Port}", target));
            Assert.All(proxy.Credentials, credential => Assert.Equal("relay:proxy-secret", credential));
        } finally {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DeliverySession_SignsAndUsesTheRequestProxy() {
        var keys = CreateKeys();
        await using var server = new LoopbackSmtpServer();
        await using var proxy = new LoopbackProxyServer();
        var composer = CreateSmtp(keys.PrivatePem);
        composer.CreateMessage();
        using var session = new SmtpDeliverySession();
        var request = new SmtpSessionRequest {
            Authenticate = false,
            Dkim = composer.Dkim,
            Proxy = new MailProxyOptions(MailProxyType.Http, "127.0.0.1", proxy.Port)
        };
        var options = new SmtpDeliveryOptions {
            Servers = new List<SmtpEndpoint> { new() { Server = "mail.invalid", Port = server.Port, SecureSocketOptions = SecureSocketOptions.None } }
        };

        var result = await session.SendAsync(composer.Message, request, options);

        Assert.True(result.Status, result.Error);
        using var received = Load(Assert.Single(server.Messages));
        AssertVerifies(received, keys.Public);
        Assert.Equal($"mail.invalid:{server.Port}", Assert.Single(proxy.Targets));
    }

    [Theory]
    [InlineData("unsubscribe@example.com", "http://example.com/u", false)]
    [InlineData("unsubscribe@example.com\r\nBcc: x@example.com", null, false)]
    [InlineData("one@example.com,two@example.com", null, false)]
    [InlineData(null, "https://example.com/u>, <https://other.example.com", false)]
    [InlineData("unsubscribe@example.com", null, true)]
    [InlineData(null, null, false)]
    public void ListUnsubscribe_RejectsUnsafeOrIncompleteTargets(string? mailto, string? url, bool oneClick) =>
        Assert.Throws<ArgumentException>(() => new ListUnsubscribeOptions(mailto, url, oneClick));

    [Theory]
    [InlineData("not a key")]
    [InlineData("")]
    public void Dkim_RejectsUnreadableKeys(string pem) =>
        Assert.Throws<ArgumentException>(() => new DkimSigningOptions("example.com", "test", pem));

    private static Smtp CreateSmtp(string privatePem) => new() {
        From = "sender@example.com",
        To = new object[] { "recipient@example.com" },
        Subject = "Zażółć gęślą jaźń - a subject that is long enough to be folded over more than one header line",
        TextBody = ".leading dot\r\nZażółć gęślą jaźń " + new string('x', 200) + "  \r\n\r\n\r\n",
        HtmlBody = "<p>Zażółć gęślą jaźń</p>",
        AutoCreateMessage = true,
        Dkim = new DkimSigningOptions("example.com", "test", privatePem)
    };

    private static (string PrivatePem, AsymmetricKeyParameter Public) CreateKeys() {
        var generator = new RsaKeyPairGenerator();
        generator.Init(new KeyGenerationParameters(new SecureRandom(), 2048));
        var pair = generator.GenerateKeyPair();
        var text = new StringWriter();
        new PemWriter(text).WriteObject(pair.Private);
        return (text.ToString(), pair.Public);
    }

    private static MimeMessage Load(byte[] data) => MimeMessage.Load(new MemoryStream(data));

    private static string Unfold(string value) => value.Replace("\r\n", string.Empty).Replace("\n", string.Empty);

    private static void AssertVerifies(MimeMessage message, AsymmetricKeyParameter publicKey) {
        var signature = Assert.Single(message.Headers, header => header.Id == HeaderId.DkimSignature);
        var result = new DkimVerifier(new FixedKey(publicKey)).Verify(message, signature);
        Assert.True(result.Status == DkimSignatureStatus.Pass, $"The DKIM signature did not verify: {result.Status} {result.Reason}");
    }

    // Answers the verifier's DNS lookup with the record a sender would publish for the key.
    private sealed class FixedKey(AsymmetricKeyParameter key) : IDnsResolver {
        public DnsTxtResponse QueryTxt(string domain, CancellationToken cancellationToken) {
            var encoded = Convert.ToBase64String(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(key).GetDerEncoded());
            return new DnsTxtResponse(new[] { "v=DKIM1; k=rsa; p=" + encoded });
        }

        public Task<DnsTxtResponse> QueryTxtAsync(string domain, CancellationToken cancellationToken) =>
            Task.FromResult(QueryTxt(domain, cancellationToken));
    }
}
