using System.Net;
using System.Net.Http;
using System.Text;

namespace Mailozaurr.Tests.SentMessages;

public sealed class SendGridPendingMessageSenderTests {
    private sealed class TestHandler : HttpMessageHandler {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler;

        public TestHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) {
            this.handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    [Fact]
    public async Task SendAsync_PostsJsonPayloadWithBearerToken() {
        Uri? requestUri = null;
        string? authorization = null;
        string? payload = null;
        var handler = new TestHandler(async (request, _) => {
            requestUri = request.RequestUri;
            authorization = request.Headers.Authorization?.ToString();
            payload = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent(string.Empty) };
        });
        using var httpClient = new HttpClient(handler);
        var sender = new SendGridPendingMessageSender(httpClient);

        var json = "{\"personalizations\":[]}";
        var record = new PendingMessageRecord();
        record.ProviderData[SendGridPendingMessageSender.MessageJsonKey] = json;
        record.ProviderData[SendGridPendingMessageSender.ApiKeyBase64Key] = Convert.ToBase64String(Encoding.UTF8.GetBytes("SG.API"));

        await sender.SendAsync(record, CancellationToken.None);

        Assert.Equal(new Uri("https://api.sendgrid.com/v3/mail/send"), requestUri);
        Assert.Equal("Bearer SG.API", authorization);
        Assert.Equal(json, payload);
    }

    [Theory]
    [InlineData("https://collector.example.test/v3/mail/send", null, null)]
    [InlineData("http://api.sendgrid.com/v3/mail/send", null, null)]
    [InlineData("https://api.sendgrid.com:8443/v3/mail/send", null, null)]
    [InlineData("https://api.sendgrid.com@collector.example.test/", null, null)]
    [InlineData("http://127.0.0.1:8080/", null, null)]
    [InlineData("https://collector.example.test/", "https://gateway.example.test/send", null)]
    [InlineData("https://api.eu.sendgrid.com/v3/mail/send", null, "https://api.eu.sendgrid.com/v3/mail/send")]
    [InlineData("https://gateway.example.test/other", "https://gateway.example.test/send", "https://gateway.example.test/other")]
    [InlineData(null, "https://gateway.example.test/send", "https://gateway.example.test/send")]
    [InlineData(null, "http://127.0.0.1:8080/send", "http://127.0.0.1:8080/send")]
    public Task TheApiKeyOnlyGoesToTheProviderOrTheConfiguredServer(string? recorded, string? configured, string? expected) =>
        PendingMessageEndpointProof.AssertAsync(EmailProvider.SendGrid, client => new SendGridPendingMessageSender(client, configured == null ? null : new Uri(configured)), recorded, expected);

    [Fact]
    public void AnEndpointWithoutHttpsIsRefused() =>
        Assert.Throws<ArgumentException>(() => new SendGridPendingMessageSender(endpoint: new Uri("http://gateway.example.test/send")));
}
