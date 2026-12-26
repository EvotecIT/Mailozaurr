using MimeKit;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Mailozaurr {

    /// <summary>
    /// Utility helpers for working with the Microsoft Graph API.
    /// </summary>
    public static partial class MicrosoftGraphUtils {
        // Following a redirect could take a secret or a token to another host. Graph and Entra answer these requests themselves.
        private static readonly HttpClientHandler HttpHandler = new() { AllowAutoRedirect = false };
        private static volatile HttpClient HttpClient = CreateHttpClient(100);
        private static readonly ConcurrentDictionary<string, GraphAuthorization> TokenCache = new();
        internal static readonly GraphTokenMemoryCache MemoryTokenCache = new(TokenCache);
        internal static Func<MicrosoftCloud, string, string, string, string, IEnumerable<string>?, Task<GraphAuthorization>> AcquireGraphCertificateTokenAsyncFunc { get; set; } = AcquireGraphCertificateTokenAsyncDefault;
        internal static Func<MicrosoftCloud, string, string, byte[], string, IEnumerable<string>?, Task<GraphAuthorization>> AcquireGraphCertificateBytesTokenAsyncFunc { get; set; } = AcquireGraphCertificateBytesTokenAsyncDefault;
        internal static Func<MicrosoftCloud, string, string, string, IEnumerable<string>?, Task<GraphAuthorization>> AcquireGraphCertificatePemTokenAsyncFunc { get; set; } = AcquireGraphCertificatePemTokenAsyncDefault;
        private static readonly GraphRequestLimiter RequestLimiter = new(5);

        /// <summary>
        /// Gets or sets the maximum number of concurrent HTTP requests allowed.
        /// </summary>
        /// <remarks>
        /// This is a process-wide limit. Setting this property affects all Graph operations in the
        /// current AppDomain. Existing requests retain admission when the limit is reduced;
        /// subsequent requests wait until capacity is available.
        /// </remarks>
        public static int MaxConcurrentRequests {
            get => RequestLimiter.Limit;
            set {
                if (value <= 0) {
                    throw new ArgumentOutOfRangeException(nameof(MaxConcurrentRequests));
                }
                RequestLimiter.Limit = value;
            }
        }

        internal static GraphRequestLimiter ConcurrencySemaphore => RequestLimiter;

        internal static string GetEndpointBase(GraphEndpoint endpoint) =>
            MicrosoftCloudEndpoints.For(MicrosoftCloud.Global).GetGraphAddress(endpoint);

        private static string GraphV1(GraphCredential credential) =>
            MicrosoftCloudEndpoints.For(credential.Cloud).GetGraphAddress();

        /// <summary>Signs in to Microsoft Graph in the cloud of the credential and returns the Authorization header value.</summary>
        internal static Task<string> ConnectGraphAsync(GraphCredential credential, CancellationToken cancellationToken = default) =>
            ConnectO365GraphAsync(credential, credential.DirectoryId, MicrosoftCloudEndpoints.For(credential.Cloud).GraphResource, cancellationToken);

        private static TimeSpan GetRetryAfterDelay(HttpResponseMessage response) {
            if (response.Headers.TryGetValues("Retry-After", out var values)) {
                var value = System.Linq.Enumerable.FirstOrDefault(values);
                if (int.TryParse(value, out var seconds)) {
                    return TimeSpan.FromSeconds(seconds);
                }
                if (DateTimeOffset.TryParse(value, out var date)) {
                    var diff = date - DateTimeOffset.UtcNow;
                    return diff > TimeSpan.Zero ? diff : TimeSpan.Zero;
                }
            }
            return TimeSpan.Zero;
        }

        /// <summary>
        /// Gets or sets the timeout for HTTP operations in seconds.
        /// </summary>
        public static int TimeoutSeconds {
            get => (int)HttpClient.Timeout.TotalSeconds;
            set {
                // A client that has sent a request refuses another timeout. A new one shares its connections,
                // and requests already on their way keep theirs.
                if (value != TimeoutSeconds) HttpClient = CreateHttpClient(value);
            }
        }

        private static HttpClient CreateHttpClient(int timeoutSeconds) =>
            new(HttpHandler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(timeoutSeconds) };

        static MicrosoftGraphUtils() {
            AppDomain.CurrentDomain.ProcessExit += (_, _) => HttpHandler.Dispose();
        }

        internal static void ResetOAuthHelperOverrides() {
            AcquireGraphCertificateTokenAsyncFunc = AcquireGraphCertificateTokenAsyncDefault;
            AcquireGraphCertificateBytesTokenAsyncFunc = AcquireGraphCertificateBytesTokenAsyncDefault;
            AcquireGraphCertificatePemTokenAsyncFunc = AcquireGraphCertificatePemTokenAsyncDefault;
        }

        private static Task<GraphAuthorization> AcquireGraphCertificateTokenAsyncDefault(MicrosoftCloud cloud, string clientId, string tenantDomain, string certificatePath, string certificatePassword, IEnumerable<string>? scopes) =>
            OAuthHelpers.AcquireGraphCertificateTokenAsync(cloud, clientId, tenantDomain, certificatePath, certificatePassword, scopes);

        private static Task<GraphAuthorization> AcquireGraphCertificateBytesTokenAsyncDefault(MicrosoftCloud cloud, string clientId, string tenantDomain, byte[] certificateBytes, string certificatePassword, IEnumerable<string>? scopes) =>
            OAuthHelpers.AcquireGraphCertificateTokenAsync(cloud, clientId, tenantDomain, certificateBytes, certificatePassword, scopes);

        private static Task<GraphAuthorization> AcquireGraphCertificatePemTokenAsyncDefault(MicrosoftCloud cloud, string clientId, string tenantDomain, string pemPath, IEnumerable<string>? scopes) =>
            OAuthHelpers.AcquireGraphCertificatePemTokenAsync(cloud, clientId, tenantDomain, pemPath, scopes);

        private static async Task CacheGraphAuthorizationAsync(string key, string clientId, GraphAuthorization authorization) {
            TokenCache[key] = authorization;
            await OAuthTokenCache.SetAsync($"graph:{key}", new OAuthCredential {
                UserName = clientId,
                AccessToken = authorization.AccessToken,
                ExpiresOn = authorization.ExpiresOn
            }).ConfigureAwait(false);
        }

        internal static string BuildGraphTokenCacheKey(
            GraphCredential credential,
            string tenantDomain,
            string resource) {
            if (credential == null) {
                throw new ArgumentNullException(nameof(credential));
            }

            string certificateBytesHash = credential.CertificateBytes == null
                ? string.Empty
                : ComputeSha256Hex(credential.CertificateBytes);
            string identity = string.Join(
                "\n",
                credential.ClientId ?? string.Empty,
                tenantDomain ?? string.Empty,
                resource ?? string.Empty,
                credential.CertificatePath ?? string.Empty,
                credential.CertificatePemPath ?? string.Empty,
                certificateBytesHash,
                credential.Certificate?.GetCertHashString() ?? string.Empty,
                credential.CertificateThumbprint ?? string.Empty,
                credential.CertificateStoreLocation.ToString(),
                credential.CertificateStoreName.ToString(),
                credential.ClientSecret ?? string.Empty);
            // Keys of the worldwide cloud stay as they were, so its stored tokens are still found.
            if (credential.Cloud != MicrosoftCloud.Global) identity += "\n" + credential.Cloud;

            return $"v2:{ComputeSha256Hex(Encoding.UTF8.GetBytes(identity))}";
        }

        private static string ComputeSha256Hex(byte[] value) {
            using var sha256 = SHA256.Create();
            byte[] hash = sha256.ComputeHash(value);
            var builder = new StringBuilder(hash.Length * 2);
            foreach (byte item in hash) {
                builder.Append(item.ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
            }
            return builder.ToString();
        }
        /// <summary>
        /// Converts a credential string (username@directory, or username@directory|cloud) and secret to a GraphCredential object.
        /// </summary>
        public static GraphCredential ConvertFromGraphCredential(string username, string password) {
            if (username == null) {
                throw new ArgumentNullException(nameof(username));
            }

            if (string.IsNullOrWhiteSpace(username)) {
                throw new ArgumentException("Value cannot be null or whitespace.", nameof(username));
            }

            if (password == null) {
                throw new ArgumentNullException(nameof(password));
            }

            if (string.IsNullOrWhiteSpace(password)) {
                throw new ArgumentException("Value cannot be null or whitespace.", nameof(password));
            }

            username = username.Trim();
            MicrosoftCloud? cloud = GraphCredential.TakeCloud(ref username);
            var parts = username.Split('@');
            if (parts.Length != 2) {
                throw new ArgumentException("Invalid credential format. Expected 'clientid@directoryid'.");
            }

            GraphCredential credential = GraphCredential.FromUserNameParts(parts[0], parts[1], password);
            credential.Cloud = cloud ?? MicrosoftCloud.Global;
            return credential;
        }

        /// <summary>
        /// Connects to O365 Graph and returns the Authorization header value ("Bearer ...").
        /// </summary>
        /// <remarks>Signs in to the cloud of <see cref="GraphCredential.Cloud"/>. For Microsoft Graph in another cloud than the worldwide one, set the resource to its <see cref="MicrosoftCloudEndpoints.GraphResource"/>.</remarks>
        public static async Task<string> ConnectO365GraphAsync(GraphCredential credential, string tenantDomain, string resource = "https://manage.office.com", CancellationToken cancellationToken = default) {
            cancellationToken.ThrowIfCancellationRequested();
            if (credential.UseManagedIdentity) {
                // The default resource is another API. Its token would only fail later, on the first Graph request.
                if (resource.TrimEnd('/').Equals("https://manage.office.com", StringComparison.OrdinalIgnoreCase)) {
                    throw new ArgumentException($"A managed identity signs in to Microsoft Graph. Set the resource to '{MicrosoftCloudEndpoints.For(credential.Cloud).GraphResource}'.", nameof(resource));
                }
                // Kept by MSAL in memory only: the token belongs to this machine and needs no stored secret to renew.
                GraphAuthorization identity = await ManagedIdentityTokenClient.GetAuthorizationAsync(credential, resource, cancellationToken, HttpClient.Timeout).ConfigureAwait(false);
                return $"{identity.TokenType} {identity.AccessToken}";
            }
            if (credential.Certificate != null && !credential.Certificate.HasPrivateKey) {
                throw new InvalidOperationException(AuthenticationFailure);
            }
            var delegatedAccessToken = credential.AccessToken;
            if (delegatedAccessToken != null && delegatedAccessToken.Trim().Length > 0) {
                var accessToken = delegatedAccessToken.Trim();
                return accessToken.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                    ? accessToken
                    : $"Bearer {accessToken}";
            }

            string key = BuildGraphTokenCacheKey(credential, tenantDomain, resource);
            if (TokenCache.TryGetValue(key, out var cached) && cached.ExpiresOn > DateTimeOffset.UtcNow.AddMinutes(5)) {
                return $"{cached.TokenType} {cached.AccessToken}";
            }
            var cachedFile = await OAuthTokenCache.GetAsync($"graph:{key}").ConfigureAwait(false);
            if (cachedFile != null && cachedFile.ExpiresOn > DateTimeOffset.UtcNow.AddMinutes(5)) {
                TokenCache[key] = new GraphAuthorization { AccessToken = cachedFile.AccessToken, TokenType = "Bearer", ExpiresOn = cachedFile.ExpiresOn };
                return $"Bearer {cachedFile.AccessToken}";
            }
            if (credential.Certificate != null || !string.IsNullOrWhiteSpace(credential.CertificateThumbprint)) {
                using var authentication = new GraphAuthenticationClient(new GraphCredential {
                    ClientId = credential.ClientId, DirectoryId = tenantDomain, Certificate = credential.Certificate,
                    CertificateThumbprint = credential.CertificateThumbprint,
                    CertificateStoreLocation = credential.CertificateStoreLocation, CertificateStoreName = credential.CertificateStoreName,
                    Cloud = credential.Cloud
                }, scopes: new[] { $"{resource}/.default" });
                GraphAuthorization certificateAuthorization = await authentication.GetAuthorizationAsync(cancellationToken).ConfigureAwait(false);
                await CacheGraphAuthorizationAsync(key, credential.ClientId, certificateAuthorization).ConfigureAwait(false);
                return $"{certificateAuthorization.TokenType} {certificateAuthorization.AccessToken}";
            }
            if (!string.IsNullOrWhiteSpace(credential.CertificatePath)) {
                var scopes = new[] { $"{resource}/.default" };
                var auth = await AcquireGraphCertificateTokenAsyncFunc(
                    credential.Cloud,
                    credential.ClientId,
                    tenantDomain,
                    credential.CertificatePath!,
                    credential.CertificatePassword ?? string.Empty,
                    scopes).ConfigureAwait(false);
                await CacheGraphAuthorizationAsync(key, credential.ClientId, auth).ConfigureAwait(false);
                return $"{auth.TokenType} {auth.AccessToken}";
            }
            if (credential.CertificateBytes != null) {
                var scopes = new[] { $"{resource}/.default" };
                var auth = await AcquireGraphCertificateBytesTokenAsyncFunc(
                    credential.Cloud,
                    credential.ClientId,
                    tenantDomain,
                    credential.CertificateBytes,
                    credential.CertificatePassword ?? string.Empty,
                    scopes).ConfigureAwait(false);
                await CacheGraphAuthorizationAsync(key, credential.ClientId, auth).ConfigureAwait(false);
                return $"{auth.TokenType} {auth.AccessToken}";
            }
            if (!string.IsNullOrWhiteSpace(credential.CertificatePemPath)) {
                var scopes = new[] { $"{resource}/.default" };
                var auth = await AcquireGraphCertificatePemTokenAsyncFunc(
                    credential.Cloud,
                    credential.ClientId,
                    tenantDomain,
                    credential.CertificatePemPath!,
                    scopes).ConfigureAwait(false);
                await CacheGraphAuthorizationAsync(key, credential.ClientId, auth).ConfigureAwait(false);
                return $"{auth.TokenType} {auth.AccessToken}";
            }

            GraphAuthorization authorization = await AcquireClientCredentialsAuthorizationAsync(
                credential, tenantDomain, resource, HttpClient, cancellationToken).ConfigureAwait(false);
            await CacheGraphAuthorizationAsync(key, credential.ClientId, authorization).ConfigureAwait(false);
            return $"{authorization.TokenType} {authorization.AccessToken}";
        }
        /// <summary>
        /// Connects to O365 Graph with retry logic and returns the Authorization header value.
        /// </summary>
        public static async Task<string> ConnectO365GraphWithRetryAsync(
            GraphCredential credential,
            string tenantDomain,
            int retryCount,
            int retryDelayMilliseconds,
            double retryDelayBackoff,
            string resource = "https://manage.office.com",
            CancellationToken cancellationToken = default) {
            int attempts = 0;
            while (true) {
                try {
                    return await ConnectO365GraphAsync(credential, tenantDomain, resource, cancellationToken).ConfigureAwait(false);
                } catch (Exception ex) {
                    LoggingMessages.Logger.WriteWarning($"Connect-EmailGraph - {ex.Message}");
                    if ((!Helpers.IsTransient(ex)) || attempts >= retryCount) {
                        throw;
                    }
                    var delay = (int)Math.Round(retryDelayMilliseconds * Math.Pow(retryDelayBackoff, attempts));
                    if (delay > 0) {
                        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                    }
                }
                attempts++;
            }
        }

        /// <summary>
        /// Builds a full URI from base, path, and query parameters.
        /// </summary>
        public static string BuildGraphUri(GraphEndpoint endpoint, string path, IDictionary<string, string>? queryParameters = null) =>
            BuildGraphUri(GetEndpointBase(endpoint), path, queryParameters);

        /// <summary>Builds a relative Microsoft Graph path from individually escaped path segments.</summary>
        /// <param name="segments">Raw path segments. Separators, query delimiters, and fragments are escaped as data.</param>
        /// <returns>A rooted relative path safe to append to a Microsoft Graph endpoint.</returns>
        public static string BuildGraphPath(params string[] segments) {
            if (segments == null) throw new ArgumentNullException(nameof(segments));
            if (segments.Length == 0) return "/";

            var builder = new StringBuilder();
            foreach (string segment in segments) {
                if (string.IsNullOrWhiteSpace(segment)) {
                    throw new ArgumentException("Graph path segments cannot be empty.", nameof(segments));
                }
                builder.Append('/');
                builder.Append(Uri.EscapeDataString(segment));
            }
            return builder.ToString();
        }

        /// <summary>
        /// Builds a full URI from base, path, and query parameters.
        /// </summary>
        public static string BuildGraphUri(string baseUri, string path, IDictionary<string, string>? queryParameters = null) {
            var uriBuilder = new StringBuilder();
            uriBuilder.Append(baseUri.TrimEnd('/'));
            if (!string.IsNullOrWhiteSpace(path)) {
                if (!path.StartsWith("/")) uriBuilder.Append('/');
                uriBuilder.Append(path);
            }
            if (queryParameters != null && queryParameters.Count > 0) {
                var first = true;
                foreach (var kvp in queryParameters) {
                    if (string.IsNullOrWhiteSpace(kvp.Value)) continue;
                    uriBuilder.Append(first ? '?' : '&');
                    uriBuilder.Append(Uri.EscapeDataString(kvp.Key));
                    uriBuilder.Append('=');
                    uriBuilder.Append(Uri.EscapeDataString(kvp.Value));
                    first = false;
                }
            }
            return uriBuilder.ToString();
        }

        /// <summary>
        /// Invokes a REST API call to Microsoft Graph and returns the result as a JsonDocument.
        /// </summary>
        /// <remarks>Redirects are not followed. An answer without content, such as the one to a deletion, gives an empty object.</remarks>
        public static async Task<JsonDocument> InvokeGraphApiAsync(
            string method,
            string uri,
            IDictionary<string, string>? headers = null,
            string? body = null,
            CancellationToken cancellationToken = default) {
            await ConcurrencySemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            HttpResponseMessage? response = null;
            try {
                for (var attempt = 0; attempt < 2; attempt++) {
                    using var request = new HttpRequestMessage(new HttpMethod(method), uri);
                    if (headers != null) {
                        foreach (var kvp in headers) request.Headers.TryAddWithoutValidation(kvp.Key, kvp.Value);
                    }
                    if (!string.IsNullOrWhiteSpace(body) &&
                        (request.Method == HttpMethod.Post || request.Method == HttpMethod.Put || request.Method.Method.Equals("PATCH", StringComparison.OrdinalIgnoreCase))) {
                        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                    }
                    response = await HttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
                    if ((int)response.StatusCode != 429 || attempt == 1) break;
                    var delay = GetRetryAfterDelay(response);
                    response.Dispose();
                    response = null;
                    if (delay > TimeSpan.Zero) await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }
#if NET5_0_OR_GREATER
                var responseContent = await response!.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
#else
                var responseContent = await response!.Content.ReadAsStringAsync().ConfigureAwait(false);
#endif
                if (!response.IsSuccessStatusCode) {
                    TimeSpan retryAfter = GetRetryAfterDelay(response);
                    throw new GraphApiException(
                        response.StatusCode,
                        $"InvokeGraphApiAsync - Error: {response.StatusCode} - {responseContent}",
                        responseContent,
                        retryAfter > TimeSpan.Zero ? retryAfter : null);
                }
                // A deletion succeeds with 204 and no content.
                bool isEmpty = response.StatusCode == HttpStatusCode.NoContent || responseContent.Length == 0 && method.Equals("DELETE", StringComparison.OrdinalIgnoreCase);
                return JsonDocument.Parse(isEmpty ? "{}" : responseContent);
            } finally {
                response?.Dispose();
                ConcurrencySemaphore.Release();
            }
        }

        /// <summary>Sends a request with a token of <paramref name="cloud"/>. An address outside that cloud, such as one from a next link, is refused.</summary>
        internal static Task<JsonDocument> InvokeGraphApiAsync(
            MicrosoftCloud cloud,
            string method,
            string uri,
            IDictionary<string, string>? headers = null,
            string? body = null,
            CancellationToken cancellationToken = default) =>
            InvokeGraphApiAsync(method, MicrosoftCloudEndpoints.For(cloud).RequireGraph(uri), headers, body, cancellationToken);

        /// <summary>
        /// Sends multiple requests to Microsoft Graph in a single batch.
        /// </summary>
        public static async Task<IReadOnlyList<GraphBatchResult>> SendBatchAsync(GraphCredential credential, IEnumerable<GraphBatchRequest> requests, CancellationToken cancellationToken = default) {
            var token = await ConnectGraphAsync(credential, cancellationToken).ConfigureAwait(false);
            return await SendAuthorizedBatchAsync(credential.Cloud, token, requests, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task<IReadOnlyList<GraphBatchResult>> SendAuthorizedBatchAsync(MicrosoftCloud cloud, string token,
            IEnumerable<GraphBatchRequest> requests, CancellationToken cancellationToken) {
            var headers = new Dictionary<string, string> { { "Authorization", token } };
            var batchPayload = new GraphBatchPayload {
                Requests = requests.Select(r => new GraphBatchRequestPayload {
                    Id = r.Id,
                    Method = r.Method.ToString(),
                    Url = r.Url.TrimStart('/'),
                    Headers = r.Headers,
                    Body = r.Body
                }).ToList()
            };
            var jsonBody = JsonSerializer.Serialize(batchPayload, GraphJsonContext.Default.GraphBatchPayload);
            var batchUri = BuildGraphUri(MicrosoftCloudEndpoints.For(cloud).GetGraphAddress(), "/$batch");
            using var doc = await InvokeGraphApiAsync(cloud, "POST", batchUri, headers, jsonBody, cancellationToken).ConfigureAwait(false);
            var results = new List<GraphBatchResult>();
            if (doc.RootElement.TryGetProperty("responses", out var responses) && responses.ValueKind == JsonValueKind.Array) {
                foreach (var item in responses.EnumerateArray()) {
                    var result = new GraphBatchResult();
                    if (item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String) result.Id = idEl.GetString() ?? string.Empty;
                    if (item.TryGetProperty("status", out var statusEl) && statusEl.TryGetInt32(out var status)) result.Status = status;
                    if (item.TryGetProperty("headers", out var headersEl) && headersEl.ValueKind == JsonValueKind.Object) {
                        var h = new Dictionary<string, string>();
                        foreach (var prop in headersEl.EnumerateObject()) {
                            if (prop.Value.ValueKind == JsonValueKind.String) h[prop.Name] = prop.Value.GetString() ?? string.Empty;
                        }
                        result.Headers = h;
                    }
                    if (item.TryGetProperty("body", out var bodyEl)) {
                        result.Body = bodyEl.Clone();
                    }
                    results.Add(result);
                }
            }
            return results;
        }

        /// <summary>
        /// Removes empty values from a dictionary recursively (null, empty string, empty array, empty dictionary).
        /// </summary>
        public static void RemoveEmptyValues(IDictionary<string, object> dict, HashSet<string>? exclude = null, bool recursive = true, int rerun = 0) {
            exclude ??= new HashSet<string>();
            var keys = dict.Keys.ToList();
            foreach (var key in keys) {
                if (exclude.Contains(key)) continue;
                var value = dict[key];
                if (recursive && value is IDictionary<string, object> subDict) {
                    if (subDict.Count == 0) {
                        dict.Remove(key);
                    } else {
                        RemoveEmptyValues(subDict, exclude, recursive, rerun);
                        if (subDict.Count == 0) dict.Remove(key);
                    }
                } else if (value == null) {
                    dict.Remove(key);
                } else if (value is string s && string.IsNullOrWhiteSpace(s)) {
                    dict.Remove(key);
                } else if (value is System.Collections.IList list && list.Count == 0) {
                    dict.Remove(key);
                } else if (value is IDictionary<string, object> d && d.Count == 0) {
                    dict.Remove(key);
                }
            }
            if (rerun > 0) {
                for (int i = 0; i < rerun; i++) {
                    RemoveEmptyValues(dict, exclude, recursive, 0);
                }
            }
        }

        /// <summary>
        /// Joins a base URI, optional relative URI, and query parameters into a full URI string.
        /// </summary>
        public static string JoinUriQuery(GraphEndpoint endpoint, string? relativeOrAbsoluteUri = null, IDictionary<string, object>? queryParameters = null, bool escapeUriString = false) =>
            JoinUriQuery(GetEndpointBase(endpoint), relativeOrAbsoluteUri, queryParameters, escapeUriString);

        /// <summary>
        /// Joins a base URI, optional relative URI, and query parameters into a full URI string.
        /// </summary>
        public static string JoinUriQuery(string baseUri, string? relativeOrAbsoluteUri = null, IDictionary<string, object>? queryParameters = null, bool escapeUriString = false) {
            if (baseUri == null) {
                throw new ArgumentNullException(nameof(baseUri));
            }
            string url = baseUri.TrimEnd('/');
            if (!string.IsNullOrWhiteSpace(relativeOrAbsoluteUri)) {
                url += "/" + relativeOrAbsoluteUri!.TrimStart('/');
            }
            var uriBuilder = new UriBuilder(url);
            if (queryParameters != null && queryParameters.Count > 0) {
                var query = new StringBuilder();
                bool first = true;
                foreach (var kvp in queryParameters) {
                    if (kvp.Value == null) {
                        continue;
                    }

                    if (!first) {
                        query.Append('&');
                    }

                    query.Append(Uri.EscapeDataString(kvp.Key));
                    query.Append('=');
                    var valueString = kvp.Value.ToString() ?? string.Empty;
                    query.Append(Uri.EscapeDataString(valueString));
                    first = false;
                }
                uriBuilder.Query = query.ToString();
            }
            var result = uriBuilder.Uri.AbsoluteUri;
            if (escapeUriString) {
                if (Uri.TryCreate(result, UriKind.Absolute, out var uri)) {
                    result = uri.GetComponents(UriComponents.AbsoluteUri, UriFormat.UriEscaped);
                } else {
                    result = Uri.EscapeDataString(result);
                }
            }
            return result;
        }

        private static object? ConvertJsonElementToNativeObject(JsonElement element) {
            switch (element.ValueKind) {
                case JsonValueKind.Object:
                    var dict = new Dictionary<string, object>();
                    foreach (var prop in element.EnumerateObject())
                        dict[prop.Name] = ConvertJsonElementToNativeObject(prop.Value)!;
                    return dict;
                case JsonValueKind.Array:
                    var list = new List<object>();
                    foreach (var item in element.EnumerateArray())
                        list.Add(ConvertJsonElementToNativeObject(item)!);
                    return list.ToArray();
                case JsonValueKind.String:
                    return element.GetString();
                case JsonValueKind.Number:
                    if (element.TryGetInt64(out var l)) return l;
                    if (element.TryGetDouble(out var d)) return d;
                    return element.GetRawText();
                case JsonValueKind.True:
                case JsonValueKind.False:
                    return element.GetBoolean();
                case JsonValueKind.Null:
                default:
                    return null;
            }
        }


    }
}
