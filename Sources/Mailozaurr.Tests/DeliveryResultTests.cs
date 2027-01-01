using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using Mailozaurr.Definitions;
using MimeKit;

namespace Mailozaurr.Tests;

/// <summary>A reported success means the whole message was accepted once, by the recipients the sender expects.</summary>
[Collection("GraphCollection")]
public sealed class DeliveryResultTests : IDisposable {
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mailozaurr-delivery-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    public static TheoryData<EmailProvider> Providers => new() { EmailProvider.SendGrid, EmailProvider.Mailgun, EmailProvider.SES };

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ConnectionLostAfterTheRequest_IsUnknownAndNeitherRepeatedNorQueued(EmailProvider provider) {
        var handler = new ScriptedHandler(_ => throw new HttpRequestException("connection closed"), _ => Answer(HttpStatusCode.OK));
        FilePendingMessageRepository queue = Queue();

        SmtpResult result = await SendAsync(provider, handler, queue, retryCount: 1);

        Assert.False(result.Status);
        Assert.True(result.DeliveryUnknown);
        Assert.False(result.DeliveryRejected);
        Assert.False(result.Queued);
        Assert.Single(handler.Bodies);
        Assert.Empty(await RecordsAsync(queue));
    }

    [Fact]
    public async Task FileThatCannotBeReadBeforeTheRequest_KeepsItsErrorAndSendsNothing() {
        var handler = new ScriptedHandler();
        FilePendingMessageRepository queue = Queue();
        using var client = new MailgunClient(handler) {
            Credentials = new NetworkCredential("api", "synthetic"), From = "sender@contoso.com", To = new List<object> { "a@contoso.com" },
            Subject = "subject", Text = "body", RetryCount = 1, PendingMessageRepository = queue,
            Attachments = new List<AttachmentDescriptor> { new FileAttachmentDescriptor(Path.Combine(_folder, "missing.pdf")) }
        };

        await Assert.ThrowsAsync<FileNotFoundException>(() => client.SendEmailAsync());

        Assert.Empty(handler.Requests);
        Assert.Empty(await RecordsAsync(queue));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ConnectionRefused_IsRepeated(EmailProvider provider) {
        var handler = new ScriptedHandler(
            _ => throw new HttpRequestException("refused", new SocketException((int)SocketError.ConnectionRefused)), _ => Answer(HttpStatusCode.OK));

        SmtpResult result = await SendAsync(provider, handler, queue: null, retryCount: 1);

        Assert.True(result.Status);
        Assert.Equal(2, handler.Bodies.Count);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Throttling_WaitsAsLongAsTheServerAsks(EmailProvider provider) {
        var handler = new ScriptedHandler(_ => Throttled(1), _ => Answer(HttpStatusCode.OK));
        var watch = Stopwatch.StartNew();

        SmtpResult result = await SendAsync(provider, handler, queue: null, retryCount: 1);

        Assert.True(result.Status);
        Assert.Equal(2, handler.Bodies.Count);
        Assert.InRange(watch.Elapsed, TimeSpan.FromMilliseconds(950), TimeSpan.FromSeconds(20));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Throttling_KeepsTheWaitForTheDeliveryRoute(EmailProvider provider) {
        SmtpResult result = await SendAsync(provider, new ScriptedHandler(_ => Throttled(60)), queue: null, retryCount: 0);

        SendResult forRoute = ProviderMailSendHandlerSupport.ToResult(new MailProfile { Id = "primary" }, result);
        Assert.True(forRoute.IsTransient);
        Assert.Equal(TimeSpan.FromSeconds(60), forRoute.RetryAfter);
    }

    [Fact]
    public async Task Throttling_WithALongWait_IsQueuedForThatTimeInsteadOfRepeated() {
        var handler = new ScriptedHandler(_ => Throttled(3600), _ => Answer(HttpStatusCode.OK));
        FilePendingMessageRepository queue = Queue();

        SmtpResult result = await SendAsync(EmailProvider.SendGrid, handler, queue, retryCount: 1);

        Assert.True(result.Queued);
        Assert.Single(handler.Bodies);
        PendingMessageRecord record = Assert.Single(await RecordsAsync(queue));
        Assert.InRange(record.NextAttemptAt - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(55), TimeSpan.FromMinutes(61));
    }

    [Theory]
    [InlineData(EmailProvider.SendGrid)]
    [InlineData(EmailProvider.Mailgun)]
    [InlineData(EmailProvider.SES)]
    [InlineData(EmailProvider.Gmail)]
    public async Task QueuedMessage_IsHeldWhenItsDeliveryIsUnknown(EmailProvider provider) {
        FilePendingMessageRepository queue = Queue();
        await QueueAsync(provider, queue);
        var handler = new ScriptedHandler(_ => throw new HttpRequestException("connection closed"), _ => Answer(HttpStatusCode.OK));

        await ProcessAsync(provider, queue, handler);
        await ProcessAsync(provider, queue, handler);

        Assert.Single(handler.Bodies);
        Assert.NotNull(Assert.Single(await RecordsAsync(queue)).DeliveryUnknownAt);
    }

    [Fact]
    public async Task SeparateTo_KeepsRecipientsApartAndLeavesOutCcAndBcc() {
        var handler = new ScriptedHandler(_ => Answer(HttpStatusCode.Accepted));
        using var client = new SendGridClient(handler) {
            Credentials = new NetworkCredential("apikey", "synthetic"),
            From = "sender@contoso.com",
            To = new List<object> { "a@contoso.com", "b@contoso.com" },
            Cc = new List<object> { "c@contoso.com" },
            Bcc = new List<object> { "d@contoso.com" },
            Subject = "Separate",
            Text = "body",
            SeparateTo = true
        };
        client.CreateMessage();

        SmtpResult result = await client.SendEmailAsync();

        using JsonDocument json = JsonDocument.Parse(Assert.Single(handler.Bodies));
        string[] recipients = json.RootElement.GetProperty("Personalizations").EnumerateArray().Select(item => {
            Assert.False(item.TryGetProperty("Cc", out JsonElement cc) && cc.ValueKind != JsonValueKind.Null);
            Assert.False(item.TryGetProperty("Bcc", out JsonElement bcc) && bcc.ValueKind != JsonValueKind.Null);
            return Assert.Single(item.GetProperty("To").EnumerateArray()).GetProperty("Email").GetString()!;
        }).ToArray();
        Assert.Equal(new[] { "a@contoso.com", "b@contoso.com" }, recipients);
        Assert.Equal("a@contoso.com,b@contoso.com", result.SentTo);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Accepted)]
    public async Task SendGridLog_NamesNoBccAndClaimsSuccessOnlyAfterIt(HttpStatusCode status) {
        var handler = new ScriptedHandler(_ => Answer(status));
        using var client = new SendGridClient(handler) {
            Credentials = new NetworkCredential("apikey", "synthetic"),
            From = "sender@contoso.com",
            To = new List<object> { "a@contoso.com" },
            Bcc = new List<object> { "hidden@contoso.com" },
            Text = "body"
        };
        client.CreateMessage();

        await client.SendEmailAsync();

        Assert.DoesNotContain(client.LogCollector.Logs, entry => entry.Message!.Contains("hidden@contoso.com"));
        Assert.Equal(status == HttpStatusCode.Accepted, client.LogCollector.Logs.Any(entry => entry.Message!.Contains("Sent email")));
    }

    [Fact]
    public async Task SmtpLog_NamesNoBcc() {
        await using var server = new LoopbackSmtpServer();
        var smtp = new Smtp {
            From = "sender@contoso.com", To = new object[] { "a@contoso.com" }, Bcc = new object[] { "hidden@contoso.com" }, TextBody = "body", LogCollector = new LogCollector()
        };
        smtp.Connect("127.0.0.1", server.Port, MailKit.Security.SecureSocketOptions.None);
        smtp.CreateMessage();

        SmtpResult result = await smtp.SendAsync();

        Assert.True(result.Status);
        Assert.Contains(smtp.LogCollector!.Logs, entry => entry.Message!.Contains("a@contoso.com"));
        Assert.DoesNotContain(smtp.LogCollector!.Logs, entry => entry.Message!.Contains("hidden@contoso.com"));
    }

    [Fact]
    public async Task QueuedSesTemplate_IsSentAsTheSameTemplate() {
        FilePendingMessageRepository queue = Queue();
        var first = new ScriptedHandler(_ => Answer((HttpStatusCode)429));
        using (var client = new SesClient(first) {
            Credentials = new NetworkCredential("AKID", "synthetic"),
            From = "sender@contoso.com",
            To = new List<object> { "pat@contoso.com" },
            TemplateName = "Welcome",
            TemplateData = new Dictionary<string, string> { ["name"] = "Pat" },
            Text = "unrendered",
            PendingMessageRepository = queue
        }) {
            Assert.True((await client.SendTemplatedEmailAsync()).Queued);
        }

        var second = new ScriptedHandler(_ => Answer(HttpStatusCode.OK));
        await ProcessAsync(EmailProvider.SES, queue, second);

        Assert.StartsWith("Action=SendTemplatedEmail&", first.Bodies[0]);
        Assert.Equal(first.Bodies[0], Assert.Single(second.Bodies));
        Assert.Empty(await RecordsAsync(queue));
    }

    [Fact]
    public async Task Graph_MissingFile_IsRefusedBeforeAnythingIsSent() {
        var handler = new ScriptedHandler();
        using Graph graph = CreateGraph(handler, Path.Combine(_folder, "missing.pdf"));

        await Assert.ThrowsAsync<FileNotFoundException>(() => graph.SendMessageAsync());

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Graph_FileThatDisappearsAfterTheDraft_IsNotSentWithoutIt() {
        string path = CreateFile(3_300_000);
        var handler = new ScriptedHandler(_ => {
            File.Delete(path);
            return Answer(HttpStatusCode.Created, "{\"id\":\"draft\"}");
        }, _ => Answer(HttpStatusCode.Accepted));
        using Graph graph = CreateGraph(handler, path);

        GraphSmtpResult result = await graph.SendMessageAsync();

        Assert.False(result.Status);
        Assert.False(result.DeliveryAccepted);
        Assert.DoesNotContain(handler.Requests, request => request.EndsWith("/send", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Graph_IncompleteUpload_IsNotSent() {
        var handler = new ScriptedHandler(
            _ => Answer(HttpStatusCode.Created, "{\"id\":\"draft\"}"),
            _ => Answer(HttpStatusCode.Created, "{\"uploadUrl\":\"https://outlook.office.com/session\"}"),
            _ => Answer(HttpStatusCode.OK, "{\"nextExpectedRanges\":[\"0-\"]}"),
            _ => Answer(HttpStatusCode.Accepted));
        using Graph graph = CreateGraph(handler, CreateFile(3_300_000));

        GraphSmtpResult result = await graph.SendMessageAsync();

        Assert.False(result.Status);
        Assert.Contains("incomplete", result.Error);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task GraphApiClient_IncompleteUpload_Fails() {
        var handler = new ScriptedHandler(_ => Answer(HttpStatusCode.OK, "{\"nextExpectedRanges\":[\"0-\"]}"));
        using var http = new HttpClient(handler);
        using var client = new GraphApiClient(http, credential: new OAuthCredential { AccessToken = "synthetic" });

        // More parts are expected after the first one, but not after the last one.
        await client.UploadAttachmentChunkAsync("https://outlook.office.com/session", new byte[2], 0, 1, 4);
        await Assert.ThrowsAsync<GraphApiException>(() =>
            client.UploadAttachmentChunkAsync("https://outlook.office.com/session", new byte[2], 2, 3, 4));
    }

    [Fact]
    public async Task Graph_RetryCountZero_SendsOnce() {
        var handler = new ScriptedHandler(_ => Throttled(0), _ => Answer(HttpStatusCode.Accepted));
        using Graph graph = CreateGraph(handler);
        graph.RetryCount = 0;

        GraphSmtpResult result = await graph.SendMessageAsync();

        Assert.False(result.Status);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Graph_MaximumDelay_DoesNotShortenTheWaitTheServerAsksFor() {
        var handler = new ScriptedHandler(_ => Throttled(1), _ => Answer(HttpStatusCode.Accepted));
        using Graph graph = CreateGraph(handler);
        graph.WithSendPolicy(new GraphSendPolicy { MaxRetries = 1, BaseDelayMs = 1, MaxDelayMs = 10, JitterMs = 0 });
        var watch = Stopwatch.StartNew();

        GraphSmtpResult result = await graph.SendMessageAsync();

        Assert.True(result.Status);
        Assert.InRange(watch.Elapsed, TimeSpan.FromMilliseconds(950), TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task GraphMime_KeepsLinkedImagesAndAttachedMessages() {
        var image = new MimePart("image", "png") { ContentId = "logo", Content = new MimeContent(new MemoryStream(new byte[] { 1, 2, 3 })) };
        MimeMessage attached = CreateMessage(new TextPart("plain") { Text = "inner" });
        attached.Subject = "Attached report";
        var file = new MimePart("application", "octet-stream") {
            FileName = "data.bin", ContentDisposition = new ContentDisposition(ContentDisposition.Attachment), Content = new MimeContent(new MemoryStream(new byte[] { 9 }))
        };
        MimeMessage message = CreateMessage(new Multipart("mixed") {
            new MultipartRelated { new TextPart("html") { Text = "<img src=\"cid:logo\">" }, image },
            new MessagePart { Message = attached },
            file
        });
        var handler = new ScriptedHandler(_ => Answer(HttpStatusCode.Created, "{\"id\":\"draft\"}"), _ => Answer(HttpStatusCode.Accepted));
        using var http = new HttpClient(handler);
        using var client = new GraphApiClient(http, credential: new OAuthCredential { AccessToken = "synthetic" });

        await GraphMimeMessageSender.SendAsync(client, "me", message);

        using JsonDocument json = JsonDocument.Parse(handler.Bodies[0]);
        JsonElement[] attachments = json.RootElement.GetProperty("attachments").EnumerateArray().ToArray();
        Assert.Equal(3, attachments.Length);
        Assert.Equal("logo", attachments[0].GetProperty("contentId").GetString());
        Assert.True(attachments[0].GetProperty("isInline").GetBoolean());
        Assert.Equal("message/rfc822", attachments[1].GetProperty("contentType").GetString());
        MimeMessage sent = MimeMessage.Load(new MemoryStream(attachments[1].GetProperty("contentBytes").GetBytesFromBase64()));
        Assert.Equal("Attached report", sent.Subject);
        Assert.Equal("data.bin", attachments[2].GetProperty("name").GetString());
    }

    [Fact]
    public async Task GraphMime_KeepsProtectedFilesByteForByte() {
        byte[] encrypted = { 0x30, 0x80, 0x0D, 0x0A, 0x00, 0xFF };
        byte[] signed = System.Text.Encoding.ASCII.GetBytes(string.Join("\r\n", "From: sender@contoso.com", "Subject:  Signed   report",
            "Content-Type: multipart/signed; boundary=b; protocol=\"application/pkcs7-signature\"", "", "--b", "Content-Type: text/plain", "",
            "exact  text ", "--b", "Content-Type: application/pkcs7-signature; name=smime.p7s", "Content-Transfer-Encoding: base64", "", "AQID", "--b--", ""));
        MimeMessage message = CreateMessage(new Multipart("mixed") {
            new TextPart("plain") { Text = "body" },
            CreateProtectedFile(encrypted),
            new MessagePart { Message = MimeMessage.Load(new MemoryStream(signed)) }
        });
        var handler = new ScriptedHandler(_ => Answer(HttpStatusCode.Created, "{\"id\":\"draft\"}"), _ => Answer(HttpStatusCode.Accepted));
        using var http = new HttpClient(handler);
        using var client = new GraphApiClient(http, credential: new OAuthCredential { AccessToken = "synthetic" });

        await GraphMimeMessageSender.SendAsync(client, "me", message);

        using JsonDocument json = JsonDocument.Parse(handler.Bodies[0]);
        JsonElement[] attachments = json.RootElement.GetProperty("attachments").EnumerateArray().ToArray();
        Assert.Equal(2, attachments.Length);
        Assert.Equal("report.p7m", attachments[0].GetProperty("name").GetString());
        Assert.Equal(encrypted, attachments[0].GetProperty("contentBytes").GetBytesFromBase64());
        Assert.Equal(signed, attachments[1].GetProperty("contentBytes").GetBytesFromBase64());
    }

    [Fact]
    public void SendGrid_AcceptsAMessageWithAProtectedFile() {
        using var client = new SendGridClient { From = "sender@contoso.com" };

        client.UseMessage(PreparedMessage.FromMimeMessage(CreateMessage(new Multipart("mixed") { new TextPart("plain") { Text = "body" }, CreateProtectedFile(new byte[] { 1 }) })));

        Assert.Equal("report.p7m", Assert.Single(client.Attachments!).FileName);
    }

    [Theory]
    [InlineData("calendar")]
    [InlineData("encrypted")]
    [InlineData("signed")]
    [InlineData("second text")]
    public async Task GraphMime_RefusesContentItWouldLose(string content) {
        var body = new TextPart("plain") { Text = "body" };
        MimeEntity entity = content switch {
            "calendar" => new MultipartAlternative { body, new TextPart("calendar") { Text = "BEGIN:VCALENDAR" } },
            "encrypted" => CreateProtectedFile(new byte[] { 1 }),
            "signed" => new Multipart("signed") { body, new MimePart("application", "pkcs7-signature") { FileName = "smime.p7s", Content = new MimeContent(new MemoryStream(new byte[] { 1 })) } },
            _ => new Multipart("mixed") { body, new TextPart("plain") { Text = "footer" } }
        };
        var handler = new ScriptedHandler();
        using var http = new HttpClient(handler);
        using var client = new GraphApiClient(http, credential: new OAuthCredential { AccessToken = "synthetic" });

        await Assert.ThrowsAsync<MessageContentException>(() => GraphMimeMessageSender.SendAsync(client, "me", CreateMessage(entity)));

        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("userRateLimitExceeded", true)]
    [InlineData("insufficientPermissions", false)]
    public async Task Gmail_RateLimitIsNotASignInProblem(string reason, bool throttled) {
        int refreshes = 0;
        var handler = new ScriptedHandler(_ => Answer(HttpStatusCode.Forbidden, $$$"""{"error":{"code":403,"errors":[{"reason":"{{{reason}}}"}]}}"""));
        using var http = new HttpClient(handler);
        using var client = new GmailApiClient(http, _ => { refreshes++; return Task.FromResult("new"); }, new OAuthCredential { AccessToken = "synthetic" });

        Exception failure = await Assert.ThrowsAnyAsync<Exception>(() => client.SendAsync("me", CreateMessage()));

        Assert.Equal(throttled, failure is not GmailAuthenticationException);
        Assert.Equal(throttled ? 0 : 1, refreshes);
    }

    [Theory]
    [InlineData("refused by the service", false, false)]
    [InlineData("throttled", true, false)]
    [InlineData("not connected", true, false)]
    [InlineData("connection lost", false, true)]
    [InlineData("server error", false, true)]
    public async Task Gmail_QueuesOnlyWhatWasCertainlyNotSentAndCanStillBe(string failure, bool queued, bool unknown) {
        var handler = new ScriptedHandler(_ => failure switch {
            "refused by the service" => Answer(HttpStatusCode.BadRequest),
            "throttled" => Throttled(1),
            "not connected" => throw new HttpRequestException("refused", new SocketException((int)SocketError.ConnectionRefused)),
            "connection lost" => throw new HttpRequestException("connection closed"),
            _ => Answer(HttpStatusCode.BadGateway)
        });
        FilePendingMessageRepository queue = Queue();
        using var http = new HttpClient(handler);
        using var client = new GmailApiClient(http, credential: new OAuthCredential { AccessToken = "synthetic" }) { PendingMessageRepository = queue };

        Exception exception = await Assert.ThrowsAnyAsync<Exception>(() => client.SendAsync("me", CreateMessage()));

        Assert.Equal(unknown, exception is MailDeliveryUnknownException);
        Assert.Equal(queued ? 1 : 0, (await RecordsAsync(queue)).Count);
    }

    [Fact]
    public void InlineFileWithoutHtml_IsAttached() {
        var smtp = new Smtp {
            From = "sender@contoso.com", To = new object[] { "a@contoso.com" }, TextBody = "body",
            InlineAttachments = new List<AttachmentDescriptor> { new ByteArrayAttachmentDescriptor(new byte[] { 1, 2, 3 }, "t.bin") }
        };

        smtp.CreateMessage();

        MimePart part = Assert.IsAssignableFrom<MimePart>(Assert.Single(smtp.Message!.Attachments));
        Assert.Equal("t.bin", part.FileName);
    }

    private FilePendingMessageRepository Queue() => new(Path.Combine(_folder, "queue.json"));

    private static async Task<List<PendingMessageRecord>> RecordsAsync(IPendingMessageRepository queue) {
        var records = new List<PendingMessageRecord>();
        await foreach (PendingMessageRecord record in queue.GetAllAsync()) records.Add(record);
        return records;
    }

    private static async Task QueueAsync(EmailProvider provider, IPendingMessageRepository queue) {
        var handler = new ScriptedHandler(_ => Answer((HttpStatusCode)429));
        if (provider != EmailProvider.Gmail) {
            Assert.True((await SendAsync(provider, handler, queue, retryCount: 0)).Queued);
            return;
        }
        using var http = new HttpClient(handler);
        using var client = new GmailApiClient(http, credential: new OAuthCredential { AccessToken = "synthetic", ExpiresOn = DateTimeOffset.MaxValue }) { PendingMessageRepository = queue };
        await Assert.ThrowsAnyAsync<Exception>(() => client.SendAsync("me", CreateMessage()));
    }

    private static async Task ProcessAsync(EmailProvider provider, IPendingMessageRepository queue, HttpMessageHandler handler) {
        using var http = new HttpClient(handler, disposeHandler: false);
        IPendingMessageSender sender = provider switch {
            EmailProvider.SendGrid => new SendGridPendingMessageSender(http),
            EmailProvider.Mailgun => new MailgunPendingMessageSender(http),
            EmailProvider.SES => new SesPendingMessageSender(http),
            _ => new GmailPendingMessageSender((credential, refresh) => new GmailApiClient(http, refresh, credential))
        };
        var factory = new PendingMessageSenderFactory(new[] { new KeyValuePair<EmailProvider, IPendingMessageSender>(provider, sender) });
        await new PendingMessageProcessor(queue, factory, _ => TimeSpan.Zero).ProcessAsync();
    }

    private static async Task<SmtpResult> SendAsync(EmailProvider provider, HttpMessageHandler handler, IPendingMessageRepository? queue, int retryCount) {
        var to = new List<object> { "a@contoso.com" };
        switch (provider) {
            case EmailProvider.SendGrid:
                using (var client = new SendGridClient(handler) {
                    Credentials = new NetworkCredential("apikey", "synthetic"), From = "sender@contoso.com", To = to, Subject = "subject", Text = "body",
                    RetryCount = retryCount, PendingMessageRepository = queue
                }) {
                    client.CreateMessage();
                    return await client.SendEmailAsync();
                }
            case EmailProvider.Mailgun:
                using (var client = new MailgunClient(handler) {
                    Credentials = new NetworkCredential("api", "synthetic"), From = "sender@contoso.com", To = to, Subject = "subject", Text = "body",
                    RetryCount = retryCount, PendingMessageRepository = queue
                }) {
                    return await client.SendEmailAsync();
                }
            default:
                using (var client = new SesClient(handler) {
                    Credentials = new NetworkCredential("AKID", "synthetic"), From = "sender@contoso.com", To = to, Subject = "subject", Text = "body",
                    RetryCount = retryCount, PendingMessageRepository = queue
                }) {
                    return await client.SendEmailAsync();
                }
        }
    }

    private static Graph CreateGraph(HttpMessageHandler handler, params object[] attachments) => new(handler) {
        From = "sender@contoso.com", To = new object[] { "a@contoso.com" }, Subject = "subject", HTML = "body", ContentType = "HTML",
        Attachments = attachments, AccessToken = "synthetic", TokenType = "Bearer"
    };

    private string CreateFile(int length) {
        string path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllBytes(path, new byte[length]);
        return path;
    }

    private static MimeMessage CreateMessage(MimeEntity? body = null) {
        var message = new MimeMessage { Subject = "subject", Body = body ?? new TextPart("plain") { Text = "body" } };
        message.From.Add(MailboxAddress.Parse("sender@contoso.com"));
        message.To.Add(MailboxAddress.Parse("a@contoso.com"));
        return message;
    }

    private static MimePart CreateProtectedFile(byte[] content) => new("application", "pkcs7-mime") {
        FileName = "report.p7m", ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
        ContentTransferEncoding = ContentEncoding.Base64, Content = new MimeContent(new MemoryStream(content))
    };

    private static HttpResponseMessage Answer(HttpStatusCode status, string content = "{}") => new(status) { Content = new StringContent(content) };

    private static HttpResponseMessage Throttled(int seconds) {
        HttpResponseMessage response = Answer((HttpStatusCode)429);
        response.Headers.Add("Retry-After", seconds.ToString());
        return response;
    }

    /// <summary>Reads each request completely, then answers with the next step. The last step repeats.</summary>
    private sealed class ScriptedHandler(params Func<HttpRequestMessage, HttpResponseMessage>[] steps) : HttpMessageHandler {
        internal List<string> Requests { get; } = new();
        internal List<string> Bodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            if (steps.Length == 0) throw new InvalidOperationException("Nothing may be sent.");
            Func<HttpRequestMessage, HttpResponseMessage> step = steps[Math.Min(Requests.Count, steps.Length - 1)];
            Requests.Add(request.RequestUri!.AbsolutePath);
            Bodies.Add(request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync());
            return step(request);
        }
    }
}
