using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;

namespace Mailozaurr.Tests.SentMessages;

/// <summary>Sends a queued message from a queue on disk and checks where its API key went, or that it stayed.</summary>
internal static class PendingMessageEndpointProof {
    private const int Limit = 2;

    internal static async Task AssertAsync(EmailProvider provider, Func<HttpClient, IPendingMessageSender> createSender, string? recorded, string? expected,
        Action<PendingMessageRecord>? change = null) {
        string directory = Path.Combine(Path.GetTempPath(), "mailozaurr-queue-" + Guid.NewGuid().ToString("N"));
        try {
            var requests = new List<string>();
            using var client = new HttpClient(new Handler(request => requests.Add(request.RequestUri!.AbsoluteUri)));
            var repository = new FilePendingMessageRepository(new PendingMessageRepositoryOptions { DirectoryPath = directory });
            DateTimeOffset now = DateTimeOffset.UtcNow;
            var record = new PendingMessageRecord { MessageId = "queued", Provider = provider, Timestamp = now, NextAttemptAt = now,
                MimeMessage = Convert.ToBase64String(Encoding.ASCII.GetBytes("From: a@example.test\r\nTo: b@example.test\r\nSubject: s\r\n\r\nbody\r\n")) };
            record.ProviderData["MessageJson"] = "{}";
            record.ProviderData["Domain"] = "example.com";
            record.ProviderData["ApiKey"] = record.ProviderData["AccessKeyId"] = record.ProviderData["SecretAccessKey"] = "synthetic-key";
            if (recorded != null) record.ProviderData["Endpoint"] = recorded;
            change?.Invoke(record);
            await repository.SaveAsync(record);
            var warnings = new List<string>();
            var logger = new InternalLogger();
            logger.OnWarningMessage += (_, args) => warnings.Add(args.Message);
            var processor = new PendingMessageProcessor(repository,
                new PendingMessageSenderFactory(new[] { new KeyValuePair<EmailProvider, IPendingMessageSender>(provider, createSender(client)) }),
                retryDelaySelector: _ => TimeSpan.Zero, maxRetryAttempts: Limit, logger: logger);

            // More often than a failing message is tried before it leaves the queue.
            for (int run = 0; run <= Limit; run++) await processor.ProcessAsync();

            PendingMessageRecord? kept = await repository.GetByMessageIdAsync("queued");
            if (expected == null) {
                Assert.Empty(requests);
                Assert.NotNull(kept);
                Assert.Equal(record.ProviderData, kept!.ProviderData);
                Assert.Equal(Limit + 1, warnings.Count);
                Assert.All(warnings, warning => Assert.Contains("stays in the queue", warning));
                Assert.All(warnings, warning => Assert.DoesNotContain("synthetic-key", warning));
            } else {
                Assert.Equal(expected, Assert.Single(requests));
                Assert.Null(kept);
            }
        } finally {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class Handler(Action<HttpRequestMessage> record) : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            record(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent(string.Empty) });
        }
    }
}
