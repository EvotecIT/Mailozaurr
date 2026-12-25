using Mailozaurr;
using System.Net;
using System.Net.Http;

namespace Mailozaurr.Tests;

public sealed class ApplicationGraphMailSendHandlerTests {
    [Fact]
    public async Task HandlerUsesInjectedSendDelegate() {
        var handler = new GraphMailSendHandler(
            new FakeGraphSessionFactory(),
            sendAsync: (session, profile, request, message, cancellationToken) => {
                Assert.Equal("sender@example.com", message.From.Mailboxes.First().Address);
                Assert.Equal("alice@example.com", message.To.Mailboxes.First().Address);
                Assert.Equal("Hello Graph", message.Subject);
                return Task.FromResult(new GraphMessage {
                    Id = "graph-123"
                });
            });

        var result = await handler.SendAsync(
            new MailProfile {
                Id = "work-graph",
                DisplayName = "Work Graph",
                Kind = MailProfileKind.Graph,
                DefaultSender = "sender@example.com",
                DefaultMailbox = "user@example.com"
            },
            new SendMessageRequest {
                ProfileId = "work-graph",
                Message = new DraftMessage {
                    Subject = "Hello Graph",
                    TextBody = "hello",
                    To = {
                        new MessageRecipient { Address = "alice@example.com" }
                    }
                }
            });

        Assert.True(result.Succeeded);
        Assert.False(result.Queued);
        Assert.Equal("work-graph", result.ProfileId);
        Assert.Equal(MailProfileKind.Graph, result.ProfileKind);
        Assert.Equal("graph-123", result.ProviderMessageId);
        Assert.NotNull(result.QueueMessageId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandlerQueuesPreparationFailureButDoesNotQueueUnknownDelivery(bool failOnSubmission) {
        using var http = new HttpClient(new DraftFailureHandler(failOnSubmission)) {
            BaseAddress = new Uri("https://graph.microsoft.com/v1.0/")
        };
        var repository = new FilePendingMessageRepository(new PendingMessageRepositoryOptions {
            DirectoryPath = CreateTemporaryDirectory()
        });
        var handler = new GraphMailSendHandler(
            new FakeGraphSessionFactory(http),
            pendingMessageRepository: repository);

        var result = await handler.SendAsync(
            new MailProfile {
                Id = "work-graph",
                DisplayName = "Work Graph",
                Kind = MailProfileKind.Graph,
                DefaultSender = "sender@example.com",
                DefaultMailbox = "user@example.com"
            },
            new SendMessageRequest {
                ProfileId = "work-graph",
                QueueOnFailure = true,
                Message = new DraftMessage {
                    Subject = "Hello Graph",
                    TextBody = "hello",
                    To = {
                        new MessageRecipient { Address = "alice@example.com" }
                    }
                }
            });

        Assert.Equal(!failOnSubmission, result.Succeeded);
        Assert.Equal(!failOnSubmission, result.Queued);
        Assert.Equal(failOnSubmission, result.DeliveryUnknown);
        if (failOnSubmission) {
            Assert.Null(result.QueueMessageId);
            await using var entries = repository.GetAllAsync(CancellationToken.None).GetAsyncEnumerator();
            Assert.False(await entries.MoveNextAsync());
            return;
        }
        Assert.NotNull(result.QueueMessageId);
        var queued = await repository.GetByMessageIdAsync(result.QueueMessageId!, CancellationToken.None);
        Assert.NotNull(queued);
        Assert.Equal(EmailProvider.Graph, queued!.Provider);
        Assert.Equal("user@example.com", queued.ProviderData[GraphPendingMessageSender.UserIdKey]);
    }

    [Fact]
    public async Task HandlerQueuesScheduledSendRequests() {
        var repository = new FilePendingMessageRepository(new PendingMessageRepositoryOptions {
            DirectoryPath = CreateTemporaryDirectory()
        });
        var handler = new GraphMailSendHandler(
            new FakeGraphSessionFactory(),
            pendingMessageRepository: repository,
            sendAsync: (session, profile, request, message, cancellationToken) => Task.FromResult(new GraphMessage {
                Id = "graph-123"
            }));

        var scheduledFor = DateTimeOffset.UtcNow.AddMinutes(15);
        var result = await handler.SendAsync(
            new MailProfile {
                Id = "work-graph",
                DisplayName = "Work Graph",
                Kind = MailProfileKind.Graph,
                DefaultSender = "sender@example.com",
                DefaultMailbox = "user@example.com",
                Settings = new Dictionary<string, string> {
                    [MailProfileSettingsKeys.ClientId] = "client-id",
                    [MailProfileSettingsKeys.TenantId] = "tenant-id"
                }
            },
            new SendMessageRequest {
                ProfileId = "work-graph",
                NotBefore = scheduledFor,
                Message = new DraftMessage {
                    Subject = "Hello Graph",
                    TextBody = "hello",
                    To = {
                        new MessageRecipient { Address = "alice@example.com" }
                    }
                }
            });

        Assert.True(result.Succeeded);
        Assert.True(result.Queued);
        var queued = await repository.GetByMessageIdAsync(result.QueueMessageId!, CancellationToken.None);
        Assert.NotNull(queued);
        Assert.Equal(EmailProvider.Graph, queued!.Provider);
        Assert.Equal("tenant-id", queued.ProviderData[GraphPendingMessageSender.TenantIdKey]);
        Assert.True(queued.NextAttemptAt >= scheduledFor.ToUniversalTime().AddSeconds(-1));
    }

    [Fact]
    public async Task QueuedPreparedMessageIsSentAsMimeWithoutConversion() {
        var directory = CreateTemporaryDirectory();
        try {
            var repository = new FilePendingMessageRepository(new PendingMessageRepositoryOptions { DirectoryPath = directory });
            var responses = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Accepted));
            using var http = new HttpClient(responses) { BaseAddress = new Uri("https://graph.microsoft.com/v1.0/") };
            var message = MimeKit.MimeMessage.Load(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(
                "From: sender@example.com\r\nTo: alice@example.com\r\nSubject: Invitation\r\nMIME-Version: 1.0\r\n" +
                "Content-Type: text/calendar; method=REQUEST\r\n\r\nBEGIN:VCALENDAR\r\nEND:VCALENDAR\r\n")));

            var result = await new GraphMailSendHandler(new FakeGraphSessionFactory(http), pendingMessageRepository: repository).SendAsync(
                new MailProfile { Id = "work-graph", DisplayName = "Work Graph", Kind = MailProfileKind.Graph, DefaultMailbox = "user@example.com" },
                new SendMessageRequest { ProfileId = "work-graph", NotBefore = DateTimeOffset.UtcNow.AddMinutes(15), PreparedMessage = PreparedMessage.FromMimeMessage(message) });
            Assert.True(result.Queued, result.Message);
            Assert.Empty(responses.Requests);
            var queued = await repository.GetByMessageIdAsync(result.QueueMessageId!, CancellationToken.None);
            await new GraphPendingMessageSender(credential => new GraphApiClient(http, credential: credential)).SendAsync(queued!, CancellationToken.None);

            var request = Assert.Single(responses.Requests);
            Assert.EndsWith("/sendMail", request.RequestUri!.AbsoluteUri);
            var sent = System.Text.Encoding.ASCII.GetString(Convert.FromBase64String(await request.Content!.ReadAsStringAsync()));
            Assert.Contains("Content-Type: text/calendar; method=REQUEST\r\n", sent);
            Assert.EndsWith("\r\n\r\nBEGIN:VCALENDAR\r\nEND:VCALENDAR\r\n", sent);
        } finally {
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class DraftFailureHandler(bool failOnSubmission) : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            if (failOnSubmission && request.RequestUri!.AbsolutePath.EndsWith("/messages", StringComparison.Ordinal)) {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created) {
                    Content = new StringContent("{\"id\":\"draft\"}")
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.GatewayTimeout));
        }
    }

    private sealed class FakeGraphSessionFactory(HttpClient? http = null) : IGraphSessionFactory {
        public Task<GraphSession> ConnectAsync(MailProfile profile, CancellationToken cancellationToken = default) {
            var userId = profile.DefaultMailbox ?? "me";
            var credential = new OAuthCredential {
                UserName = userId,
                AccessToken = "token",
                ExpiresOn = DateTimeOffset.MaxValue
            };
            return Task.FromResult(new GraphSession(
                http == null ? new GraphApiClient(credential) : new GraphApiClient(http, credential: credential),
                userId,
                credential,
                new GraphCredential {
                    ClientId = "client-id",
                    DirectoryId = "tenant-id",
                    ClientSecret = "secret"
                }));
        }
    }

    private static string CreateTemporaryDirectory() {
        var directory = Path.Combine(Path.GetTempPath(), "Mailozaurr.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
