using System.IO;
using System.Net;
using System.Text;
using MailKit.Security;

namespace Mailozaurr.Tests.SentMessages;

/// <summary>Queues a message for a local server and checks where its password goes after somebody edits the queue.</summary>
[Collection("GraphCollection")]
public sealed class SmtpQueuedPasswordTests {
    private const int Limit = 2;

    public static TheoryData<string, bool> Changes() {
        var data = new TheoryData<string, bool>();
        foreach (string change in new[] {
            "server", "port", "user", "tls", "ssl", "certificate", "revocation", "no certificate setting", "proxy", "proxy host", "proxy port",
            "no proxy user", "port without prefix", "server password as proxy password"
        }) {
            data.Add(change, true);
            data.Add(change, false);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task AChangedRecordReachesNoServer(string change, bool configured) {
        await using var queue = new Queue();
        await using var other = new LoopbackSmtpServer(authenticationCode: 235);
        PendingMessageRecord record = await queue.AddAsync(proxy: change.Contains("proxy"));
        Dictionary<string, string> data = record.ProviderData;
        switch (change) {
            case "server": record.Server = "localhost"; break;
            case "port": record.Port = other.Port; break;
            case "user": record.UserName = "other"; break;
            case "tls": data["SecureSocketOptions"] = nameof(SecureSocketOptions.StartTlsWhenAvailable); break;
            case "ssl": data["UseSsl"] = "True"; break;
            case "certificate": data["SkipCertificateValidation"] = "True"; break;
            case "revocation": data["CheckCertificateRevocation"] = "False"; break;
            case "no certificate setting": data.Remove("CheckCertificateRevocation"); break;
            case "proxy": data.Remove("ProxyType"); break;
            case "proxy host": data["ProxyHost"] = "localhost"; break;
            case "proxy port": data["ProxyPort"] = other.Port.ToString(); break;
            case "no proxy user": data.Remove("ProxyUserName"); break;
            case "port without prefix":
                record.Port = other.Port;
                record.Password = record.Password!.Substring("bound:".Length);
                break;
            case "server password as proxy password": data["ProxyPassword"] = record.Password!; break;
        }
        await queue.Repository.SaveAsync(record);
        int connections = queue.Server.Connections;
        int proxied = queue.Proxy.Targets.Count;
        int authentications = queue.Server.Authentications;

        // More often than a failing message is tried before it leaves the queue.
        for (int run = 0; run <= Limit; run++) await queue.ProcessAsync(configured);

        Assert.Equal(connections, queue.Server.Connections);
        Assert.Equal(proxied, queue.Proxy.Targets.Count);
        Assert.Equal(authentications, queue.Server.Authentications);
        Assert.Equal(0, other.Connections);
        PendingMessageRecord? kept = await queue.Repository.GetByMessageIdAsync(record.MessageId);
        Assert.NotNull(kept);
        Assert.Equal(record.AttemptCount, kept!.AttemptCount);
        Assert.Null(kept.DeliveryUnknownAt);
        Assert.Equal(record.Password, kept.Password);
        var refusals = queue.Warnings.Where(warning => warning.Contains("stays in the queue")).ToList();
        Assert.NotEmpty(refusals);
        Assert.All(refusals, warning => Assert.Contains("settings in its record were changed", warning));
        Assert.All(queue.Warnings, warning => Assert.DoesNotContain("secret", warning));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task AnUnchangedRecordIsSentWithItsPasswords(bool configured, bool proxy) {
        await using var queue = new Queue();
        PendingMessageRecord record = await queue.AddAsync(proxy);

        await queue.ProcessAsync(configured);

        Assert.Null(await queue.Repository.GetByMessageIdAsync(record.MessageId));
        Assert.Equal(1, queue.Server.Accepted);
        Assert.Equal("user:server-secret", queue.Server.Credentials.Last());
        if (proxy) Assert.Equal("relay:proxy-secret", queue.Proxy.Credentials.Last());
        Assert.Empty(queue.Warnings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RecordsOfEarlierVersionsAreSentWithOneWarning(bool configured) {
        await using var queue = new Queue();
        for (int index = 0; index < 2; index++) {
            PendingMessageRecord record = await queue.AddAsync(proxy: true);
            record.Password = CredentialProtection.Default.Protect("server-secret");
            // Before passwords were protected, they were only encoded.
            record.ProviderData["ProxyPassword"] = Convert.ToBase64String(Encoding.UTF8.GetBytes("proxy-secret"));
            await queue.Repository.SaveAsync(record);
        }

        await queue.ProcessAsync(configured);

        Assert.Equal(2, queue.Server.Accepted);
        Assert.Equal("user:server-secret", queue.Server.Credentials.Last());
        Assert.Equal("relay:proxy-secret", queue.Proxy.Credentials.Last());
        Assert.Contains("queued by an earlier version", Assert.Single(queue.Warnings));
    }

    [Fact]
    public async Task ACustomProtectorProtectsTheSettingsToo() {
        await using var queue = new Queue();
        PendingMessageRecord record = await queue.AddAsync(proxy: false);
        var protector = new ReversingProtector();
        record.Password = PendingSmtpSecret.Protect(record, PendingSmtpSecret.Server, "server-secret", protector);
        await queue.Repository.SaveAsync(record);
        int connections = queue.Server.Connections;
        int port = record.Port!.Value;
        record.Port = 1;
        Assert.ThrowsAny<InvalidOperationException>(() => record.UnprotectPassword(protector));
        record.Port = port;

        await queue.ProcessAsync(configured: false, protector);

        Assert.Equal(connections + 1, queue.Server.Connections);
        Assert.Equal("user:server-secret", queue.Server.Credentials.Last());
    }

    [Fact]
    public async Task AQueuedPasswordIsNoApiKey() {
        await using var queue = new Queue();
        PendingMessageRecord record = await queue.AddAsync(proxy: false);
        int requests = 0;
        using var client = new System.Net.Http.HttpClient(new CountingHandler(() => requests++));
        var message = new PendingMessageRecord { MessageId = "moved", Provider = EmailProvider.SendGrid };
        message.ProviderData["MessageJson"] = "{}";
        message.ProviderData["ApiKeyProtected"] = record.Password!.Substring("bound:".Length);

        await Assert.ThrowsAsync<CredentialProtectionException>(() => new SendGridPendingMessageSender(client).SendAsync(message, CancellationToken.None));

        Assert.Equal(0, requests);
    }

    private sealed class Queue : IAsyncDisposable {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "mailozaurr-queue-" + Guid.NewGuid().ToString("N"));

        internal Queue() => Repository = new FilePendingMessageRepository(new PendingMessageRepositoryOptions { DirectoryPath = directory });

        internal LoopbackSmtpServer Server { get; } = new(authenticationCode: 235);
        internal LoopbackProxyServer Proxy { get; } = new();
        internal FilePendingMessageRepository Repository { get; }
        internal List<string> Warnings { get; } = new();

        /// <summary>The server refuses the message once, so it is queued.</summary>
        internal async Task<PendingMessageRecord> AddAsync(bool proxy) {
            Server.ContentCode = 451;
            string id = Guid.NewGuid().ToString("N") + "@example.test";
            var smtp = new Smtp { PendingMessageRepository = Repository, RetryCount = 0, From = "a@example.test", To = new object[] { "b@example.test" }, Subject = "s", TextBody = "body" };
            if (proxy) smtp.Proxy = MailProxyOptions.Parse($"socks5://127.0.0.1:{Proxy.Port}", new NetworkCredential("relay", "proxy-secret"));
            smtp.CreateMessage();
            smtp.Message.MessageId = id;
            Assert.True((await smtp.ConnectAsync("127.0.0.1", Server.Port, SecureSocketOptions.None)).Status);
            Assert.True((await smtp.AuthenticateAsync(new NetworkCredential("user", "server-secret"))).Status);
            var result = await smtp.SendAsync();
            smtp.Dispose();
            Assert.True(result.Queued, result.Error);
            Server.ContentCode = 250;
            await foreach (var record in Repository.GetAllAsync()) {
                if (record.MimeMessage.Length > 0 && Encoding.UTF8.GetString(Convert.FromBase64String(record.MimeMessage)).Contains(id)) return record;
            }
            throw new InvalidOperationException("The message was not queued.");
        }

        internal async Task ProcessAsync(bool configured, ICredentialProtector? protector = null) {
            if (configured) {
                var log = new LogCollector();
                var smtp = new Smtp { PendingMessageRepository = Repository, LogCollector = log, RetryDelayMilliseconds = 0 };
                await smtp.ProcessPendingMessagesAsync();
                smtp.Dispose();
                Warnings.AddRange(log.Logs.Select(entry => entry.Message).Where(message => message.Contains("queue")));
                return;
            }
            var logger = new InternalLogger();
            logger.OnWarningMessage += (_, args) => Warnings.Add(args.Message);
            var sender = new SmtpPendingMessageSender(credentialProtector: protector);
            await new PendingMessageProcessor(Repository,
                new PendingMessageSenderFactory(new[] { new KeyValuePair<EmailProvider, IPendingMessageSender>(EmailProvider.None, sender) }),
                retryDelaySelector: _ => TimeSpan.Zero, maxRetryAttempts: Limit, logger: logger).ProcessAsync();
        }

        public async ValueTask DisposeAsync() {
            await Server.DisposeAsync();
            await Proxy.DisposeAsync();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class CountingHandler(Action count) : System.Net.Http.HttpMessageHandler {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken cancellationToken) {
            count();
            return Task.FromResult(new System.Net.Http.HttpResponseMessage(HttpStatusCode.Accepted));
        }
    }

    private sealed class ReversingProtector : ICredentialProtector {
        public string Protect(string plainText) => new(plainText.Reverse().ToArray());
        public string Unprotect(string protectedData) => Protect(protectedData);
    }
}
