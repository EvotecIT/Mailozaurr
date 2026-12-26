using System.Net.Http.Headers;
using System.Text;

namespace Mailozaurr;

/// <summary>
/// Sends queued Mailgun messages using the REST API.
/// </summary>
public sealed class MailgunPendingMessageSender : IPendingMessageSender {
    internal const string DomainKey = "Domain";
    internal const string ApiKeyKey = "ApiKey";
    internal const string ApiKeyBase64Key = "ApiKeyBase64";
    internal const string ApiKeyProtectedKey = "ApiKeyProtected";

    private readonly HttpClient httpClient;
    private readonly Uri? endpoint;

    /// <summary>
    /// Initializes a new instance of the <see cref="MailgunPendingMessageSender"/> class.
    /// </summary>
    /// <param name="httpClient">HTTP client used to send requests.</param>
    public MailgunPendingMessageSender(HttpClient? httpClient = null) {
        this.httpClient = httpClient ?? Helpers.SharedHttpClient;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MailgunPendingMessageSender"/> class with another endpoint.
    /// </summary>
    /// <remarks>A queued message can name an endpoint of its own only on a Mailgun server or on the server of <paramref name="endpoint"/>.</remarks>
    /// <param name="httpClient">HTTP client used to send requests.</param>
    /// <param name="endpoint">Address used instead of the Mailgun one, such as a gateway. It must use HTTPS unless it is on this computer.</param>
    public MailgunPendingMessageSender(HttpClient? httpClient, Uri endpoint) : this(httpClient) {
        this.endpoint = PendingMessageEndpoint.RequireSecure(endpoint ?? throw new ArgumentNullException(nameof(endpoint)), nameof(endpoint));
    }

    /// <inheritdoc />
    public async Task SendAsync(PendingMessageRecord record, CancellationToken ct) {
        if (record == null) {
            throw new ArgumentNullException(nameof(record));
        }
        if (string.IsNullOrWhiteSpace(record.MimeMessage)) {
            throw new InvalidOperationException("Pending Mailgun message does not contain MIME content.");
        }
        if (!record.ProviderData.TryGetValue(DomainKey, out var domain) || string.IsNullOrWhiteSpace(domain)) {
            throw new InvalidOperationException("Pending Mailgun message is missing the Mailgun domain.");
        }
        Uri address = PendingMessageEndpoint.Resolve(record, MailgunMimeRequest.GetEndpoint(domain), endpoint, "api.mailgun.net", "api.eu.mailgun.net");
        var apiKey = ResolveApiKey(record.ProviderData);
        using var content = MailgunMimeRequest.CreateContent(MimeTransport.Parse(Convert.FromBase64String(record.MimeMessage)));
        using var request = new HttpRequestMessage(HttpMethod.Post, address) {
            Content = content
        };
        var credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes($"api:{apiKey}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

        using var response = await httpClient.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) {
#if NET5_0_OR_GREATER
            var error = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
#else
            var error = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#endif
            throw HttpRetryPolicy.CreateFailure(
                response.StatusCode,
                $"Mailgun returned {(int)response.StatusCode} ({response.StatusCode}): {error}");
        }
    }

    private static string ResolveApiKey(Dictionary<string, string> providerData) {
        if (providerData.TryGetValue(ApiKeyProtectedKey, out var protectedValue) && !string.IsNullOrWhiteSpace(protectedValue)) {
            var decrypted = CredentialProtection.UnprotectWithFallback(protectedValue);
            if (!string.IsNullOrEmpty(decrypted)) {
                return decrypted;
            }
        }

        if (providerData.TryGetValue(ApiKeyBase64Key, out var encoded) && !string.IsNullOrWhiteSpace(encoded)) {
            var bytes = Convert.FromBase64String(encoded);
            return Encoding.UTF8.GetString(bytes);
        }
        if (providerData.TryGetValue(ApiKeyKey, out var value) && !string.IsNullOrWhiteSpace(value)) {
            return value;
        }
        throw new InvalidOperationException("Pending Mailgun message is missing API key information.");
    }
}
