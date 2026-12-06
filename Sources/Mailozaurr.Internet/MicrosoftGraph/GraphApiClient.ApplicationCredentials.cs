using System.Globalization;
using System.Security.Cryptography.X509Certificates;

namespace Mailozaurr;

public sealed partial class GraphApiClient {
    private const int CredentialReadAttempts = 3;
    private static readonly TimeSpan CredentialReadMaxBackoff = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CredentialReadMaxRetryAfter = TimeSpan.FromMinutes(5);

    /// <summary>Reads the certificates and client secrets registered on an application.</summary>
    /// <remarks>
    /// Requires <c>Application.Read.All</c>, or <c>Application.ReadWrite.OwnedBy</c> when the application's service
    /// principal owns the application. Throttling and server errors are retried, three attempts in all. A server
    /// <c>Retry-After</c> is honoured as given; when it asks for more than five minutes the error is returned instead,
    /// with <see cref="GraphApiException.RetryAfter"/> set, so the host can schedule the next attempt.
    /// </remarks>
    /// <param name="clientId">The application (client) ID.</param>
    /// <param name="cancellationToken">Cancels the request and retry waits.</param>
    public async Task<GraphApplicationCredentials> GetApplicationCredentialsAsync(string clientId, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        string path = ApplicationPath(clientId) + "?$select=id,appId,keyCredentials,passwordCredentials";
        for (int attempt = 1; ; attempt++) {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            ApplyAuthHeader(request);
            HttpResponseMessage response;
            try {
                response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            } catch (HttpRequestException) when (attempt < CredentialReadAttempts) {
                await Task.Delay(ReadRetryDelay(attempt, null), cancellationToken).ConfigureAwait(false);
                continue;
            }
            using (response) {
                string body = await ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
                int status = (int)response.StatusCode;
                TimeSpan? retryAfter = TryGetRetryAfter(response);
                if ((status == 429 || status >= 500) && attempt < CredentialReadAttempts &&
                    (retryAfter == null || retryAfter.Value <= CredentialReadMaxRetryAfter)) {
                    await Task.Delay(ReadRetryDelay(attempt, retryAfter), cancellationToken).ConfigureAwait(false);
                    continue;
                }
                await ThrowIfAuthErrorAsync(response, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) {
                    throw new GraphApiException(response.StatusCode, $"Graph application read failed ({status}).", body, TryGetRetryAfter(response));
                }
                return ParseApplicationCredentials(body);
            }
        }
    }

    /// <summary>Registers a certificate on the application that signs in, without directory permissions.</summary>
    /// <remarks>
    /// Calls <c>addKey</c> with a proof signed by <paramref name="proofCertificate"/>, which must be a currently valid
    /// certificate of the same application. The request is not retried: a repeated call can register a duplicate.
    /// </remarks>
    /// <param name="clientId">The application (client) ID.</param>
    /// <param name="applicationObjectId">The application object ID, used as the proof issuer.</param>
    /// <param name="newCertificate">The certificate to register; only its public part is sent.</param>
    /// <param name="proofCertificate">A registered certificate with its private key.</param>
    /// <param name="displayName">Optional display name; defaults to the certificate subject.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The registered key credential, including its key ID.</returns>
    public async Task<GraphApplicationKeyCredential> AddApplicationKeyAsync(string clientId, string applicationObjectId,
        X509Certificate2 newCertificate, X509Certificate2 proofCertificate, string? displayName = null, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        if (newCertificate == null) throw new ArgumentNullException(nameof(newCertificate));
        string path = ApplicationPath(clientId) + "/addKey";
        string proof = GraphApplicationKeyProof.Create(proofCertificate, applicationObjectId);
        string json = WriteJsonBody(writer => {
            writer.WriteStartObject("keyCredential");
            writer.WriteString("type", "AsymmetricX509Cert");
            writer.WriteString("usage", "Verify");
            writer.WriteString("key", Convert.ToBase64String(newCertificate.RawData));
            writer.WriteString("displayName", string.IsNullOrWhiteSpace(displayName) ? newCertificate.Subject : displayName!.Trim());
            writer.WriteEndObject();
            writer.WriteNull("passwordCredential");
            writer.WriteString("proof", proof);
        });
        string body = await PostApplicationActionAsync(path, json, "addKey", cancellationToken).ConfigureAwait(false);
        using JsonDocument document = ParseDocument(body, "addKey");
        return ParseKeyCredential(document.RootElement)
            ?? throw new InvalidDataException("Graph addKey response did not contain a key ID.");
    }

    /// <summary>Removes a certificate from the application that signs in, without directory permissions.</summary>
    /// <remarks>The proof must be signed by a certificate that stays registered. The request is not retried.</remarks>
    /// <param name="clientId">The application (client) ID.</param>
    /// <param name="applicationObjectId">The application object ID, used as the proof issuer.</param>
    /// <param name="keyId">The key ID of the certificate to remove.</param>
    /// <param name="proofCertificate">A registered certificate with its private key, other than the one removed.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task RemoveApplicationKeyAsync(string clientId, string applicationObjectId, Guid keyId,
        X509Certificate2 proofCertificate, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        if (keyId == Guid.Empty) throw new ArgumentException("A key ID is required.", nameof(keyId));
        string path = ApplicationPath(clientId) + "/removeKey";
        string proof = GraphApplicationKeyProof.Create(proofCertificate, applicationObjectId);
        string json = WriteJsonBody(writer => {
            writer.WriteString("keyId", keyId.ToString("D"));
            writer.WriteString("proof", proof);
        });
        await PostApplicationActionAsync(path, json, "removeKey", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Adds a client secret to the application.</summary>
    /// <remarks>
    /// Requires <c>Application.ReadWrite.OwnedBy</c> with the application's service principal as an owner of the
    /// application, or <c>Application.ReadWrite.All</c>. The request is not retried: a repeated call adds another secret.
    /// </remarks>
    /// <param name="clientId">The application (client) ID.</param>
    /// <param name="displayName">Optional display name.</param>
    /// <param name="endDateTime">Optional end of validity; Graph defaults to two years.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The new secret, including <see cref="GraphApplicationPasswordCredential.SecretText"/>.</returns>
    public async Task<GraphApplicationPasswordCredential> AddApplicationPasswordAsync(string clientId, string? displayName = null,
        DateTimeOffset? endDateTime = null, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        string path = ApplicationPath(clientId) + "/addPassword";
        string json = WriteJsonBody(writer => {
            writer.WriteStartObject("passwordCredential");
            if (!string.IsNullOrWhiteSpace(displayName)) writer.WriteString("displayName", displayName!.Trim());
            if (endDateTime.HasValue) writer.WriteString("endDateTime", FormatDate(endDateTime.Value));
            writer.WriteEndObject();
        });
        string body = await PostApplicationActionAsync(path, json, "addPassword", cancellationToken).ConfigureAwait(false);
        using JsonDocument document = ParseDocument(body, "addPassword");
        GraphApplicationPasswordCredential? credential = ParsePasswordCredential(document.RootElement);
        if (credential == null || string.IsNullOrEmpty(credential.SecretText)) {
            throw new InvalidDataException("Graph addPassword response did not contain a key ID and secret.");
        }
        return credential;
    }

    /// <summary>Removes a client secret from the application. Needs the same permissions as adding one. Not retried.</summary>
    /// <param name="clientId">The application (client) ID.</param>
    /// <param name="keyId">The key ID of the secret to remove.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task RemoveApplicationPasswordAsync(string clientId, Guid keyId, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        if (keyId == Guid.Empty) throw new ArgumentException("A key ID is required.", nameof(keyId));
        string path = ApplicationPath(clientId) + "/removePassword";
        string json = WriteJsonBody(writer => writer.WriteString("keyId", keyId.ToString("D")));
        await PostApplicationActionAsync(path, json, "removePassword", cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> PostApplicationActionAsync(string path, string json, string action, CancellationToken cancellationToken) {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        ApplyAuthHeader(request);
        using HttpResponseMessage response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        await ThrowIfAuthErrorAsync(response, cancellationToken).ConfigureAwait(false);
        // SendAsync has already buffered the response. Once Graph has answered, read it even if the caller cancels:
        // an addPassword secret or an addKey key ID is returned only in this response.
        string body = await ReadBodyAsync(response, CancellationToken.None).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) {
            throw new GraphApiException(response.StatusCode, $"Graph {action} failed ({(int)response.StatusCode}).", body, TryGetRetryAfter(response));
        }
        return body;
    }

    private static string ApplicationPath(string clientId) =>
        "applications(appId='" + GraphApplicationIdentifiers.NormalizeGuid(clientId, nameof(clientId)) + "')";

    // A server Retry-After is used as given; only the local backoff is capped.
    private static TimeSpan ReadRetryDelay(int attempt, TimeSpan? retryAfter) {
        if (retryAfter.HasValue) return retryAfter.Value < TimeSpan.Zero ? TimeSpan.Zero : retryAfter.Value;
        TimeSpan backoff = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
        return backoff > CredentialReadMaxBackoff ? CredentialReadMaxBackoff : backoff;
    }

    private static async Task<string> ReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken) {
        // .NET Framework leaves Content null on responses created without a body, such as some 204 replies.
        if (response.Content == null) return string.Empty;
#if NET5_0_OR_GREATER
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
#else
        cancellationToken.ThrowIfCancellationRequested();
        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#endif
    }

    private static string WriteJsonBody(Action<Utf8JsonWriter> write) {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string FormatDate(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static JsonDocument ParseDocument(string body, string action) {
        try {
            return JsonDocument.Parse(body);
        } catch (JsonException ex) {
            throw new InvalidDataException($"Failed to parse Graph {action} response.", ex);
        }
    }

    private static GraphApplicationCredentials ParseApplicationCredentials(string body) {
        using JsonDocument document = ParseDocument(body, "application");
        JsonElement root = document.RootElement;
        string? id = TryGetString(root, "id");
        if (id == null) throw new InvalidDataException("Graph returned an application without an id.");
        var keys = new List<GraphApplicationKeyCredential>();
        if (root.TryGetProperty("keyCredentials", out JsonElement keyArray) && keyArray.ValueKind == JsonValueKind.Array) {
            foreach (JsonElement item in keyArray.EnumerateArray()) {
                GraphApplicationKeyCredential? key = ParseKeyCredential(item);
                if (key != null) keys.Add(key);
            }
        }
        var passwords = new List<GraphApplicationPasswordCredential>();
        if (root.TryGetProperty("passwordCredentials", out JsonElement passwordArray) && passwordArray.ValueKind == JsonValueKind.Array) {
            foreach (JsonElement item in passwordArray.EnumerateArray()) {
                GraphApplicationPasswordCredential? password = ParsePasswordCredential(item);
                if (password != null) passwords.Add(password);
            }
        }
        return new GraphApplicationCredentials {
            Id = id, AppId = TryGetString(root, "appId") ?? string.Empty, KeyCredentials = keys, PasswordCredentials = passwords
        };
    }

    private static GraphApplicationKeyCredential? ParseKeyCredential(JsonElement item) {
        if (!Guid.TryParse(TryGetString(item, "keyId"), out Guid keyId)) return null;
        return new GraphApplicationKeyCredential {
            KeyId = keyId,
            DisplayName = TryGetString(item, "displayName"),
            StartDateTime = TryGetDateTimeOffset(item, "startDateTime"),
            EndDateTime = TryGetDateTimeOffset(item, "endDateTime"),
            Type = TryGetString(item, "type"),
            Usage = TryGetString(item, "usage"),
            Thumbprint = DecodeThumbprint(TryGetString(item, "customKeyIdentifier"))
        };
    }

    private static GraphApplicationPasswordCredential? ParsePasswordCredential(JsonElement item) {
        if (!Guid.TryParse(TryGetString(item, "keyId"), out Guid keyId)) return null;
        return new GraphApplicationPasswordCredential {
            KeyId = keyId,
            DisplayName = TryGetString(item, "displayName"),
            StartDateTime = TryGetDateTimeOffset(item, "startDateTime"),
            EndDateTime = TryGetDateTimeOffset(item, "endDateTime"),
            Hint = TryGetString(item, "hint"),
            SecretText = TryGetString(item, "secretText")
        };
    }

    // Graph reports a certificate's SHA-1 thumbprint as base64 binary in customKeyIdentifier.
    private static string? DecodeThumbprint(string? customKeyIdentifier) {
        if (customKeyIdentifier == null) return null;
        try {
            byte[] bytes = Convert.FromBase64String(customKeyIdentifier);
            return bytes.Length == 20 ? BitConverter.ToString(bytes).Replace("-", string.Empty) : null;
        } catch (FormatException) {
            return null;
        }
    }
}
