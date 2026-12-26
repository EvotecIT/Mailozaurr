using System.Linq;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using MailKit;
using MimeKit;

namespace Mailozaurr.Tests;

[Collection("GraphCollection")]
public class GraphSafeRetryRegressionTests {
    private const string Marker = "synthetic-private-provider-failure";

    [Fact]
    public async Task ConnectWithRetry_TransportFailure_RetriesWithoutExposingDetails() {
        int calls = 0;
        using var handler = new Handler((_, _) => {
            if (++calls < 3) throw new HttpRequestException(Marker);
            return Task.FromResult(Token());
        });
        using var http = new StaticHttpScope(handler);
        var messages = new List<string>();
        InternalLogger logger = LoggingMessages.Logger;
        EventHandler<LogEventArgs> listener = (_, args) => messages.Add(args.Message);
        logger.OnWarningMessage += listener;
        try {
            string token = await MicrosoftGraphUtils.ConnectO365GraphWithRetryAsync(Credential(), "tenant", 2, 0, 1);
            Assert.Equal("Bearer synthetic-token", token);
            Assert.Equal(3, calls);
            Assert.Equal(2, messages.Count);
            Assert.DoesNotContain(Marker, string.Join(" ", messages));
        } finally {
            logger.OnWarningMessage -= listener;
        }
    }

    [Theory]
    [InlineData(false, 504)]
    [InlineData(true, 504)]
    [InlineData(false, 408)]
    [InlineData(false, 503)]
    [InlineData(true, null)]
    [InlineData(false, null)]
    [InlineData(false, 0)]
    public async Task FinalSend_UnknownDelivery_DoesNotRetryOrFallBack(bool draft, int? statusCode) {
        int sends = 0;
        int fallbackCalls = 0;
        using var handler = new Handler((request, _) => {
            if (draft && !request.RequestUri!.AbsolutePath.EndsWith("/send", StringComparison.Ordinal)) {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent("{\"id\":\"draft\"}") });
            }
            sends++;
            if (!statusCode.HasValue) throw new HttpRequestException(Marker);
            if (statusCode == 0) throw new TaskCanceledException(Marker);
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)statusCode.Value));
        });
        using var graph = Session(handler, true);
        graph.RetryAlways = true;
        graph.WithSendPolicy(new GraphSendPolicy { MaxConcurrency = 0, MaxRetries = 2, BaseDelayMs = 0, JitterMs = 0, EnableSmtpFallback = true });
        graph.WithSmtpFallback(() => {
            fallbackCalls++;
            return new Smtp { DryRun = true };
        });
        GraphSmtpResult result = draft ? await graph.SendMessageDraftAsync() : await graph.SendMessageAsync();
        Assert.Equal(1, sends);
        Assert.Equal(0, fallbackCalls);
        Assert.False(result.Status);
        Assert.True(result.DeliveryUnknown);
        Assert.Contains("message trace", result.Error);
        Assert.DoesNotContain(Marker, Diagnostics(graph, result));
    }

    [Theory]
    [InlineData(0, 1, false)]
    [InlineData(1, 2, true)]
    public async Task Send_ThrottledSubmission_RespectsRetryBudget(int maxRetries, int expectedPosts, bool accepted) {
        int sends = 0;
        using var graph = Session(new Handler((_, _) => Task.FromResult(++sends == 1
            ? new HttpResponseMessage((HttpStatusCode)429) { Content = new BrokenResponseContent() }
            : new HttpResponseMessage(HttpStatusCode.Accepted))), false);
        graph.WithSendPolicy(new GraphSendPolicy { MaxRetries = maxRetries, BaseDelayMs = 0, JitterMs = 0 });

        var result = await graph.SendMessageAsync();

        Assert.Equal(expectedPosts, sends);
        Assert.Equal(accepted, result.DeliveryAccepted);
        Assert.False(result.DeliveryUnknown);
    }

    [Theory]
    [InlineData("301", 302)]
    [InlineData("2592000", 2592001)]
    [InlineData("99999999999", int.MaxValue)]
    [InlineData("date", 2592001)]
    public async Task AWaitOverFiveMinutes_IsReportedInsteadOfMade(string retryAfter, int maximumSeconds) {
        var requests = new List<string>();
        if (retryAfter == "date") retryAfter = DateTimeOffset.UtcNow.AddDays(30).ToString("r", System.Globalization.CultureInfo.InvariantCulture);
        using var handler = new Handler((request, _) => {
            requests.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(Throttled(retryAfter));
        });
        using var http = new StaticHttpScope(handler);
        void AssertReported(GraphApiException failure) {
            Assert.InRange(failure.RetryAfter!.Value, TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(maximumSeconds));
            Assert.Contains("asks to wait", failure.Message);
        }

        AssertReported(await Assert.ThrowsAsync<GraphApiException>(() => Promptly(MicrosoftGraphUtils.InvokeGraphApiAsync("GET", "https://graph.microsoft.com/v1.0/me"))));
        AssertReported(await Assert.ThrowsAsync<GraphApiException>(() => Promptly(MicrosoftGraphUtils.ConnectO365GraphWithRetryAsync(Credential(), "tenant", 3, 0, 1))));
        using var graph = Session(handler, false);
        graph.RetryAlways = true;
        graph.WithSendPolicy(new GraphSendPolicy { MaxRetries = 3, BaseDelayMs = 0, JitterMs = 0 });
        GraphSmtpResult result = await Promptly(graph.SendMessageAsync());

        Assert.True(result.DeliveryRejected);
        Assert.Contains("asks to wait", result.Error);
        Assert.Equal(3, requests.Count);
    }

    [Fact]
    public async Task AWaitOfFiveMinutes_CanBeCanceled() {
        using var cancellation = new CancellationTokenSource();
        using var http = new StaticHttpScope(new Handler((_, _) => {
            cancellation.CancelAfter(50);
            return Task.FromResult(Throttled("300"));
        }));

        Task<JsonDocument> request = MicrosoftGraphUtils.InvokeGraphApiAsync("GET", "https://graph.microsoft.com/v1.0/me", cancellationToken: cancellation.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Promptly(request));
    }

    [Theory]
    [InlineData(429, 2)]
    [InlineData(503, 1)]
    public async Task ARejectedSignIn_KeepsTheWaitTheServerAsksFor(int status, int expectedRequests) {
        int requests = 0;
        using var client = new HttpClient(new Handler((_, _) => {
            HttpResponseMessage response = Throttled(++requests < expectedRequests ? "0" : "120");
            response.StatusCode = (HttpStatusCode)status;
            return Task.FromResult(response);
        }));

        var failure = await Assert.ThrowsAsync<GraphApiException>(() => MicrosoftGraphUtils.AcquireClientCredentialsAuthorizationAsync(
            Credential(), "tenant", "https://graph.microsoft.com", client, CancellationToken.None));

        Assert.Equal(TimeSpan.FromSeconds(120), failure.RetryAfter);
        Assert.Equal(expectedRequests, requests);
    }

    [Fact]
    public async Task ConnectWithRetry_ServerError_IsRetriedAfterTheRequestedWait() {
        int calls = 0;
        using var http = new StaticHttpScope(new Handler((_, _) => {
            if (++calls > 1) return Task.FromResult(Token());
            HttpResponseMessage unavailable = Throttled("1");
            unavailable.StatusCode = HttpStatusCode.ServiceUnavailable;
            return Task.FromResult(unavailable);
        }));
        var elapsed = System.Diagnostics.Stopwatch.StartNew();

        Assert.Equal("Bearer synthetic-token", await MicrosoftGraphUtils.ConnectO365GraphWithRetryAsync(Credential(), "tenant", 1, 0, 1));

        Assert.Equal(2, calls);
        Assert.InRange(elapsed.ElapsedMilliseconds, 900, 60_000);
    }

    /// <summary>Fails instead of waiting along when a request makes a long wait after all.</summary>
    private static async Task<T> Promptly<T>(Task<T> request) {
        Assert.True(await Task.WhenAny(request, Task.Delay(TimeSpan.FromSeconds(30))) == request, "The request still waits.");
        return await request;
    }

    private static HttpResponseMessage Throttled(string retryAfter) {
        var response = new HttpResponseMessage((HttpStatusCode)429) { Content = new StringContent(string.Empty) };
        // The way HttpClient adds the headers it receives, so a number that is too large stays.
        Assert.True(response.Headers.TryAddWithoutValidation("Retry-After", retryAfter));
        return response;
    }

    [Theory]
    [InlineData(429, false)]
    [InlineData(401, true)]
    public async Task SendDraft_WhenReadingErrorOrRefreshingFails_PreservesRejection(int status, bool refreshFails) {
        int requests = 0;
        var refreshError = new InvalidOperationException(Marker);
        using var client = new HttpClient(new Handler((request, _) => {
            Assert.EndsWith("/me/messages/draft/send", request.RequestUri!.AbsolutePath);
            requests++;
            var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new BrokenResponseContent() };
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(4));
            return Task.FromResult(response);
        }));
        using var graph = new GraphApiClient(client, refreshToken: refreshFails ? _ => throw refreshError : null);

        var failure = await Assert.ThrowsAsync<GraphApiException>(() => graph.SendDraftMessageAsync("draft"));

        Assert.Equal(1, requests);
        Assert.Equal((HttpStatusCode)status, failure.StatusCode);
        Assert.Empty(failure.ResponseContent);
        Assert.Equal(TimeSpan.FromSeconds(4), failure.RetryAfter);
        Assert.Same(refreshFails ? refreshError : null, failure.InnerException);
    }

    [Fact]
    public async Task ExistingDraft_RejectedSend_NotifiesWebhookBeforeThrowing() {
        using var graph = Session(new Handler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest))), false);
        graph.CreateMessage();
        using var webhook = new RecordingWebhook();
        graph.WebhookUrl = "https://webhook.example.test/result";

        var failure = await Assert.ThrowsAsync<GraphApiException>(() => graph.SendDraftMessage(new GraphMessage { Id = "draft" }));

        Assert.Equal(HttpStatusCode.BadRequest, failure.StatusCode);
        using var payload = JsonDocument.Parse(Assert.Single(webhook.Payloads));
        Assert.False(payload.RootElement.GetProperty("Status").GetBoolean());
        Assert.False(payload.RootElement.GetProperty("DeliveryUnknown").GetBoolean());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SendBatch_TopLevelFailure_SanitizesOnlyWhenEnabled(bool suppress, bool transport) {
        using var handler = new Handler((request, _) => {
            Assert.EndsWith("/$batch", request.RequestUri!.AbsolutePath);
            if (transport) throw new HttpRequestException(Marker);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent(Marker) });
        });
        using var http = new StaticHttpScope(handler);
        using var graph = Session(new Handler((_, _) => throw new InvalidOperationException("Unexpected session HTTP request.")), suppress);
        graph.Authenticate(new NetworkCredential("client@tenant", "synthetic-secret"));
        http.SeedToken(Credential());
        Exception error = await Assert.ThrowsAnyAsync<Exception>(() => graph.SendMessageBatchAsync());
        if (transport) Assert.IsType<GraphDeliveryUnknownException>(error);
        if (suppress) {
            Assert.DoesNotContain(Marker, error.ToString());
            Assert.Null(error.InnerException);
            if (error is GraphApiException api) {
                Assert.Equal(HttpStatusCode.BadRequest, api.StatusCode);
                Assert.Empty(api.ResponseContent);
            }
        } else {
            Assert.Contains(Marker, error.ToString());
            if (!transport) Assert.Contains(Marker, Assert.IsType<GraphApiException>(error).ResponseContent);
        }
        Assert.DoesNotContain(Marker, Diagnostics(graph));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Send_SmtpFallbackSendFailure_ProtectsLogsAndWebhookOnlyWhenEnabled(bool suppress) {
        var client = new FailingSmtpClient();
        var factory = Smtp.ClientFactory;
        Smtp.ClientFactory = _ => client;
        Smtp smtp;
        try {
            smtp = new Smtp { RetryCount = 0, LogCollector = new LogCollector() };
        } finally {
            Smtp.ClientFactory = factory;
        }
        using var webhook = new RecordingWebhook();
        InternalLogger logger = LoggingMessages.Logger;
        var warnings = new List<string>();
        EventHandler<LogEventArgs> listener = (_, args) => warnings.Add(args.Message);
        logger.OnWarningMessage += listener;
        try {
            using var graph = Session(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("graph failed") })), suppress);
            graph.WebhookUrl = "https://webhook.example.test/result";
            graph.WithSendPolicy(new GraphSendPolicy { MaxConcurrency = 0, MaxRetries = 0, EnableSmtpFallback = true });
            graph.WithSmtpFallback(() => smtp);
            GraphSmtpResult result = await graph.SendMessageAsync();
            Assert.False(result.Status);
            Assert.Equal(1, client.Sends);
            Assert.Same(logger, LoggingMessages.Logger);
            Assert.False(smtp.SuppressDiagnostics);
            Assert.Equal(graph.WebhookUrl, smtp.WebhookUrl);
            string diagnostics = Diagnostics(graph, result) + string.Join(" ", smtp.LogCollector!.Logs.Select(log => log.Message)) + string.Join(" ", warnings);
            Assert.NotEmpty(webhook.Payloads);
            var webhookPayload = string.Join(" ", webhook.Payloads);
            if (suppress) {
                Assert.DoesNotContain(Marker, diagnostics);
                Assert.DoesNotContain(Marker, webhookPayload);
            } else {
                Assert.Contains(Marker, diagnostics);
                Assert.Contains(Marker, webhookPayload);
            }
        } finally {
            logger.OnWarningMessage -= listener;
            smtp.Dispose();
        }
    }

    private sealed class BrokenResponseContent : HttpContent {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new IOException("Synthetic Graph response body was interrupted.");

        protected override bool TryComputeLength(out long length) {
            length = 0;
            return false;
        }
    }

    private sealed class RecordingWebhook : IDisposable {
        private readonly FieldInfo _field = typeof(Helpers).GetField("s_sharedHttpClient", BindingFlags.Static | BindingFlags.NonPublic)!;
        private readonly HttpClient _originalClient;
        private readonly HttpClient _client;
        internal List<string> Payloads { get; } = new();

        internal RecordingWebhook() {
            _originalClient = (HttpClient)_field.GetValue(null)!;
            _client = new HttpClient(new Handler(async (request, _) => {
                Payloads.Add(await request.Content!.ReadAsStringAsync());
                return new HttpResponseMessage(HttpStatusCode.OK);
            }));
            _field.SetValue(null, _client);
        }

        public void Dispose() {
            _field.SetValue(null, _originalClient);
            _client.Dispose();
        }
    }

    private static GraphCredential Credential() => new() { ClientId = "client", ClientSecret = "synthetic-secret", DirectoryId = "tenant" };
    private static HttpResponseMessage Token() => new(HttpStatusCode.OK) {
        Content = new StringContent("{\"access_token\":\"synthetic-token\",\"token_type\":\"Bearer\",\"expires_in\":3600}")
    };
    private static Graph Session(HttpMessageHandler handler, bool suppress) => new Graph(handler) {
        SuppressSensitiveDiagnostics = suppress, From = "sender@example.test", To = new object[] { "recipient@example.test" },
        Subject = "subject", HTML = "body", AccessToken = "synthetic-token", TokenType = "Bearer"
    }.WithSendPolicy(new GraphSendPolicy { MaxConcurrency = 0, MaxRetries = 0, BaseDelayMs = 0, JitterMs = 0 });
    private static string Diagnostics(Graph graph, GraphSmtpResult? result = null) =>
        JsonSerializer.Serialize(result) + string.Join(" ", graph.LogCollector.Logs.Select(log => log.Message));

    private sealed class Handler : HttpMessageHandler {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _send;
        internal Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) => _send = send;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => _send(request, cancellationToken);
    }

    private sealed class FailingSmtpClient : ClientSmtp {
        internal int Sends;
        public override Task<MailKit.SendResult> SendAsync(MimeKit.FormatOptions options, MailKit.ISendRequest request, System.Threading.CancellationToken cancellationToken = default) {
            var message = request.Message;
            Sends++;
            throw new InvalidOperationException(Marker);
        }
    }

    private sealed class StaticHttpScope : IDisposable {
        private readonly HttpClient _client;
        private readonly FieldInfo _handlerField;
        private readonly object _original;
        private readonly ConcurrentDictionary<string, GraphAuthorization> _cache;
        private readonly KeyValuePair<string, GraphAuthorization>[] _previousTokens;
        internal StaticHttpScope(HttpMessageHandler handler) {
            _client = (HttpClient)typeof(MicrosoftGraphUtils).GetField("HttpClient", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            _handlerField = typeof(HttpMessageInvoker).GetField("_handler", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? typeof(HttpMessageInvoker).GetField("handler", BindingFlags.Instance | BindingFlags.NonPublic)!;
            _original = _handlerField.GetValue(_client)!;
            _handlerField.SetValue(_client, handler);
            _cache = (ConcurrentDictionary<string, GraphAuthorization>)typeof(MicrosoftGraphUtils).GetField("TokenCache", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            _previousTokens = _cache.ToArray();
            _cache.Clear();
            OAuthCacheTestHelper.ResetOAuthTokenCache();
            OAuthCacheTestHelper.DeleteOAuthCacheFile();
        }
        internal void SeedToken(GraphCredential credential) => _cache[MicrosoftGraphUtils.BuildGraphTokenCacheKey(credential, "tenant", "https://graph.microsoft.com")] =
            new GraphAuthorization { AccessToken = "synthetic-token", TokenType = "Bearer", ExpiresOn = DateTimeOffset.UtcNow.AddHours(1) };
        public void Dispose() {
            _handlerField.SetValue(_client, _original);
            _cache.Clear();
            foreach (var entry in _previousTokens) _cache[entry.Key] = entry.Value;
            OAuthCacheTestHelper.ResetOAuthTokenCache();
            OAuthCacheTestHelper.DeleteOAuthCacheFile();
        }
    }
}
