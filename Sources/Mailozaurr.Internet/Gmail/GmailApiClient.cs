using MimeKit;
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
/// Lightweight client for sending and retrieving messages using Gmail REST API.
/// </summary>
public sealed partial class GmailApiClient : IDisposable {
    private readonly HttpClient _client;
    private readonly Func<CancellationToken, Task<string>>? _refreshToken;
    private readonly OAuthCredential? _credential;
    private readonly bool _disposeClient;
    private string? _refreshedAccessToken;
    private bool _disposed;

    private void ThrowIfDisposed() {
        if (_disposed) {
            throw new ObjectDisposedException(nameof(GmailApiClient));
        }
    }

    /// <summary>
    /// Initializes the client using the provided OAuth credential.
    /// </summary>
    public GmailApiClient(OAuthCredential credential, Func<CancellationToken, Task<string>>? refreshToken = null) {
        if (credential == null) {
            throw new ArgumentNullException(nameof(credential));
        }

        _credential = credential;
        _disposeClient = true;
        _client = new HttpClient {
            BaseAddress = new Uri("https://gmail.googleapis.com/gmail/v1/")
        };
        _refreshToken = refreshToken;
    }

    /// <summary>
    /// Initializes the client using an externally managed <see cref="HttpClient"/>.
    /// </summary>
    /// <remarks>
    /// If <paramref name="client"/> does not specify <see cref="HttpClient.BaseAddress"/>, it will be set to the Gmail v1 endpoint
    /// (or <paramref name="baseAddress"/> if provided).
    /// </remarks>
    /// <param name="client">HTTP client to use for requests.</param>
    /// <param name="refreshToken">Optional delegate used to refresh an access token when a request returns 401/403.</param>
    /// <param name="credential">Optional OAuth credential holding an access token.</param>
    /// <param name="baseAddress">Optional Gmail base address used when <paramref name="client"/> has no base address configured.</param>
    /// <param name="ownsHttpClient">When <c>true</c>, disposing this API client also disposes <paramref name="client"/>.</param>
    public GmailApiClient(
        HttpClient client,
        Func<CancellationToken, Task<string>>? refreshToken = null,
        OAuthCredential? credential = null,
        Uri? baseAddress = null,
        bool ownsHttpClient = false) {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _refreshToken = refreshToken;
        _credential = credential;
        _disposeClient = ownsHttpClient;
        if (_client.BaseAddress == null) {
            _client.BaseAddress = baseAddress ?? new Uri("https://gmail.googleapis.com/gmail/v1/");
        }
    }

    /// <summary>
    /// Repository used to persist messages that require retrying.
    /// </summary>
    public IPendingMessageRepository? PendingMessageRepository { get; set; }

    /// <summary>
    /// When set, sending is simulated and no Gmail request is issued.
    /// </summary>
    public bool DryRun { get; set; }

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
            string content = await ProviderResponseParser.ReadContentAsync(response, cancellationToken).ConfigureAwait(false);
            if (IsRateLimit(response.StatusCode, content)) {
                throw new GmailApiException(response.StatusCode, "Gmail asks to slow down.", content);
            }
            if (_refreshToken != null) {
                string token = await _refreshToken(cancellationToken).ConfigureAwait(false);
                _refreshedAccessToken = token;
                if (_credential != null) {
                    _credential.AccessToken = token;
                }
            }
            throw new GmailAuthenticationException(response.StatusCode, content);
        }
    }

    // Gmail answers some rate limits with 403. Another token does not help there.
    internal static bool IsRateLimit(HttpStatusCode? status, string content) =>
        (int?)status == 429 || status == HttpStatusCode.Forbidden &&
        (content.IndexOf("rateLimitExceeded", StringComparison.OrdinalIgnoreCase) >= 0 || content.IndexOf("dailyLimitExceeded", StringComparison.OrdinalIgnoreCase) >= 0);

    private string? ResolveAccessToken() {
        var token = _credential?.AccessToken ?? _refreshedAccessToken;
        if (!string.IsNullOrEmpty(token)) {
            return token;
        }

        var authorization = _client.DefaultRequestHeaders.Authorization;
        if (authorization != null && authorization.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)) {
            return authorization.Parameter;
        }

        return null;
    }

    private Task<HttpResponseMessage> SendAuthorizedAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        SendAuthorizedAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);

    private Task<HttpResponseMessage> SendAuthorizedAsync(HttpRequestMessage request, HttpCompletionOption completionOption, CancellationToken cancellationToken) {
        // Instance credentials must override shared defaults, including after refresh.
        if (_credential != null || _refreshedAccessToken != null) {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _credential?.AccessToken ?? _refreshedAccessToken);
        }
        return _client.SendAsync(request, completionOption, cancellationToken);
    }

    private async Task<HttpResponseMessage> GetAuthorizedAsync(string uri, CancellationToken cancellationToken) {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        return await SendAuthorizedAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> PostAuthorizedAsync(string uri, HttpContent? content, CancellationToken cancellationToken) {
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = content };
        return await SendAuthorizedAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> DeleteAuthorizedAsync(string uri, CancellationToken cancellationToken) {
        using var request = new HttpRequestMessage(HttpMethod.Delete, uri);
        return await SendAuthorizedAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task QueuePendingMessageAsync(string userId, MimeMessage message, TimeSpan wait, CancellationToken cancellationToken) {
        if (PendingMessageRepository == null) {
            return;
        }

        var accessToken = ResolveAccessToken();
        if (string.IsNullOrEmpty(accessToken)) {
            return;
        }

        if (string.IsNullOrEmpty(message.MessageId)) {
            message.MessageId = MimeKit.Utils.MimeUtils.GenerateMessageId();
        }

        using var stream = new MemoryStream();
        await message.WriteToAsync(stream, cancellationToken).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        var record = new PendingMessageRecord {
            MessageId = PreparedMessage.GetQueueId(message)!,
            MimeMessage = Convert.ToBase64String(stream.ToArray()),
            Timestamp = now,
            NextAttemptAt = now + wait,
            Provider = EmailProvider.Gmail
        };

        var credential = _credential;
        var userName = !string.IsNullOrWhiteSpace(credential?.UserName) ? credential!.UserName : userId;
        var expiresOn = credential?.ExpiresOn ?? DateTimeOffset.MaxValue;
        record.ProviderData[GmailPendingMessageSender.UserIdKey] = userId;
        record.ProviderData[GmailPendingMessageSender.UserNameKey] = userName;
        record.ProviderData[GmailPendingMessageSender.ExpiresOnKey] = expiresOn.ToString("o", CultureInfo.InvariantCulture);

        var protector = CredentialProtection.Default;
        record.ProviderData[GmailPendingMessageSender.AccessTokenProtectedKey] = protector.Protect(accessToken!);
        record.ProviderData.Remove(GmailPendingMessageSender.AccessTokenKey);
        record.ProviderData.Remove(GmailPendingMessageSender.AccessTokenBase64Key);
        var refresh = credential?.RefreshToken;
        if (!string.IsNullOrEmpty(refresh)) {
            record.ProviderData[GmailPendingMessageSender.RefreshTokenProtectedKey] = protector.Protect(refresh!);
        }
        record.ProviderData.Remove(GmailPendingMessageSender.RefreshTokenKey);
        record.ProviderData.Remove(GmailPendingMessageSender.RefreshTokenBase64Key);

        var clientId = credential?.ClientId;
        if (!string.IsNullOrEmpty(clientId)) {
            record.ProviderData[GmailPendingMessageSender.ClientIdKey] = clientId!;
        }

        var clientSecret = credential?.ClientSecret;
        if (!string.IsNullOrEmpty(clientSecret)) {
            record.ProviderData[GmailPendingMessageSender.ClientSecretProtectedKey] = protector.Protect(clientSecret!);
        }

        var serviceJson = credential?.ServiceAccountJson;
        if (!string.IsNullOrEmpty(serviceJson)) {
            record.ProviderData[GmailPendingMessageSender.ServiceAccountJsonProtectedKey] = protector.Protect(serviceJson!);
        }

        var serviceSubject = credential?.ServiceAccountSubject;
        if (!string.IsNullOrEmpty(serviceSubject)) {
            record.ProviderData[GmailPendingMessageSender.ServiceAccountSubjectKey] = serviceSubject!;
        }

        try {
            await PendingMessageRepository.SaveAsync(record, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            LoggingMessages.Logger.WriteWarning($"Failed to persist Gmail pending message: {ex.Message}");
        }
    }

    /// <summary>
    /// Sends the specified MIME message via Gmail API.
    /// </summary>
    /// <exception cref="MailDeliveryUnknownException">Gmail may have received the message, but its answer was lost. Check before sending it again.</exception>
    public Task<GmailMessage> SendAsync(string userId, MimeMessage message, CancellationToken cancellationToken = default) =>
        SendCoreAsync(userId, message, onTransportAttempt: null, cancellationToken);

    internal Task<GmailMessage> SendAsync(
        string userId,
        MimeMessage message,
        Action onTransportAttempt,
        CancellationToken cancellationToken = default) =>
        SendCoreAsync(userId, message, onTransportAttempt ?? throw new ArgumentNullException(nameof(onTransportAttempt)), cancellationToken);

    private async Task<GmailMessage> SendCoreAsync(
        string userId,
        MimeMessage message,
        Action? onTransportAttempt,
        CancellationToken cancellationToken) {
        ThrowIfDisposed();
        if (message == null) {
            throw new ArgumentNullException(nameof(message));
        }
        if (DryRun) {
            return new GmailMessage { Id = string.Empty, ThreadId = string.Empty };
        }
        using var ms = new MemoryStream();
        await message.WriteToAsync(ms, cancellationToken).ConfigureAwait(false);
        using var content = CreateRawContent(ms);
        onTransportAttempt?.Invoke();
        HttpResponseMessage response;
        try {
            response = await PostAuthorizedAsync($"users/{userId}/messages/send", content, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (HttpRetryPolicy.IsTransportFailure(ex) && !cancellationToken.IsCancellationRequested) {
            if (!HttpRetryPolicy.IsUnsubmitted(ex)) throw HttpRetryPolicy.CreateUnknown(ex);
            await QueuePendingMessageAsync(userId, message, TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
            throw;
        }
        using var ownedResponse = response;
        string resultJson = await ProviderResponseParser.ReadContentAsync(response, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) {
            bool throttled = IsRateLimit(response.StatusCode, resultJson);
            if (!throttled) {
                try {
                    await ThrowIfAuthErrorAsync(response, cancellationToken).ConfigureAwait(false);
                } catch (Exception) when (!cancellationToken.IsCancellationRequested) {
                    await QueuePendingMessageAsync(userId, message, TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
                    throw;
                }
            }
            var failure = HttpRetryPolicy.CreateFailure(response, $"Gmail returned {(int)response.StatusCode} ({response.StatusCode}): {resultJson}", throttled);
            if (!HttpRetryPolicy.IsUnsubmitted(failure)) throw HttpRetryPolicy.CreateUnknown(failure);
            if (throttled) {
                await QueuePendingMessageAsync(userId, message, HttpRetryPolicy.GetRetryAfter(failure) ?? TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
            }
            throw failure;
        }
        GmailMessage? result;
        try {
            result = JsonSerializer.Deserialize(resultJson, GmailJsonContext.Default.GmailMessage);
        } catch (JsonException ex) {
            throw new GmailApiException("Failed to parse Gmail API send response.", resultJson, ex);
        }
        if (result is null) {
            throw new InvalidDataException("Gmail API returned an invalid send response.");
        }
        return result;
    }

    // One buffer with the finished request. Separate strings for it took many times the size of the message.
    private static ByteArrayContent CreateRawContent(MemoryStream mime) {
        byte[] start = Encoding.ASCII.GetBytes("{\"raw\":\"");
        byte[] body = new byte[start.Length + System.Buffers.Text.Base64.GetMaxEncodedToUtf8Length((int)mime.Length) + 2];
        start.CopyTo(body, 0);
        System.Buffers.Text.Base64.EncodeToUtf8(new ReadOnlySpan<byte>(mime.GetBuffer(), 0, (int)mime.Length), body.AsSpan(start.Length), out _, out int written);
        int end = start.Length + written;
        while (body[end - 1] == (byte)'=') end--;
        for (int index = start.Length; index < end; index++) {
            if (body[index] == (byte)'+') body[index] = (byte)'-';
            else if (body[index] == (byte)'/') body[index] = (byte)'_';
        }
        body[end++] = (byte)'"';
        body[end++] = (byte)'}';
        var content = new ByteArrayContent(body, 0, end);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return content;
    }
}
