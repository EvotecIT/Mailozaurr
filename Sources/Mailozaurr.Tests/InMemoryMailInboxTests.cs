using System.Text;

namespace Mailozaurr.Tests;

public sealed class InMemoryMailInboxTests {
    [Fact]
    public async Task ApplicationSendIsCapturedWithEnvelopeMimeAndAttachments() {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "report");
        try {
            var inbox = new InMemoryMailInbox();
            var profiles = new InMemoryMailProfileStore();
            await profiles.SaveAsync(Profile("smtp"));
            var application = new MailApplicationBuilder()
                .UseProfileStore(profiles)
                .UseSecretStore(new InMemoryMailSecretStore())
                .UseInMemoryInbox(inbox)
                .UseQueueService(new PendingMailQueueService(new FilePendingMessageRepository(new PendingMessageRepositoryOptions { DirectoryPath = path + ".queue" })))
                .Build();
            var draft = Draft("to@example.test");
            draft.Bcc.Add(new MessageRecipient { Address = "hidden@example.test" });
            draft.Attachments.Add(new DraftAttachment { Path = path, FileName = "report.txt", ContentType = "text/plain" });

            var result = await application.Send.SendAsync(new SendMessageRequest { ProfileId = "smtp", Message = draft });

            Assert.True(result.Succeeded, result.Message);
            var message = Assert.Single(inbox.Messages);
            Assert.Equal(result.ProviderMessageId, message.MessageId);
            Assert.Equal("sender@example.test", message.Sender);
            Assert.Equal(new[] { "to@example.test", "hidden@example.test" }, message.DeliveredTo);
            Assert.Equal("Body", message.TextBody);
            var attachment = Assert.Single(message.Attachments);
            Assert.Equal("report.txt", attachment.FileName);
            Assert.Equal("report", Encoding.UTF8.GetString(attachment.GetContent()));
            Assert.DoesNotContain("hidden@example.test", Encoding.UTF8.GetString(message.GetMime()));
            Assert.Equal("Subject", message.OpenMessage().Subject);
            // Queued messages would go to their real providers.
            await Assert.ThrowsAsync<NotSupportedException>(() => application.Queue.ProcessAsync());
        } finally {
            File.Delete(path);
        }
    }

    [Fact]
    public void HandlerThatWouldBypassTheInboxIsRefused() {
        // The inbox has no handler for IMAP profiles, so this one would send for real.
        var builder = new MailApplicationBuilder().UseInMemoryInbox(new InMemoryMailInbox());

        Assert.Throws<InvalidOperationException>(() => builder.AddSendHandler(new InMemoryMailInbox().CreateSendHandler(MailProfileKind.Imap)));
    }

    [Fact]
    public async Task JmapMessageCanLeaveTheSenderToTheIdentity() {
        var inbox = new InMemoryMailInbox();
        var configuration = Configuration(retries: 0, "first");
        configuration.Profiles["first"] = new() {
            Profile = new() { Id = "first", DisplayName = "first", Kind = MailProfileKind.Jmap, Settings = new() {
                [MailProfileSettingsKeys.JmapSessionUrl] = "https://mail.example.test/session",
                [MailProfileSettingsKeys.JmapIdentityId] = "i1"
            } },
            Credentials = new() { [MailSecretNames.AccessToken] = new("test", "token") }
        };
        using var engine = inbox.CreateDeliveryEngine(configuration);

        Assert.True((await engine.SendAsync("alerts", Draft("to@example.test"))).Accepted);
        Assert.Null(Assert.Single(inbox.Messages).Sender);
    }

    [Fact]
    public async Task ThrottlingAndTimeoutsFollowTheRetryPolicy() {
        var inbox = new InMemoryMailInbox().Enqueue(InMemoryMailResponse.Throttle(), InMemoryMailResponse.TimeOut());
        using var engine = inbox.CreateDeliveryEngine(Configuration(retries: 2, "first"));

        var result = await engine.SendAsync("alerts", Draft("to@example.test"));

        Assert.True(result.Accepted);
        Assert.Equal(3, result.Attempts.Count);
        Assert.Equal(
            new[] { InMemoryMailOutcome.Throttled, InMemoryMailOutcome.TimedOut, InMemoryMailOutcome.Accepted },
            inbox.Submissions.Select(submission => submission.Outcome));
        Assert.Single(inbox.Messages);
    }

    [Fact]
    public async Task RejectionMovesToTheNextProfileWithoutRetrying() {
        var inbox = new InMemoryMailInbox().Enqueue(InMemoryMailResponse.Reject());
        using var engine = inbox.CreateDeliveryEngine(Configuration(retries: 3, "first", "second"));

        var result = await engine.SendAsync("alerts", Draft("to@example.test"));

        Assert.True(result.Accepted);
        Assert.Equal(new[] { "first", "second" }, inbox.Submissions.Select(submission => submission.ProfileId));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task LostConfirmationStopsTheRoute(bool delivered, int messages) {
        var inbox = new InMemoryMailInbox().Enqueue(InMemoryMailResponse.LoseConfirmation(delivered));
        using var engine = inbox.CreateDeliveryEngine(Configuration(retries: 3, "first", "second"));

        var result = await engine.SendAsync("alerts", Draft("to@example.test"));

        Assert.False(result.Accepted);
        var attempt = Assert.Single(result.Attempts);
        Assert.Equal(MailDeliveryOutcome.Unconfirmed, attempt.Outcome);
        Assert.Equal(Assert.Single(inbox.Submissions).MessageId, attempt.ProviderMessageId);
        Assert.Equal(messages, inbox.Messages.Count);
    }

    [Fact]
    public async Task RejectedRecipientsCanFailTheMessageOrOnlyThemselves() {
        var inbox = new InMemoryMailInbox().RejectRecipient("Bad@example.test");
        var handler = inbox.CreateSendHandler(MailProfileKind.Smtp);
        var request = new SendMessageRequest { ProfileId = "smtp", Message = Draft("good@example.test", "bad@example.test") };

        var rejected = await handler.SendAsync(Profile("smtp"), request);
        inbox.Clear();
        inbox.Enqueue(InMemoryMailResponse.AcceptExcept("bad@example.test"));
        var partial = await handler.SendAsync(Profile("smtp"), request);

        Assert.False(rejected.Succeeded);
        Assert.Equal(new[] { "bad@example.test" }, rejected.RejectedRecipients);
        Assert.Empty(rejected.AcceptedRecipients);
        Assert.True(partial.Succeeded);
        Assert.Equal(new[] { "bad@example.test" }, partial.RejectedRecipients);
        Assert.Equal(new[] { "good@example.test" }, Assert.Single(inbox.Messages).DeliveredTo);
    }

    [Fact]
    public async Task RouteReportsRecipientsRefusedOnAnAcceptedMessage() {
        var inbox = new InMemoryMailInbox().Enqueue(InMemoryMailResponse.AcceptExcept("bad@example.test"));
        using var engine = inbox.CreateDeliveryEngine(Configuration(retries: 0, "first"));

        var result = await engine.SendAsync("alerts", Draft("good@example.test", "bad@example.test"));

        Assert.True(result.Accepted);
        Assert.Equal(new[] { "bad@example.test" }, Assert.Single(result.Attempts).RejectedRecipients);
    }

    private static MailProfile Profile(string id) => new() {
        Id = id,
        DisplayName = id,
        Kind = MailProfileKind.Smtp,
        DefaultSender = "sender@example.test",
        Settings = new Dictionary<string, string> {
            [MailProfileSettingsKeys.Server] = "smtp.example.test",
            [MailProfileSettingsKeys.AuthenticationEnabled] = "false"
        }
    };

    private static MailDeliveryConfiguration Configuration(int retries, params string[] profiles) => new() {
        Profiles = profiles.ToDictionary(id => id, id => new MailDeliveryProfile { Profile = Profile(id) }),
        Routes = new Dictionary<string, MailDeliveryRoute> {
            ["alerts"] = new() { Profiles = profiles.ToList(), RetryCount = retries, RetryDelay = TimeSpan.Zero }
        }
    };

    private static DraftMessage Draft(params string[] recipients) => new() {
        To = recipients.Select(address => new MessageRecipient { Address = address }).ToList(),
        Subject = "Subject",
        TextBody = "Body"
    };
}
