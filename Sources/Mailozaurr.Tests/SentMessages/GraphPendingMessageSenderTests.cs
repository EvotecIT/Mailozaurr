using MimeKit;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;

namespace Mailozaurr.Tests.SentMessages;

public sealed class GraphPendingMessageSenderTests {
    private sealed class TestHandler : HttpMessageHandler {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public TestHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) {
            _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _handler(request, cancellationToken);
    }

    [Fact]
    public async Task SendAsync_UsesStoredAccessTokenAndUserId() {
        var requests = new List<HttpRequestMessage>();
        using var client = new HttpClient(new TestHandler((request, cancellationToken) => {
            requests.Add(request);

            if (request.RequestUri!.AbsoluteUri.EndsWith("/messages", StringComparison.OrdinalIgnoreCase)) {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created) {
                    Content = new StringContent("{\"id\":\"draft-1\"}", Encoding.UTF8, "application/json")
                });
            }

            if (request.RequestUri.AbsoluteUri.EndsWith("/send", StringComparison.OrdinalIgnoreCase)) {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted) {
                    Content = new StringContent(string.Empty, Encoding.UTF8, "text/plain")
                });
            }

            throw new InvalidOperationException("Unexpected Graph request: " + request.RequestUri);
        })) {
            BaseAddress = new Uri("https://graph.microsoft.com/v1.0/")
        };

        var sender = new GraphPendingMessageSender(credential => new GraphApiClient(client, credential: credential));
        var record = await CreateRecordAsync();
        record.ProviderData[GraphPendingMessageSender.UserIdKey] = "shared@example.com";
        record.ProviderData[GraphPendingMessageSender.UserNameKey] = "shared@example.com";
        record.ProviderData[GraphPendingMessageSender.AccessTokenProtectedKey] = CredentialProtection.Default.Protect("graph-token");
        record.ProviderData[GraphPendingMessageSender.ExpiresOnKey] = DateTimeOffset.UtcNow.AddHours(1).ToString("o", CultureInfo.InvariantCulture);

        await sender.SendAsync(record, CancellationToken.None);

        Assert.Equal(2, requests.Count);
        Assert.Equal("Bearer graph-token", requests[0].Headers.Authorization?.ToString());
        Assert.Contains("/users/shared%40example.com/messages", requests[0].RequestUri!.AbsoluteUri, StringComparison.Ordinal);
        Assert.Contains("/users/shared%40example.com/messages/draft-1/send", requests[1].RequestUri!.AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAsync_ReacquiresTokenWhenCredentialMetadataIsPresent() {
        var requests = new List<HttpRequestMessage>();
        using var client = new HttpClient(new TestHandler((request, cancellationToken) => {
            requests.Add(request);

            if (request.RequestUri!.AbsoluteUri.EndsWith("/messages", StringComparison.OrdinalIgnoreCase)) {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created) {
                    Content = new StringContent("{\"id\":\"draft-2\"}", Encoding.UTF8, "application/json")
                });
            }

            if (request.RequestUri.AbsoluteUri.EndsWith("/send", StringComparison.OrdinalIgnoreCase)) {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted) {
                    Content = new StringContent(string.Empty, Encoding.UTF8, "text/plain")
                });
            }

            throw new InvalidOperationException("Unexpected Graph request: " + request.RequestUri);
        })) {
            BaseAddress = new Uri("https://graph.microsoft.com/v1.0/")
        };

        GraphCredential? acquired = null;
        var sender = new GraphPendingMessageSender(
            credential => new GraphApiClient(client, credential: credential),
            (graphCredential, cancellationToken) => {
                acquired = graphCredential;
                return Task.FromResult("fresh-token");
            });

        var record = await CreateRecordAsync();
        record.ProviderData[GraphPendingMessageSender.UserIdKey] = "shared@example.com";
        record.ProviderData[GraphPendingMessageSender.UserNameKey] = "shared@example.com";
        record.ProviderData[GraphPendingMessageSender.AccessTokenProtectedKey] = CredentialProtection.Default.Protect("expired-token");
        record.ProviderData[GraphPendingMessageSender.ExpiresOnKey] = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("o", CultureInfo.InvariantCulture);
        record.ProviderData[GraphPendingMessageSender.ClientIdKey] = "client-id";
        record.ProviderData[GraphPendingMessageSender.TenantIdKey] = "tenant-id";
        record.ProviderData[GraphPendingMessageSender.ClientSecretProtectedKey] = CredentialProtection.Default.Protect("client-secret");

        await sender.SendAsync(record, CancellationToken.None);

        Assert.NotNull(acquired);
        Assert.Equal("client-id", acquired!.ClientId);
        Assert.Equal("tenant-id", acquired.DirectoryId);
        Assert.Equal("client-secret", acquired.ClientSecret);
        Assert.Equal("Bearer fresh-token", requests[0].Headers.Authorization?.ToString());
        // The next attempt signs in again, so neither the expired token nor the new one stays in the queue.
        Assert.DoesNotContain(GraphPendingMessageSender.AccessTokenProtectedKey, record.ProviderData.Keys);
        Assert.DoesNotContain(GraphPendingMessageSender.ExpiresOnKey, record.ProviderData.Keys);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Processor_HoldsUnknownSubmissionButRetriesFailureBeforeSend(bool failOnSubmission) {
        int drafts = 0;
        int sends = 0;
        bool recovered = false;
        using var client = new HttpClient(new TestHandler((request, _) => {
            if (request.RequestUri!.AbsolutePath.EndsWith("/messages", StringComparison.Ordinal)) {
                drafts++;
                if (!failOnSubmission && !recovered)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.GatewayTimeout));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created) {
                    Content = new StringContent("{\"id\":\"draft\"}")
                });
            }
            Assert.EndsWith("/messages/draft/send", request.RequestUri.AbsolutePath);
            sends++;
            return Task.FromResult(new HttpResponseMessage(recovered ? HttpStatusCode.Accepted : HttpStatusCode.GatewayTimeout));
        })) { BaseAddress = new Uri("https://graph.microsoft.com/v1.0/") };

        var sender = new GraphPendingMessageSender(credential => new GraphApiClient(client, credential: credential));
        var record = await CreateRecordAsync();
        record.ProviderData[GraphPendingMessageSender.UserIdKey] = "sender@example.com";
        record.ProviderData[GraphPendingMessageSender.AccessTokenKey] = "synthetic-token";
        string directory = Path.Combine(Path.GetTempPath(), "Mailozaurr-Graph-Queue-" + Guid.NewGuid().ToString("N"));
        try {
            var repository = new FilePendingMessageRepository(new PendingMessageRepositoryOptions { DirectoryPath = directory });
            await repository.SaveAsync(record, CancellationToken.None);
            var factory = new PendingMessageSenderFactory(new Dictionary<EmailProvider, IPendingMessageSender> { [EmailProvider.Graph] = sender });
            var processor = new PendingMessageProcessor(repository, factory, retryDelaySelector: _ => TimeSpan.Zero);
            await processor.ProcessAsync();
            var pending = await repository.GetByMessageIdAsync(record.MessageId, CancellationToken.None);
            Assert.NotNull(pending);
            Assert.Equal(failOnSubmission, pending.DeliveryUnknownAt.HasValue);

            recovered = true;
            await processor.ProcessAsync();
            Assert.Equal(failOnSubmission ? 1 : 2, drafts);
            Assert.Equal(1, sends);
            var remaining = await repository.GetByMessageIdAsync(record.MessageId, CancellationToken.None);
            if (failOnSubmission) {
                Assert.NotNull(remaining);
                Assert.Equal(pending.DeliveryUnknownAt, remaining.DeliveryUnknownAt);
            } else {
                Assert.Null(remaining);
            }
        } finally {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task<PendingMessageRecord> CreateRecordAsync() {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse("sender@example.com"));
        message.To.Add(MailboxAddress.Parse("recipient@example.com"));
        message.Subject = "queued-graph";
        message.Body = new TextPart("plain") { Text = "body" };

        using var stream = new MemoryStream();
        await message.WriteToAsync(stream);

        return new PendingMessageRecord {
            Provider = EmailProvider.Graph,
            MessageId = Guid.NewGuid().ToString("N"),
            Timestamp = DateTimeOffset.UtcNow.AddMinutes(-10),
            NextAttemptAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            MimeMessage = Convert.ToBase64String(stream.ToArray())
        };
    }
}
