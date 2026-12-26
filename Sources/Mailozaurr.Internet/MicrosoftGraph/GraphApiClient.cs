using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Mailozaurr;

/// <summary>
/// Lightweight client for interacting with Microsoft Graph REST API using a bearer access token.
/// </summary>
/// <remarks>
/// This is a minimal helper focused on reusable primitives needed by apps (for example, managing webhook subscriptions).
/// </remarks>
public sealed partial class GraphApiClient : IDisposable {
    private const string ImmutableIdPreference = "IdType=\"ImmutableId\"";
    private readonly HttpClient _client;
    private readonly Func<CancellationToken, Task<string>>? _refreshToken;
    private readonly OAuthCredential? _credential;
    private readonly bool _disposeClient;
    private readonly Uri? _requestBaseAddress;
    private bool _disposed;

    /// <summary>Configured Microsoft Graph API base address.</summary>
    public Uri BaseAddress => _requestBaseAddress ?? _client.BaseAddress ?? DefaultBaseAddress(_credential);

    private static Uri DefaultBaseAddress(OAuthCredential? credential) =>
        MicrosoftCloudEndpoints.For(credential?.Cloud ?? MicrosoftCloud.Global).GraphBaseAddress;

    private static void RequireCloud(OAuthCredential? credential, Uri baseAddress) {
        if (credential != null && credential.Cloud != MicrosoftCloud.Global) MicrosoftCloudEndpoints.For(credential.Cloud).RequireGraph(baseAddress.AbsoluteUri);
    }

    private static bool IsSameOrigin(Uri address, Uri origin) =>
        address.Scheme == origin.Scheme && address.Port == origin.Port && address.UserInfo.Length == 0 &&
        address.Host.Equals(origin.Host, StringComparison.OrdinalIgnoreCase);

    /// <summary>Refuses an upload address that is neither part of the Microsoft 365 cloud in use nor the configured server.</summary>
    private Uri RequireUploadAddress(string uploadUrl) {
        Uri origin = BaseAddress;
        MicrosoftCloudEndpoints endpoints = MicrosoftCloudEndpoints.FindByGraph(origin) ?? MicrosoftCloudEndpoints.For(_credential?.Cloud ?? MicrosoftCloud.Global);
        if (Uri.TryCreate(uploadUrl, UriKind.Absolute, out Uri? address) && IsSameOrigin(address, origin)) return address;
        return new Uri(endpoints.RequireUpload(uploadUrl));
    }

    private void ThrowIfDisposed() {
        if (_disposed) {
            throw new ObjectDisposedException(nameof(GraphApiClient));
        }
    }

    private void ApplyAuthHeader(HttpRequestMessage request) {
        if (_requestBaseAddress != null && request.RequestUri != null && !request.RequestUri.IsAbsoluteUri)
            request.RequestUri = new Uri(_requestBaseAddress, request.RequestUri);
        // Next and delta links are absolute, and a stored delta link can come from anywhere.
        if (request.RequestUri is { IsAbsoluteUri: true } address && !IsSameOrigin(address, BaseAddress)) {
            throw new InvalidDataException($"The request was not sent, because '{address.Scheme}://{address.Authority}' is not the configured Microsoft Graph address '{BaseAddress}'.");
        }
        request.Headers.TryAddWithoutValidation("Prefer", ImmutableIdPreference);

        // Avoid mutating HttpClient.DefaultRequestHeaders.Authorization (thread-safety + token refresh semantics).
        // If no credential was provided, we assume the caller configured auth on the HttpClient itself.
        if (_credential != null && !string.IsNullOrWhiteSpace(_credential.AccessToken) && request.Headers.Authorization == null) {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _credential.AccessToken);
        }
    }

    /// <summary>
    /// Initializes the client using the provided OAuth credential.
    /// </summary>
    /// <param name="credential">OAuth credential holding an access token.</param>
    /// <param name="refreshToken">
    /// Optional delegate used to refresh an access token when a request returns 401/403.
    /// Note: the client updates its Authorization header (and the credential's AccessToken, if provided), but does not retry the failed request automatically.
    /// </param>
    /// <param name="baseAddress">Optional Graph base address (defaults to the v1.0 endpoint of <see cref="OAuthCredential.Cloud"/>).</param>
    public GraphApiClient(
        OAuthCredential credential,
        Func<CancellationToken, Task<string>>? refreshToken = null,
        Uri? baseAddress = null) {
        _credential = credential ?? throw new ArgumentNullException(nameof(credential));
        _refreshToken = refreshToken;
        _disposeClient = true;
        baseAddress ??= DefaultBaseAddress(credential);
        RequireCloud(credential, baseAddress);
        // Following a redirect could take the request to another host.
        _client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = baseAddress };
    }

    // Upload adapters must support caller-owned clients whose requests have already
    // started. Resolve Graph requests locally without changing their BaseAddress.
    internal GraphApiClient(HttpClient client, OAuthCredential credential, Uri requestBaseAddress) {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _credential = credential ?? throw new ArgumentNullException(nameof(credential));
        _requestBaseAddress = requestBaseAddress ?? throw new ArgumentNullException(nameof(requestBaseAddress));
        RequireCloud(credential, requestBaseAddress);
    }

    /// <summary>
    /// Initializes the client using an externally managed <see cref="HttpClient"/>.
    /// </summary>
    /// <remarks>
    /// If <paramref name="client"/> does not specify <see cref="HttpClient.BaseAddress"/>, it will be set to the Graph v1.0 endpoint
    /// (or <paramref name="baseAddress"/> if provided).
    /// </remarks>
    /// <param name="client">HTTP client to use for requests. It must not follow redirects, because a redirect could take a request to another host.</param>
    /// <param name="refreshToken">Optional delegate used to refresh an access token when a request returns 401/403.</param>
    /// <param name="credential">Optional OAuth credential holding an access token.</param>
    /// <param name="baseAddress">Optional Graph base address used when <paramref name="client"/> has no base address configured.</param>
    /// <param name="ownsHttpClient">When <c>true</c>, disposing this API client also disposes <paramref name="client"/>.</param>
    public GraphApiClient(
        HttpClient client,
        Func<CancellationToken, Task<string>>? refreshToken = null,
        OAuthCredential? credential = null,
        Uri? baseAddress = null,
        bool ownsHttpClient = false) {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _refreshToken = refreshToken;
        _credential = credential;
        _disposeClient = ownsHttpClient;
        RequireCloud(credential, _client.BaseAddress ?? baseAddress ?? DefaultBaseAddress(credential));
        if (_client.BaseAddress == null) {
            _client.BaseAddress = baseAddress ?? DefaultBaseAddress(credential);
        }
    }

    /// <inheritdoc />
    public void Dispose() {
        if (_disposed) {
            return;
        }

        if (_disposeClient) {
            _client.Dispose();
        }

        _disposed = true;
        GC.SuppressFinalize(this);
    }

    private async Task ThrowIfAuthErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken) {
        if (response.StatusCode == HttpStatusCode.Unauthorized ||
            response.StatusCode == HttpStatusCode.Forbidden) {
            await RefreshAuthenticationAsync(cancellationToken).ConfigureAwait(false);
#if NET5_0_OR_GREATER
            string content = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
#else
            string content = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#endif
            throw new GraphApiException(response.StatusCode, "Graph authentication failed.", content);
        }
    }

    private async Task RefreshAuthenticationAsync(CancellationToken cancellationToken) {
        if (_refreshToken == null) return;
        string token = await _refreshToken(cancellationToken).ConfigureAwait(false);
        if (_credential != null) _credential.AccessToken = token;
    }

    private static TimeSpan? TryGetRetryAfter(HttpResponseMessage response) {
        if (response.Headers?.RetryAfter == null) {
            return null;
        }
        if (response.Headers.RetryAfter.Delta.HasValue) {
            return response.Headers.RetryAfter.Delta.Value;
        }
        if (response.Headers.RetryAfter.Date.HasValue) {
            var utc = response.Headers.RetryAfter.Date.Value.ToUniversalTime();
            var now = DateTimeOffset.UtcNow;
            if (utc > now) {
                return utc - now;
            }
        }
        return null;
    }





}
