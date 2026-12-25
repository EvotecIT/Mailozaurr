using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Mailozaurr.Tests;

public sealed class JmapSendTests {
    [Fact]
    public async Task SendUploadsAttachmentCreatesMessageAndSubmitsWithIdentity() {
        var server = new JmapServer {
            Submission = "{\"created\":{\"submission\":{\"id\":\"s1\"}}}",
            DeliveryStatus = "{\"to@example.test\":{\"smtpReply\":\"250 ok\",\"delivered\":\"queued\",\"displayed\":\"unknown\"}}"
        };
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "report");
        try {
            var draft = Draft("to@example.test");
            draft.Bcc.Add(new MessageRecipient { Address = "hidden@example.test" });
            draft.HtmlBody = "<p>Body</p>";
            draft.Headers["X-Order"] = "42";
            draft.Headers["X-Name"] = "Zażółć";
            draft.Attachments.Add(new DraftAttachment { Path = path, FileName = "report.txt", ContentType = "text/plain" });

            var result = await SendAsync(server, draft);

            Assert.True(result.Succeeded, result.Message);
            Assert.Equal("e1", result.ProviderMessageId);
            Assert.Equal("s1", result.ProviderSubmissionId);
            Assert.Equal(new[] { "to@example.test", "hidden@example.test" }, result.AcceptedRecipients);
            Assert.Empty(result.PostSendErrors);
        } finally {
            File.Delete(path);
        }

        Assert.Equal("report", server.Uploaded);
        var email = server.Call("Email/set").GetProperty("create").GetProperty("message");
        Assert.True(email.GetProperty("mailboxIds").GetProperty("drafts-id").GetBoolean());
        Assert.Equal("sender@example.test", email.GetProperty("from")[0].GetProperty("email").GetString());
        Assert.Equal("hidden@example.test", email.GetProperty("bcc")[0].GetProperty("email").GetString());
        Assert.Equal("Body", email.GetProperty("bodyValues").GetProperty("text").GetProperty("value").GetString());
        Assert.Equal("<p>Body</p>", email.GetProperty("bodyValues").GetProperty("html").GetProperty("value").GetString());
        Assert.Equal(" 42", email.GetProperty("header:X-Order:asRaw").GetString());
        Assert.Equal("Zażółć", email.GetProperty("header:X-Name:asText").GetString());
        Assert.Equal("blob-1", email.GetProperty("attachments")[0].GetProperty("blobId").GetString());
        Assert.Equal("report.txt", email.GetProperty("attachments")[0].GetProperty("name").GetString());

        var submission = server.Call("EmailSubmission/set");
        Assert.Equal("i1", submission.GetProperty("create").GetProperty("submission").GetProperty("identityId").GetString());
        Assert.Equal("e1", submission.GetProperty("create").GetProperty("submission").GetProperty("emailId").GetString());
        var update = submission.GetProperty("onSuccessUpdateEmail").GetProperty("#submission");
        Assert.True(update.GetProperty("mailboxIds").GetProperty("sent-id").GetBoolean());
        Assert.False(update.GetProperty("keywords").TryGetProperty("$draft", out _));
    }

    [Fact]
    public async Task PreparedMessageIsImportedUnchangedAndSubmittedWithItsEnvelope() {
        var server = new JmapServer { Submission = "{\"created\":{\"submission\":{\"id\":\"s1\"}}}" };
        const string content = "From: sender@example.test\r\nTo: to@example.test\r\nSubject: Invitation\r\nMessage-ID: <original@example.test>\r\n" +
            "Date: Thu, 1 Jan 2026 10:00:00 +0000\r\nMIME-Version: 1.0\r\nContent-Type: text/calendar; method=REQUEST\r\n\r\nBEGIN:VCALENDAR\r\nEND:VCALENDAR\r\n";
        var message = MimeKit.MimeMessage.Load(new MemoryStream(Encoding.ASCII.GetBytes("Bcc: hidden@example.test\r\n" + content)));

        var result = await SendAsync(server, new SendMessageRequest { ProfileId = "jmap", PreparedMessage = PreparedMessage.FromMimeMessage(message) });

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal("e1", result.ProviderMessageId);
        Assert.Equal(content, server.Uploaded);
        var email = server.Call("Email/import").GetProperty("emails").GetProperty("message");
        Assert.Equal("blob-1", email.GetProperty("blobId").GetString());
        Assert.True(email.GetProperty("mailboxIds").GetProperty("drafts-id").GetBoolean());
        var submission = server.Call("EmailSubmission/set").GetProperty("create").GetProperty("submission");
        Assert.Equal("i1", submission.GetProperty("identityId").GetString());
        Assert.Equal("sender@example.test", submission.GetProperty("envelope").GetProperty("mailFrom").GetProperty("email").GetString());
        Assert.Equal(new[] { "to@example.test", "hidden@example.test" },
            submission.GetProperty("envelope").GetProperty("rcptTo").EnumerateArray().Select(address => address.GetProperty("email").GetString()));
    }

    [Fact]
    public async Task RecipientFailuresAndFilingProblemsAreReportedOnASubmittedMessage() {
        var server = new JmapServer {
            Submission = "{\"created\":{\"submission\":{\"id\":\"s1\"}}}",
            ImplicitUpdate = "{\"notUpdated\":{\"e1\":{\"type\":\"forbidden\"}}}",
            DeliveryStatus = "{\"good@example.test\":{\"smtpReply\":\"250 ok\",\"delivered\":\"queued\"}," +
                "\"bad@example.test\":{\"smtpReply\":\"550 no such user\",\"delivered\":\"no\"}}"
        };

        var result = await SendAsync(server, Draft("good@example.test", "bad@example.test"));

        Assert.True(result.Succeeded);
        Assert.Equal(new[] { "good@example.test" }, result.AcceptedRecipients);
        Assert.Equal(new[] { "bad@example.test" }, result.RejectedRecipients);
        Assert.Contains("forbidden", Assert.Single(result.PostSendErrors));
    }

    [Fact]
    public async Task RejectedSubmissionNamesRecipientsAndRemovesTheMessage() {
        var server = new JmapServer {
            Submission = "{\"notCreated\":{\"submission\":{\"type\":\"invalidRecipients\",\"invalidRecipients\":[\"bad@example.test\"]}}}"
        };

        var result = await SendAsync(server, Draft("good@example.test", "bad@example.test"));

        Assert.False(result.Succeeded);
        Assert.False(result.DeliveryUnknown);
        Assert.True(result.DeliveryRejected);
        Assert.Equal(new[] { "bad@example.test" }, result.RejectedRecipients);
        Assert.Equal("e1", server.Calls.Last(call => call.Method == "Email/set").Arguments.GetProperty("destroy")[0].GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway, true)]
    [InlineData((HttpStatusCode)429, false)]
    [InlineData(null, true)]
    public async Task OnlyAnUnansweredSubmissionIsUnconfirmed(HttpStatusCode? status, bool unconfirmed) {
        var server = new JmapServer { FailSubmission = true, SubmissionStatus = status };

        var result = await SendAsync(server, Draft("to@example.test"));

        Assert.False(result.Succeeded);
        Assert.Equal(unconfirmed, result.DeliveryUnknown);
        Assert.Equal(!unconfirmed, result.IsTransient);
        Assert.Equal(unconfirmed ? "e1" : null, result.ProviderMessageId);
        // The message stays available for checking only when it may have been sent.
        Assert.Equal(unconfirmed ? 1 : 2, server.Calls.Count(call => call.Method == "Email/set"));
        Assert.Single(server.Calls, call => call.Method == "EmailSubmission/set");
    }

    [Fact]
    public async Task ConnectionLostWhileReadingTheStatusKeepsTheMessageSent() {
        var server = new JmapServer { Submission = "{\"created\":{\"submission\":{\"id\":\"s1\"}}}", CutOffMethod = "EmailSubmission/get" };

        var result = await SendAsync(server, Draft("to@example.test"));

        Assert.True(result.Succeeded);
        Assert.Contains("connectionFailed", Assert.Single(result.PostSendErrors));
    }

    [Fact]
    public async Task ResponseCutOffDuringSubmissionIsUnconfirmed() {
        var server = new JmapServer { CutOffMethod = "EmailSubmission/set" };

        Assert.True((await SendAsync(server, Draft("to@example.test"))).DeliveryUnknown);
    }

    [Fact]
    public async Task InsecureApiUrlIsRejectedBeforeTheTokenIsSentThere() {
        var server = new JmapServer { ApiUrl = "http://mail.example.test/api" };

        var result = await SendAsync(server, Draft("to@example.test"));

        Assert.True(result.DeliveryRejected);
        Assert.Contains("invalidSession", result.Message);
        Assert.Empty(server.Calls);
    }

    [Theory]
    [InlineData("\"first last\"@example.test")]
    [InlineData("user@xn--bcher-kva.example")]
    public async Task UnusualSingleAddressIsAccepted(string address) {
        var server = new JmapServer { Submission = "{\"created\":{\"submission\":{\"id\":\"s1\"}}}" };

        Assert.True((await SendAsync(server, Draft(address))).Succeeded);
    }

    [Theory]
    [InlineData("a@example.test, b@example.test")]
    [InlineData("other@elsewhere.test,x@team.example.test")]
    [InlineData("Name <a@example.test>")]
    [InlineData("local-only")]
    [InlineData("\"a@example.test\", b\"@example.test")]
    public async Task AddressCannotCarryASecondOne(string address) {
        var server = new JmapServer();
        var draft = Draft("to@example.test");
        draft.From = new MessageRecipient { Address = address };

        await Assert.ThrowsAsync<ArgumentException>(() => SendAsync(server, draft));
        await Assert.ThrowsAsync<ArgumentException>(() => SendAsync(server, Draft(address)));
        Assert.Empty(server.Calls);
    }

    [Fact]
    public async Task ServerOrAccountWithoutSubmissionGetsNoMessage() {
        var server = new JmapServer { Submits = false };

        var result = await SendAsync(server, Draft("to@example.test"));

        Assert.False(result.Succeeded);
        Assert.True(result.DeliveryRejected);
        Assert.Contains("accountNotFound", result.Message);
        Assert.Empty(server.Calls);
    }

    [Theory]
    [InlineData("sender@example.test", null, "i1")]
    [InlineData("anyone@team.example.test", null, "i2")]
    [InlineData("sender@example.test", "i2", "i2")]
    [InlineData("stranger@elsewhere.test", null, null)]
    public async Task IdentityComesFromTheRequestOrTheSender(string sender, string? requested, string? expected) {
        var server = new JmapServer { Submission = "{\"created\":{\"submission\":{\"id\":\"s1\"}}}" };
        var draft = Draft("to@example.test");
        draft.From = new MessageRecipient { Address = sender };

        var result = await SendAsync(server, draft, requested);

        Assert.Equal(expected != null, result.Succeeded);
        if (expected == null) Assert.DoesNotContain(server.Calls, call => call.Method == "Email/set");
        else Assert.Equal(expected, server.Call("EmailSubmission/set").GetProperty("create").GetProperty("submission").GetProperty("identityId").GetString());
    }

    [Theory]
    [InlineData("Bcc", "other@example.test")]
    [InlineData("X-Test", "value\r\nBcc: other@example.test")]
    public async Task HeadersCannotReplaceAddressesOrInjectLines(string name, string value) {
        var server = new JmapServer();
        var draft = Draft("to@example.test");
        draft.Headers[name] = value;

        await Assert.ThrowsAsync<ArgumentException>(() => SendAsync(server, draft));
        Assert.Empty(server.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendPreflightFollowsTheAdvertisedCapability(bool submits) {
        var server = new JmapServer { Submits = submits };
        var profiles = new InMemoryMailProfileStore();
        await profiles.SaveAsync(Profile());
        var service = MailProfileConnectionService.CreateWithJmap(profiles, server.CreateSessionFactory());

        var result = await service.TestAsync("jmap", MailProfileConnectionTestScope.Send);

        Assert.Equal(submits, result.Succeeded);
        Assert.Equal(MailProfileConnectionTestScope.Send, result.ExecutedScope);
        Assert.DoesNotContain(server.Calls, call => call.Method != "Identity/get");
    }

    private static Task<SendResult> SendAsync(JmapServer server, DraftMessage draft, string? identityId = null) =>
        SendAsync(server, new SendMessageRequest { ProfileId = "jmap", Message = draft, IdentityId = identityId });

    private static async Task<SendResult> SendAsync(JmapServer server, SendMessageRequest request) {
        var profiles = new InMemoryMailProfileStore();
        await profiles.SaveAsync(Profile());
        return await new RoutedMailSendService(profiles, new[] { new JmapMailSendHandler(server.CreateSessionFactory()) })
            .SendAsync(request);
    }

    private static MailProfile Profile() => new() {
        Id = "jmap",
        DisplayName = "JMAP",
        Kind = MailProfileKind.Jmap,
        DefaultSender = "sender@example.test",
        Settings = new Dictionary<string, string> { [MailProfileSettingsKeys.JmapSessionUrl] = "https://mail.example.test/session" }
    };

    private static DraftMessage Draft(params string[] recipients) => new() {
        To = recipients.Select(address => new MessageRecipient { Address = address }).ToList(),
        Subject = "Subject",
        TextBody = "Body"
    };

    private sealed class JmapServer : HttpMessageHandler {
        internal bool Submits { get; set; } = true;
        internal string ApiUrl { get; set; } = "https://mail.example.test/api";
        internal string? CutOffMethod { get; set; }
        internal string Submission { get; set; } = "{}";
        internal string? ImplicitUpdate { get; set; }
        internal string? DeliveryStatus { get; set; }
        internal bool FailSubmission { get; set; }
        internal HttpStatusCode? SubmissionStatus { get; set; }
        internal string? Uploaded { get; private set; }
        internal List<(string Method, JsonElement Arguments)> Calls { get; } = new();

        internal JsonElement Call(string method) => Calls.First(call => call.Method == method).Arguments;

        internal IJmapSessionFactory CreateSessionFactory() {
            var secrets = new InMemoryMailSecretStore();
            secrets.SetSecretAsync("jmap", MailSecretNames.AccessToken, "token").GetAwaiter().GetResult();
            return new JmapSessionFactory(secrets, (request, _) => Task.FromResult(new JmapSession(new JmapApiClient(
                request.SessionUrl, request.AccessToken, new HttpClient(this, disposeHandler: false), callerOwnedClientDisablesRedirects: true))));
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            Assert.Equal("token", request.Headers.Authorization?.Parameter);
            switch (request.RequestUri!.AbsolutePath) {
                case "/session":
                    var submission = Submits ? ",\"urn:ietf:params:jmap:submission\":{}" : string.Empty;
                    var primary = Submits ? ",\"urn:ietf:params:jmap:submission\":\"a1\"" : string.Empty;
                    return Json("{\"capabilities\":{\"urn:ietf:params:jmap:core\":{\"maxObjectsInGet\":100,\"maxSizeRequest\":1000000,\"maxSizeUpload\":1000000}," +
                        "\"urn:ietf:params:jmap:mail\":{}" + submission + "},\"accounts\":{\"a1\":{\"name\":\"Primary\",\"isReadOnly\":false," +
                        "\"accountCapabilities\":{\"urn:ietf:params:jmap:mail\":{}" + submission + "}}}," +
                        "\"primaryAccounts\":{\"urn:ietf:params:jmap:mail\":\"a1\"" + primary + "}," +
                        "\"apiUrl\":\"" + ApiUrl + "\",\"uploadUrl\":\"https://mail.example.test/upload/{accountId}/\",\"state\":\"1\"}");
                case "/upload/a1/":
                    Uploaded = await request.Content!.ReadAsStringAsync();
                    return Json("{\"accountId\":\"a1\",\"blobId\":\"blob-1\",\"type\":\"text/plain\",\"size\":6}");
            }

            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var call = body.RootElement.GetProperty("methodCalls")[0];
            var method = call[0].GetString()!;
            Calls.Add((method, call[1].Clone()));
            if (method.StartsWith("EmailSubmission/") || method.StartsWith("Identity/")) {
                Assert.Contains(body.RootElement.GetProperty("using").EnumerateArray(), item => item.GetString() == JmapCapabilities.Submission);
            }
            if (method == "EmailSubmission/set" && FailSubmission) {
                return SubmissionStatus is { } status ? new HttpResponseMessage(status) : throw new HttpRequestException("connection reset");
            }
            if (method == CutOffMethod) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new CutOffStream()) };
            var result = method switch {
                "Identity/get" => "{\"list\":[{\"id\":\"i1\",\"name\":\"Sender\",\"email\":\"sender@example.test\"},{\"id\":\"i2\",\"email\":\"*@team.example.test\"}]}",
                "Mailbox/query" => "{\"queryState\":\"q\",\"position\":0,\"ids\":[\"drafts-id\",\"sent-id\"],\"total\":2}",
                "Mailbox/get" => "{\"list\":[{\"id\":\"drafts-id\",\"role\":\"drafts\"},{\"id\":\"sent-id\",\"role\":\"sent\"}]}",
                "Email/set" => call[1].TryGetProperty("create", out _) ? "{\"created\":{\"message\":{\"id\":\"e1\"}}}" : "{\"destroyed\":[\"e1\"]}",
                "Email/import" => "{\"created\":{\"message\":{\"id\":\"e1\"}}}",
                "EmailSubmission/set" => Submission,
                "EmailSubmission/get" => "{\"list\":[" + (DeliveryStatus == null ? "" : "{\"id\":\"s1\",\"deliveryStatus\":" + DeliveryStatus + "}") + "]}",
                _ => throw new InvalidOperationException("Unexpected method " + method)
            };
            var id = call[2].GetString();
            var extra = method == "EmailSubmission/set" && ImplicitUpdate != null ? $",[\"Email/set\",{ImplicitUpdate},\"{id}\"]" : string.Empty;
            return Json($"{{\"methodResponses\":[[\"{method}\",{result},\"{id}\"]{extra}]}}");
        }

        private static HttpResponseMessage Json(string value) =>
            new(HttpStatusCode.OK) { Content = new StringContent(value, Encoding.UTF8, "application/json") };
    }

    private sealed class CutOffStream : MemoryStream {
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            throw new IOException("connection reset");
    }
}
