using System.Linq;
using System;
using MailKit;
using MimeKit;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Mailozaurr.Tests;

public sealed class SmtpPendingMessageTests {
    private sealed class FailClient : ClientSmtp {
        public override Task<MailKit.SendResult> SendAsync(MimeKit.FormatOptions options, MailKit.ISendRequest request, System.Threading.CancellationToken cancellationToken = default) {
            var message = request.Message;
            throw new Exception("fail");
        }
    }

    private sealed class AuthenticatedFailClient : ClientSmtp {
        public override bool IsAuthenticated => true;
        public override Task<MailKit.SendResult> SendAsync(MimeKit.FormatOptions options, MailKit.ISendRequest request, System.Threading.CancellationToken cancellationToken = default) =>
            throw new Exception("fail");
    }

    private sealed class SuccessClient : ClientSmtp {
        public override Task<MailKit.SendResult> SendAsync(MimeKit.FormatOptions options, MailKit.ISendRequest request, System.Threading.CancellationToken cancellationToken = default) {
            var message = request.Message;
            return Task.FromResult(new MailKit.SendResult(string.Empty, request.Message.To.Mailboxes.ToArray(), Array.Empty<MimeKit.MailboxAddress>()));
        }
    }

    private sealed class InMemoryPendingRepository : IPendingMessageRepository {
        public List<PendingMessageRecord> Saved { get; } = new();
        public List<string> Removed { get; } = new();

        public Task SaveAsync(PendingMessageRecord record, CancellationToken cancellationToken = default) {
            if (record.NextAttemptAt == default) {
                record.NextAttemptAt = DateTimeOffset.UtcNow;
            }
            var existing = Saved.FindIndex(r => r.MessageId == record.MessageId);
            if (existing >= 0) {
                Saved[existing] = record;
            } else {
                Saved.Add(record);
            }
            return Task.CompletedTask;
        }

        public Task<PendingMessageRecord?> TryAcquireLeaseAsync(
            string messageId,
            DateTimeOffset dueBeforeOrAt,
            DateTimeOffset leaseUntil,
            CancellationToken cancellationToken = default) {
            var record = Saved.FirstOrDefault(r => r.MessageId == messageId);
            if (record == null || record.NextAttemptAt > dueBeforeOrAt) {
                return Task.FromResult<PendingMessageRecord?>(null);
            }

            record.NextAttemptAt = leaseUntil;
            return Task.FromResult<PendingMessageRecord?>(record);
        }

        public Task<PendingMessageRecord?> GetByMessageIdAsync(string messageId, CancellationToken cancellationToken = default) =>
            Task.FromResult<PendingMessageRecord?>(Saved.FirstOrDefault(r => r.MessageId == messageId));

        public async IAsyncEnumerable<PendingMessageRecord> GetAllAsync([EnumeratorCancellation] CancellationToken cancellationToken = default) {
            var snapshot = Saved.ToList();
            foreach (var r in snapshot) {
                yield return r;
                await Task.Yield();
            }
        }

        public Task RemoveAsync(string messageId, CancellationToken cancellationToken = default) {
            Removed.Add(messageId);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemorySentRepository : ISentMessageRepository {
        public List<SentMessageRecord> Saved { get; } = new();

        public Task SaveAsync(SentMessageRecord record, CancellationToken cancellationToken = default) {
            Saved.Add(record);
            return Task.CompletedTask;
        }

        public Task<SentMessageRecord?> GetByMessageIdAsync(string messageId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SentMessageRecord?>(Saved.FirstOrDefault(r => r.MessageId == messageId));
    }

    private static void SetClient(Smtp smtp, ClientSmtp client) {
        var field = typeof(Smtp).GetField("<Client>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;
        field.SetValue(smtp, client);
    }

    private static PendingMessageRecord CreatePendingRecord(string messageId, EmailProvider provider) {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse("a@b.com"));
        message.To.Add(MailboxAddress.Parse("b@c.com"));
        message.Subject = $"queued-{messageId}";
        message.Body = new TextPart("plain") { Text = "body" };
        message.MessageId = messageId;

        using var ms = new MemoryStream();
        message.WriteTo(ms);

        return new PendingMessageRecord {
            MessageId = messageId,
            MimeMessage = Convert.ToBase64String(ms.ToArray()),
            Timestamp = DateTimeOffset.UtcNow,
            NextAttemptAt = DateTimeOffset.UtcNow,
            Provider = provider
        };
    }

    [Fact]
    public void PendingMessagesPathCreatesRepository() {
        var dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var smtp = new Smtp { PendingMessagesPath = dir };
        Assert.NotNull(smtp.PendingMessageRepository);
        var repo = Assert.IsType<FilePendingMessageRepository>(smtp.PendingMessageRepository);
        var field = typeof(FilePendingMessageRepository).GetField("filePath", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var expected = Path.Combine(dir, "pending.log");
        Assert.Equal(expected, (string)field.GetValue(repo)!);
    }

    [Fact]
    public async Task SendFailureQueuesMessage() {
        var repo = new InMemoryPendingRepository();
        var smtp = new Smtp { PendingMessageRepository = repo, RetryCount = 0 };
        SetClient(smtp, new FailClient());
        smtp.From = "a@b.com";
        smtp.To = new object[] { "b@c.com" };
        smtp.Subject = "test";
        smtp.TextBody = "body";
        smtp.CreateMessage();

        var result = await smtp.SendAsync();

        Assert.False(result.Status);
        Assert.True(result.Queued);
        Assert.NotNull(result.MessageId);
        Assert.Single(repo.Saved);
        Assert.Equal(result.MessageId, repo.Saved[0].MessageId);
        Assert.False(string.IsNullOrWhiteSpace(repo.Saved[0].MimeMessage));
    }

    [Fact]
    public async Task SendFailure_WithAnAccessToken_IsReportedInsteadOfQueued() {
        var repo = new InMemoryPendingRepository();
        var smtp = new Smtp { PendingMessageRepository = repo, RetryCount = 0 };
        SetClient(smtp, new FailClient());
        smtp.ConfigureAuthentication(new System.Net.NetworkCredential("a@b.com", "access-token"), ProtocolAuthMode.OAuth2);
        smtp.From = "a@b.com";
        smtp.To = new object[] { "b@c.com" };
        smtp.Subject = "test";
        smtp.TextBody = "body";
        smtp.CreateMessage();

        var result = await smtp.SendAsync();

        Assert.False(result.Queued);
        Assert.Empty(repo.Saved);
        Assert.StartsWith("fail", result.Error);
        Assert.Contains("not queued", result.Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefusedTokenSignIn_LeavesThePasswordConnectionAsItWas(bool asynchronous) {
        var repo = new InMemoryPendingRepository();
        var smtp = new Smtp { PendingMessageRepository = repo, RetryCount = 0 };
        SetClient(smtp, new AuthenticatedFailClient());
        smtp.ConfigureAuthentication(new System.Net.NetworkCredential("a@b.com", "password"));
        smtp.From = "a@b.com";
        smtp.To = new object[] { "b@c.com" };
        smtp.Subject = "test";
        smtp.CreateMessage();
        var token = new System.Net.NetworkCredential("other@b.com", "access-token");

        var refused = asynchronous ? await smtp.AuthenticateAsync(token, isOAuth: true) : smtp.Authenticate(token, isOAuth: true);
        var result = await smtp.SendAsync();

        Assert.False(refused.Status);
        Assert.True(result.Queued);
        Assert.Equal("a@b.com", repo.Saved[0].UserName);
        Assert.Equal("password", CredentialProtection.UnprotectWithFallback(repo.Saved[0].Password));
    }

    [Fact]
    public async Task QueuedMessagePasswordIsEncrypted() {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            return;
        }
        var repo = new InMemoryPendingRepository();
        var smtp = new Smtp { PendingMessageRepository = repo, RetryCount = 0 };
        SetClient(smtp, new FailClient());
        smtp.From = "a@b.com";
        smtp.To = new object[] { "b@c.com" };
        smtp.Subject = "test";
        smtp.TextBody = "body";
        smtp.CreateMessage();
        smtp.Authenticate("user", "secret", false);

        await smtp.SendAsync();

        var record = Assert.Single(repo.Saved);
        Assert.NotEqual("secret", record.Password);
        var bytes = Convert.FromBase64String(record.Password!);
        var decrypted = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
        Assert.Equal("secret", Encoding.UTF8.GetString(decrypted));
    }

    [Fact]
    public async Task PreparedMessageIsQueuedOnceForEachSubmission() {
        var repo = new InMemoryPendingRepository();
        var message = new MimeMessage { MessageId = "same@example.test", Subject = "test", Body = new TextPart("plain") { Text = "body" } };
        message.From.Add(MailboxAddress.Parse("a@example.test"));
        var prepared = PreparedMessage.FromMimeMessage(message);
        async Task<SmtpResult> SendAsync(string recipient, ClientSmtp client, int times = 1) {
            var smtp = new Smtp { PendingMessageRepository = repo, RetryCount = 0 };
            SetClient(smtp, client);
            smtp.UseMessage(prepared.WithOverrides(new PreparedMessageOverrides { To = new[] { MailboxAddress.Parse(recipient) } }));
            SmtpResult result;
            do result = await smtp.SendAsync(); while (--times > 0);
            return result;
        }

        var first = await SendAsync("one@example.test", new FailClient(), times: 2);
        var second = await SendAsync("two@example.test", new FailClient());
        var delivered = await SendAsync("three@example.test", new SuccessClient());

        Assert.True(first.Queued && second.Queued && delivered.Status);
        Assert.Equal(new[] { first.MessageId, second.MessageId }, repo.Saved.Select(record => record.MessageId));
        Assert.Equal(new[] { "one@example.test", "two@example.test" }, repo.Saved.Select(record =>
            MimeMessage.Load(new MemoryStream(Convert.FromBase64String(record.MimeMessage))).To.Mailboxes.Single().Address));
        // The delivered message does not take the queued ones with it.
        Assert.DoesNotContain(repo.Removed, id => id == first.MessageId || id == second.MessageId);
        Assert.Equal("same@example.test", delivered.MessageId);
    }

    [Fact]
    public async Task SuccessfulSendRemovesQueuedMessage() {
        var repo = new InMemoryPendingRepository();
        var smtp = new Smtp { PendingMessageRepository = repo };
        SetClient(smtp, new SuccessClient());
        smtp.From = "a@b.com";
        smtp.To = new object[] { "b@c.com" };
        smtp.Subject = "test";
        smtp.TextBody = "body";
        smtp.CreateMessage();
        smtp.Message.MessageId = "msg-1";

        var result = await smtp.SendAsync();

        Assert.True(result.Status);
        Assert.False(result.Queued);
        Assert.Single(repo.Removed);
        Assert.Equal("msg-1", repo.Removed[0]);
    }

    [Fact]
    public async Task ProcessPendingMessages_SendsAndLogs() {
        var pending = new InMemoryPendingRepository();
        var sent = new InMemorySentRepository();
        var smtp = new Smtp { PendingMessageRepository = pending, SentMessageRepository = sent };
        SetClient(smtp, new SuccessClient());

        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse("a@b.com"));
        message.To.Add(MailboxAddress.Parse("b@c.com"));
        message.Subject = "queued";
        message.Body = new TextPart("plain") { Text = "body" };
        message.MessageId = "msg-1";
        using (var ms = new MemoryStream()) {
            await message.WriteToAsync(ms);
            var record = new PendingMessageRecord {
                MessageId = "msg-1",
                MimeMessage = Convert.ToBase64String(ms.ToArray()),
                Timestamp = DateTimeOffset.UtcNow
            };
            await pending.SaveAsync(record);
        }

        await smtp.ProcessPendingMessagesAsync();

        Assert.Single(pending.Removed);
        Assert.Equal("msg-1", pending.Removed[0]);
        Assert.Single(sent.Saved);
        Assert.Equal("msg-1", sent.Saved[0].MessageId);
    }

    [Fact]
    public async Task ProcessPendingMessages_StoresNormalizedRecipientAddressesInSentLog() {
        var pending = new InMemoryPendingRepository();
        var sent = new InMemorySentRepository();
        var smtp = new Smtp { PendingMessageRepository = pending, SentMessageRepository = sent };
        SetClient(smtp, new SuccessClient());

        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse("sender@example.com"));
        message.To.Add(new MailboxAddress("Doe, Jane", "jane@example.com"));
        message.To.Add(new MailboxAddress("John Smith", "john@example.com"));
        message.Subject = "queued";
        message.Body = new TextPart("plain") { Text = "body" };
        message.MessageId = "msg-normalized";
        using (var ms = new MemoryStream()) {
            await message.WriteToAsync(ms);
            await pending.SaveAsync(new PendingMessageRecord {
                MessageId = "msg-normalized",
                MimeMessage = Convert.ToBase64String(ms.ToArray()),
                Timestamp = DateTimeOffset.UtcNow
            });
        }

        await smtp.ProcessPendingMessagesAsync();

        var record = Assert.Single(sent.Saved);
        Assert.Equal("jane@example.com,john@example.com", record.Recipients);
    }

    [Fact]
    public async Task ProcessPendingMessages_FailedSendRetainsMessage() {
        var pending = new InMemoryPendingRepository();
        var sent = new InMemorySentRepository();
        var smtp = new Smtp { PendingMessageRepository = pending, SentMessageRepository = sent };
        SetClient(smtp, new FailClient());

        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse("a@b.com"));
        message.To.Add(MailboxAddress.Parse("b@c.com"));
        message.Subject = "queued";
        message.Body = new TextPart("plain") { Text = "body" };
        message.MessageId = "msg-2";
        using (var ms = new MemoryStream()) {
            await message.WriteToAsync(ms);
            var record = new PendingMessageRecord {
                MessageId = "msg-2",
                MimeMessage = Convert.ToBase64String(ms.ToArray()),
                Timestamp = DateTimeOffset.UtcNow
            };
            await pending.SaveAsync(record);
        }

        await smtp.ProcessPendingMessagesAsync();

        Assert.Empty(pending.Removed);
        Assert.Empty(sent.Saved);
    }

    [Fact]
    public async Task ProcessPendingMessages_SkipsFutureNextAttempt() {
        var pending = new InMemoryPendingRepository();
        var sent = new InMemorySentRepository();
        var smtp = new Smtp { PendingMessageRepository = pending, SentMessageRepository = sent };
        SetClient(smtp, new SuccessClient());

        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse("a@b.com"));
        message.To.Add(MailboxAddress.Parse("b@c.com"));
        message.Subject = "queued";
        message.Body = new TextPart("plain") { Text = "body" };
        message.MessageId = "msg-3";
        using (var ms = new MemoryStream()) {
            await message.WriteToAsync(ms);
            var record = new PendingMessageRecord {
                MessageId = "msg-3",
                MimeMessage = Convert.ToBase64String(ms.ToArray()),
                Timestamp = DateTimeOffset.UtcNow,
                NextAttemptAt = DateTimeOffset.UtcNow.AddDays(1)
            };
            await pending.SaveAsync(record);
        }

        await smtp.ProcessPendingMessagesAsync();

        Assert.Empty(sent.Saved);
        Assert.Empty(pending.Removed);
    }

    [Fact]
    public async Task ProcessPendingMessages_SendsWhenNextAttemptReached() {
        var pending = new InMemoryPendingRepository();
        var sent = new InMemorySentRepository();
        var smtp = new Smtp { PendingMessageRepository = pending, SentMessageRepository = sent };
        SetClient(smtp, new SuccessClient());

        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse("a@b.com"));
        message.To.Add(MailboxAddress.Parse("b@c.com"));
        message.Subject = "queued";
        message.Body = new TextPart("plain") { Text = "body" };
        message.MessageId = "msg-4";
        using (var ms = new MemoryStream()) {
            await message.WriteToAsync(ms);
            var record = new PendingMessageRecord {
                MessageId = "msg-4",
                MimeMessage = Convert.ToBase64String(ms.ToArray()),
                Timestamp = DateTimeOffset.UtcNow,
                NextAttemptAt = DateTimeOffset.UtcNow.AddDays(1)
            };
            await pending.SaveAsync(record);
        }

        await smtp.ProcessPendingMessagesAsync();
        Assert.Empty(sent.Saved);

        var existing = await pending.GetByMessageIdAsync("msg-4");
        Assert.NotNull(existing);
        existing!.NextAttemptAt = DateTimeOffset.UtcNow;
        await pending.SaveAsync(existing);

        await smtp.ProcessPendingMessagesAsync();

        Assert.Single(sent.Saved);
        Assert.Equal("msg-4", sent.Saved[0].MessageId);
        Assert.Single(pending.Removed);
        Assert.Equal("msg-4", pending.Removed[0]);
    }

    [Fact]
    public async Task ProcessPendingMessages_SkipsRecordsForOtherProviders() {
        var pending = new InMemoryPendingRepository();
        var sent = new InMemorySentRepository();
        var smtp = new Smtp { PendingMessageRepository = pending, SentMessageRepository = sent };
        SetClient(smtp, new SuccessClient());

        var smtpRecord = CreatePendingRecord("msg-smtp", EmailProvider.None);
        var gmailRecord = CreatePendingRecord("msg-gmail", EmailProvider.Gmail);

        await pending.SaveAsync(smtpRecord);
        await pending.SaveAsync(gmailRecord);

        var expectedNextAttempt = gmailRecord.NextAttemptAt;

        await smtp.ProcessPendingMessagesAsync();

        Assert.Single(pending.Removed);
        Assert.Equal("msg-smtp", pending.Removed[0]);
        Assert.DoesNotContain("msg-gmail", pending.Removed);
        Assert.Equal(expectedNextAttempt, gmailRecord.NextAttemptAt);
        var sentRecord = Assert.Single(sent.Saved);
        Assert.Equal("msg-smtp", sentRecord.MessageId);
    }

    [Fact]
    public async Task SaveMessageAsync_WritesMessageToFile() {
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var path = Path.Combine(tempDir, "message.eml");
        var smtp = new Smtp();

        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse("async@from.com"));
        message.To.Add(MailboxAddress.Parse("async@to.com"));
        message.Subject = "async-save";
        message.Body = new TextPart("plain") { Text = "body" };
        message.MessageId = $"async-{Guid.NewGuid():N}";
        smtp.Message = message;

        try {
            await smtp.SaveMessageAsync(path);

            Assert.True(File.Exists(path));
            using var stream = File.OpenRead(path);
            var loaded = await MimeMessage.LoadAsync(stream);
            Assert.Equal(message.MessageId, loaded.MessageId);
            var body = Assert.IsType<TextPart>(loaded.Body);
            Assert.Equal("body", body.Text.TrimEnd('\r', '\n'));
        } finally {
            if (Directory.Exists(tempDir)) {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public async Task SaveMessageAsync_RespectsCancellation() {
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var path = Path.Combine(tempDir, "message.eml");
        var smtp = new Smtp();

        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse("async@from.com"));
        message.To.Add(MailboxAddress.Parse("async@to.com"));
        message.Subject = "async-cancel";
        message.Body = new TextPart("plain") { Text = "body" };
        smtp.Message = message;

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        try {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => smtp.SaveMessageAsync(path, cts.Token));

            if (File.Exists(path)) {
                var info = new FileInfo(path);
                Assert.Equal(0, info.Length);
            }
        } finally {
            if (Directory.Exists(tempDir)) {
                Directory.Delete(tempDir, true);
            }
        }
    }
}
