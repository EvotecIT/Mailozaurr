using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Mailozaurr.Tests;

[Collection("GraphCollection")]
public sealed class MicrosoftCloudTests : IDisposable {
    private const string TenantId = "9eb24e6c-1b05-43ef-9751-f50c83548dfa";
    private static readonly FieldInfo HandlerField = typeof(HttpMessageInvoker).GetField("_handler", BindingFlags.NonPublic | BindingFlags.Instance)
        ?? typeof(HttpMessageInvoker).GetField("handler", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly HttpClient SharedClient = (HttpClient)typeof(MicrosoftGraphUtils).GetField("HttpClient", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
    private readonly object _handler = HandlerField.GetValue(SharedClient)!;

    public void Dispose() {
        HandlerField.SetValue(SharedClient, _handler);
        OAuthHelpers.AppOnlyMailTokenTransport = null;
    }

    [Theory]
    [InlineData(MicrosoftCloud.Global, "https://login.microsoftonline.com/", "https://graph.microsoft.com", "https://outlook.office365.com")]
    [InlineData(MicrosoftCloud.USGov, "https://login.microsoftonline.us/", "https://graph.microsoft.us", "https://outlook.office365.us")]
    [InlineData(MicrosoftCloud.USGovDoD, "https://login.microsoftonline.us/", "https://dod-graph.microsoft.us", "https://outlook-dod.office365.us")]
    [InlineData(MicrosoftCloud.China, "https://login.partner.microsoftonline.cn/", "https://microsoftgraph.chinacloudapi.cn", "https://partner.outlook.cn")]
    public async Task EverySignInUsesTheHostsOfItsCloud(MicrosoftCloud cloud, string login, string graph, string exchange) {
        using X509Certificate2 certificate = Certificate();
        foreach (GraphCredential credential in new[] { App(cloud), new GraphCredential { ClientId = Guid.NewGuid().ToString(), DirectoryId = TenantId, Certificate = certificate, Cloud = cloud } }) {
            // The fake service refuses requests for another host.
            var transport = new GraphAuthenticationClientTests.TokenTransport(new Uri(login));
            using (var client = new GraphAuthenticationClient(credential, send: transport.SendAsync)) await client.GetAuthorizationAsync();
            OAuthHelpers.AppOnlyMailTokenTransport = transport.SendAsync;
            OAuthCredential mail = await OAuthHelpers.AcquireO365AppOnlyTokenAsync("a@example.test", credential);

            Assert.Equal(cloud, mail.Cloud);
            Assert.Contains(graph + "/.default", transport.Forms[0]["scope"].Split(' '));
            Assert.Contains(exchange + "/.default", transport.Forms[1]["scope"].Split(' '));
        }

        Assert.StartsWith(login, OAuthHelpers.CreatePublicClient(cloud, Guid.NewGuid().ToString(), TenantId).Authority);
        Assert.StartsWith(login, OAuthHelpers.CreateOnBehalfOfClient(cloud, Guid.NewGuid().ToString(), TenantId, "secret").Authority);
    }

    [Fact]
    public async Task SendingALargeAttachmentAndABatchStaysInTheCloud() {
        var handler = new RecordingHandler(Json("{\"id\":\"draft\"}", HttpStatusCode.Created),
            Json("{\"uploadUrl\":\"https://outlook.office365.us/upload?token=x\"}"), Json("{}", HttpStatusCode.Created), Json("", HttpStatusCode.Accepted));
        string path = Path.GetTempFileName();
        try {
            File.WriteAllBytes(path, new byte[4_100_000]);
            using var graph = new Graph { Cloud = MicrosoftCloud.USGov, From = "a@example.test", To = new object[] { "b@example.test" }, Subject = "s", HTML = "b",
                Attachments = new object[] { path }, AccessToken = "token", TokenType = "Bearer", ChunkSize = 5 * 1024 * 1024 };
            typeof(Graph).GetField("_client", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(graph, new HttpClient(handler));
            GraphSmtpResult result = await graph.SendMessageAsync();
            Assert.True(result.Status, result.Error);
        } finally {
            File.Delete(path);
        }
        Assert.Equal(new[] { "graph.microsoft.us", "graph.microsoft.us", "outlook.office365.us", "graph.microsoft.us" }, handler.Requests.Select(request => request.RequestUri!.Host));

        var batch = Share(new RecordingHandler(Json("{\"responses\":[]}")));
        await MicrosoftGraphUtils.SendBatchAsync(Token(MicrosoftCloud.USGov), new[] { new GraphBatchRequest { Id = "1", Method = GraphHttpMethod.GET, Url = "/me" } });
        Assert.Equal("https://graph.microsoft.us/v1.0/$batch", batch.Requests.Single().RequestUri!.AbsoluteUri);
    }

    [Theory]
    [InlineData("https://graph.microsoft.com/v1.0/next")]
    [InlineData("https://graph.microsoft.us.example.test/next")]
    [InlineData("https://graph.microsoft.us@example.test/next")]
    [InlineData("http://graph.microsoft.us/next")]
    public async Task LinksOutsideTheCloudGetNoToken(string link) {
        var shared = Share(new RecordingHandler(Json($"{{\"value\":[{{\"id\":\"1\"}}],\"@odata.nextLink\":\"{link}\"}}")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => MicrosoftGraphUtils.GetMailMessagesAsync(Token(MicrosoftCloud.USGov), "u", limit: 5));
        Assert.Single(shared.Requests);

        var handler = new RecordingHandler(Json($"{{\"value\":[],\"@odata.nextLink\":\"{link}\"}}"));
        using var client = new GraphApiClient(new HttpClient(handler), credential: new OAuthCredential { AccessToken = "token", ExpiresOn = DateTimeOffset.MaxValue, Cloud = MicrosoftCloud.USGov });
        await Assert.ThrowsAnyAsync<Exception>(() => new GraphMailboxBrowser(client).ListFoldersAsync());
        Assert.Equal("graph.microsoft.us", Assert.Single(handler.Requests).RequestUri!.Host);
    }

    [Theory]
    [InlineData("//example.test/x")]
    [InlineData("///example.test/x")]
    [InlineData("\\\\example.test\\x")]
    [InlineData("/\\example.test/x")]
    [InlineData("\\/example.test/x")]
    [InlineData("https:example.test/x")]
    [InlineData("https:/example.test/x")]
    [InlineData("  //example.test/x")]
    [InlineData("\t//example.test/x")]
    [InlineData("\u0001//example.test/x")]
    [InlineData("/\t/example.test/x")]
    [InlineData("https://graph.microsoft.com@example.test/x")]
    [InlineData("https://user@graph.microsoft.com/x")]
    [InlineData("https://graph.microsoft.com:444/x")]
    [InlineData("http://graph.microsoft.com/x")]
    [InlineData("//graph.microsoft.com:444/x")]
    [InlineData("//user@graph.microsoft.com/x")]
    public async Task ACursorThatNamesAnotherServerGetsNoToken(string cursor) {
        var credential = new OAuthCredential { AccessToken = "token", ExpiresOn = DateTimeOffset.MaxValue };
        var handler = new RecordingHandler(Json("{\"value\":[]}"), Json("{\"value\":[]}"));
        using var owned = new GraphApiClient(credential);
        FieldInfo inner = typeof(GraphApiClient).GetField("_client", BindingFlags.NonPublic | BindingFlags.Instance)!;
        HandlerField.SetValue(inner.GetValue(owned), handler);
        using var shared = new GraphApiClient(new HttpClient(handler), credential: credential);

        foreach (GraphApiClient client in new[] { owned, shared }) {
            // .NET Framework refuses a network path before it gets that far.
            Exception? error = await Record.ExceptionAsync(() => client.DeltaMessagesAsync("inbox", cursor));
            Assert.True(error is InvalidDataException or ArgumentException, $"{error}");
        }
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("me/mailFolders/inbox/messages/delta?$deltatoken=a:b")]
    [InlineData("/v1.0/me/mailFolders/inbox/messages/delta?$deltatoken=a:b")]
    [InlineData(" https://graph.microsoft.com/v1.0/me/mailFolders/inbox/messages/delta?$deltatoken=a:b ")]
    public async Task ACursorOfTheConfiguredServerContinues(string cursor) {
        var handler = new RecordingHandler(Json("{\"value\":[]}"));
        using var client = new GraphApiClient(new HttpClient(handler), credential: new OAuthCredential { AccessToken = "token", ExpiresOn = DateTimeOffset.MaxValue });
        await client.DeltaMessagesAsync("inbox", cursor);
        HttpRequestMessage request = Assert.Single(handler.Requests);
        Assert.Equal("https://graph.microsoft.com/v1.0/me/mailFolders/inbox/messages/delta?$deltatoken=a:b", request.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer token", request.Headers.Authorization!.ToString());
    }

    [Theory]
    [InlineData("https://example.test/upload")]
    [InlineData("https://outlook.office.com/upload")]
    public async Task AnUploadAddressOutsideTheCloudGetsNoAttachment(string address) {
        var handler = new RecordingHandler();
        using var graph = new Graph { Cloud = MicrosoftCloud.USGov, AccessToken = "token", TokenType = "Bearer" };
        typeof(Graph).GetField("_client", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(graph, new HttpClient(handler));
        using var content = new StreamContent(new MemoryStream(new byte[] { 1 }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => graph.SendAttachmentChunk(address, content));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task RedirectsAreNotFollowed() {
        LoopbackIdentityEndpoint? endpoint = null;
        using (endpoint = new LoopbackIdentityEndpoint(_ => LoopbackIdentityEndpoint.Response("302 Found", "{}", $"Location: {endpoint!.Address}/other"))) {
            await Assert.ThrowsAnyAsync<Exception>(() => MicrosoftGraphUtils.InvokeGraphApiAsync("GET", endpoint.Address));
            Assert.Single(endpoint.Requests);
            using var client = new GraphApiClient(new OAuthCredential { AccessToken = "token", ExpiresOn = DateTimeOffset.MaxValue }, baseAddress: new Uri(endpoint.Address + "/"));
            await Assert.ThrowsAnyAsync<Exception>(() => new GraphMailboxBrowser(client).ListFoldersAsync());
            Assert.Equal(2, endpoint.Requests.Length);
        }
    }

    [Fact]
    public async Task RotatingSecretsInTwoCloudsWithOneHttpClientAsksEachCloud() {
        HttpResponseMessage Added() => Json($"{{\"keyId\":\"{Guid.NewGuid()}\",\"secretText\":\"new\"}}");
        var handler = new RecordingHandler(Added(), Added(), Added());
        using var http = new HttpClient(handler);
        foreach ((MicrosoftCloud cloud, string login) in new[] { (MicrosoftCloud.USGov, "https://login.microsoftonline.us/"),
            (MicrosoftCloud.Global, "https://login.microsoftonline.com/"), (MicrosoftCloud.China, "https://login.partner.microsoftonline.cn/") }) {
            var transport = new GraphAuthenticationClientTests.TokenTransport(new Uri(login));
            await new GraphApplicationCredentialRotation(http, new GraphApplicationCredentialRotationOptions { AuthenticationSend = transport.SendAsync, VerificationDelay = TimeSpan.Zero }).RotateSecretAsync(App(cloud));
        }
        Assert.Equal(new[] { "graph.microsoft.us", "graph.microsoft.com", "microsoftgraph.chinacloudapi.cn" }, handler.Requests.Select(request => request.RequestUri!.Host));
    }

    [Fact]
    public void AnSmtpProfileWithAnEmptyServerEntryIsReportedNotThrown() {
        MailProfile profile = AppOnlyMailTokenTests.Profile(MailProfileKind.Smtp, "client");
        profile.Settings["cloud"] = "Global";
        profile.SmtpDelivery = new SmtpDeliveryOptions { Servers = new() { null! } };
        Assert.Contains(MailProfileValidator.Validate(profile).Errors, error => error.Contains("cannot be null"));
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.OK)]
    public async Task ADeletionWithoutAnAnswerIsASuccess(HttpStatusCode status) {
        var handler = Share(new RecordingHandler(new HttpResponseMessage(status) { Content = new ByteArrayContent(Array.Empty<byte>()) }));
        await MicrosoftGraphUtils.RemoveEventAsync(Token(MicrosoftCloud.Global), "u", "e");
        Assert.Equal(HttpMethod.Delete, handler.Requests.Single().Method);
    }

    [Theory]
    [InlineData(null, MicrosoftCloud.Global)]
    [InlineData("usgov", MicrosoftCloud.USGov)]
    public async Task GraphProfile_ConnectsToTheCloudItNames(string? setting, MicrosoftCloud expected) {
        MailProfile profile = AppOnlyMailTokenTests.Profile(MailProfileKind.Graph, Guid.NewGuid().ToString());
        if (setting != null) profile.Settings["cloud"] = setting;
        GraphCredential? used = null;
        var factory = new GraphSessionFactory(new AppSignInSecretStore((MailSecretNames.ClientSecret, "secret")), (_, credential, _) => {
            used = credential;
            return Task.FromResult(new OAuthCredential { AccessToken = "token" });
        });

        using GraphSession session = await factory.ConnectAsync(profile);

        Assert.Equal(expected, used!.Cloud);
        Assert.Equal(expected, session.Credential!.Cloud);
        Assert.Equal(expected, session.GraphCredential!.Cloud);
    }

    [Fact]
    public async Task AProfileCannotMoveItsStoredSecretsToAnotherCloud() {
        MailProfile Work(string? cloud) {
            MailProfile profile = AppOnlyMailTokenTests.Profile(MailProfileKind.Graph, "client");
            if (cloud != null) profile.Settings["cloud"] = cloud;
            return profile;
        }

        Assert.Equal("cloud", MailProfileCredentialContextGuard.GetChangedSetting(Work(null), Work("USGov")));
        Assert.Null(MailProfileCredentialContextGuard.GetChangedSetting(Work(null), Work("Global")));

        // The profile names a server outside the cloud, so the app must not even ask for a token.
        MailProfile imap = AppOnlyMailTokenTests.Profile(MailProfileKind.Imap, "client");
        imap.Settings["cloud"] = "China";
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new ImapSessionFactory(new AppSignInSecretStore((MailSecretNames.ClientSecret, "secret")),
            (_, _) => throw new NotSupportedException()).ConnectAsync(imap));
        Assert.Contains("partner.outlook.cn", error.Message);
    }

    [Theory]
    [InlineData("UTC", "2026-12-24T11:00:00.0000000")]
    [InlineData("Tokyo Standard Time", "2026-12-24T20:00:00.0000000")]
    public async Task AutomaticReplies_AreReadWithTheirSchedule(string zone, string start) {
        var handler = Share(new RecordingHandler(Json($"{{\"status\":\"alwaysEnabled\",\"externalAudience\":\"contactsOnly\",\"scheduledStartDateTime\":{{\"dateTime\":\"{start}\",\"timeZone\":\"{zone}\"}},\"internalReplyMessage\":\"In\",\"externalReplyMessage\":\"Out\"}}")));

        GraphAutomaticReplies replies = await MicrosoftGraphUtils.GetAutomaticRepliesAsync(Token(MicrosoftCloud.China), "u");

        Assert.Equal("https://microsoftgraph.chinacloudapi.cn/v1.0/users/u/mailboxSettings/automaticRepliesSetting", handler.Requests.Single().RequestUri!.AbsoluteUri);
        Assert.Equal((GraphAutomaticReplyStatus.AlwaysEnabled, GraphAutomaticReplyAudience.ContactsOnly, "In", "Out"), (replies.Status, replies.ExternalAudience, replies.InternalMessage, replies.ExternalMessage));
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 11, 0, 0, TimeSpan.Zero), replies.Start);
        Assert.Null(replies.End);
    }

    private static RecordingHandler Share(RecordingHandler handler) {
        HandlerField.SetValue(SharedClient, handler);
        return handler;
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static GraphCredential Token(MicrosoftCloud cloud) => new() { ClientId = "client", DirectoryId = "tenant", AccessToken = "token", Cloud = cloud };

    private static GraphCredential App(MicrosoftCloud cloud) => new() { ClientId = Guid.NewGuid().ToString(), DirectoryId = TenantId, ClientSecret = "secret", Cloud = cloud };

    private static X509Certificate2 Certificate() {
        using RSA key = RSA.Create(2048);
        return new CertificateRequest("CN=Test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }
}
