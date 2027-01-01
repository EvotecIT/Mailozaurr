using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;

namespace Mailozaurr;

/// <summary>
/// The one rule for sending through an HTTP provider: repeat only what the provider certainly did not take,
/// and wait at least as long as it asks.
/// </summary>
internal static class HttpRetryPolicy {
    /// <summary>Sends until the provider accepts the message or it must not be sent again.</summary>
    /// <remarks>Each attempt prepares its own request. Nothing was sent when that fails, so its error goes to the caller as it is.</remarks>
    /// <returns>The accepted result, or the last failure.</returns>
    internal static async Task<(SmtpResult? Accepted, Exception? Failure)> SubmitAsync(
        Func<Task<HttpRequestMessage>> prepare,
        Func<HttpRequestMessage, Task<SmtpResult>> send,
        int retryCount,
        bool retryAlways,
        int baseDelayMilliseconds,
        double backoff,
        int maxDelayMilliseconds,
        int jitterMilliseconds,
        Action<Exception> log,
        CancellationToken cancellationToken) {
        for (int attempt = 0; ; attempt++) {
            Exception failure;
            using HttpRequestMessage request = await prepare().ConfigureAwait(false);
            try {
                return (await send(request).ConfigureAwait(false), null);
            } catch (Exception ex) when (IsTransportFailure(ex) && !cancellationToken.IsCancellationRequested) {
                failure = ex;
            }
            log(failure);
            bool repeat = attempt < retryCount && IsUnsubmitted(failure) && (retryAlways || IsRetryable(failure))
                && !AsksToWaitTooLong(GetRetryAfter(failure));
            if (!repeat) return (null, failure);
            await DelayAsync(baseDelayMilliseconds, backoff, attempt, maxDelayMilliseconds, jitterMilliseconds,
                cancellationToken, GetRetryAfter(failure)).ConfigureAwait(false);
        }
    }

    /// <summary>Queues a message that was certainly not sent, then throws the failure or returns it as a result.</summary>
    /// <param name="failure">Failure of the last attempt.</param>
    /// <param name="throwOnFailure">Whether the caller wants an exception.</param>
    /// <param name="queue">Saves the message for the time the server asked to wait, and returns its queue identifier.</param>
    /// <param name="createResult">Creates a failed result with the given error.</param>
    internal static async Task<SmtpResult> FailAsync(Exception failure, bool throwOnFailure,
        Func<TimeSpan, Task<string?>> queue, Func<string, SmtpResult> createResult) {
        TimeSpan? retryAfter = GetRetryAfter(failure);
        bool unknown = !IsUnsubmitted(failure);
        string? queuedId = unknown ? null : await queue(retryAfter ?? TimeSpan.Zero).ConfigureAwait(false);
        if (throwOnFailure) {
            if (unknown) throw CreateUnknown(failure);
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
        SmtpResult result = createResult(unknown ? CreateUnknown(failure).Message : DescribeWait(failure.Message, retryAfter));
        result.MessageId = queuedId;
        result.Queued = queuedId != null;
        result.DeliveryUnknown = unknown;
        result.DeliveryRejected = !unknown;
        result.IsTransient = IsRetryable(failure);
        result.RetryAfter = retryAfter;
        return result;
    }

    /// <summary>Sends a queued message once. The queue holds it when its delivery is unknown.</summary>
    internal static async Task SubmitQueuedAsync(HttpClient client, HttpRequestMessage request, string provider, CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        try {
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return;
            string error = await ProviderResponseParser.ReadContentAsync(response, cancellationToken).ConfigureAwait(false);
            throw CreateFailure(response, $"{provider} returned {(int)response.StatusCode} ({response.StatusCode}): {error}");
        } catch (Exception ex) when (IsTransportFailure(ex) && !IsUnsubmitted(ex)) {
            throw CreateUnknown(ex);
        }
    }

    internal static bool IsTransportFailure(Exception exception) => exception is HttpRequestException or OperationCanceledException or IOException;

    // A final send POST can have reached the provider even if a gateway or client lost its response.
    internal static bool IsRejection(HttpStatusCode status) =>
        (int)status is >= 400 and < 500 && (int)status != 408;

    /// <summary>Whether the provider certainly did not take the message: it refused it, or the connection was never made.</summary>
    internal static bool IsUnsubmitted(Exception exception) {
        if (exception is ProviderHttpRequestException response) return IsRejection(response.StatusCode);
        if (exception is not HttpRequestException request) return false;
#if NET8_0_OR_GREATER
        if (request.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError) return true;
#endif
        return request.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused or SocketError.HostNotFound or SocketError.TryAgain }
            or WebException { Status: WebExceptionStatus.NameResolutionFailure or WebExceptionStatus.ProxyNameResolutionFailure
                or WebExceptionStatus.TrustFailure or WebExceptionStatus.SecureChannelFailure };
    }

    /// <summary>Whether the same message can succeed later: the provider asked to slow down, or the connection was never made.</summary>
    internal static bool IsRetryable(Exception exception) => exception is ProviderHttpRequestException response
        ? response.IsThrottled
        : IsUnsubmitted(exception);

    /// <summary>Returns the wait the server asked for.</summary>
    internal static TimeSpan? GetRetryAfter(Exception exception) => (exception as IServerWait)?.RetryAfter;

    /// <summary>The longest wait a server can ask for that is still made. After a longer one the caller gets the error with the time.</summary>
    internal static readonly TimeSpan MaximumServerWait = TimeSpan.FromMinutes(5);

    internal static bool AsksToWaitTooLong(TimeSpan? requested) => requested > MaximumServerWait;

    /// <summary>Adds the requested wait to an error message when nobody waits for it here.</summary>
    internal static string DescribeWait(string message, TimeSpan? requested) => AsksToWaitTooLong(requested)
        ? $"{message} The server asks to wait {Math.Ceiling(requested!.Value.TotalMinutes).ToString("N0", CultureInfo.InvariantCulture)} minutes before the next request."
        : message;

    /// <summary>Reads the Retry-After header, as seconds or as a date. Null means there is none or its time has passed.</summary>
    internal static TimeSpan? ReadRetryAfter(HttpResponseMessage response) {
        if (!response.Headers.TryGetValues("Retry-After", out var values)) return null;
        string value = values.FirstOrDefault()?.Trim() ?? string.Empty;
        if (value.Length > 0 && value.All(character => character is >= '0' and <= '9')) {
            // A number that is too large must not read as no wait at all.
            return TimeSpan.FromSeconds(int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) ? seconds : int.MaxValue);
        }
        if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset date)) return null;
        TimeSpan wait = date - DateTimeOffset.UtcNow;
        return wait > TimeSpan.Zero ? wait : null;
    }

    /// <summary>Creates an exception with the status and the requested wait of a provider response.</summary>
    /// <param name="response">Response of the provider.</param>
    /// <param name="message">Error text.</param>
    /// <param name="throttled">Whether the content asks to slow down, although the status is not 429.</param>
    internal static HttpRequestException CreateFailure(HttpResponseMessage response, string message, bool throttled = false) =>
        new ProviderHttpRequestException(message, response.StatusCode, throttled || (int)response.StatusCode == 429, ReadRetryAfter(response));

    internal static MailDeliveryUnknownException CreateUnknown(Exception failure) => new(
        $"Delivery is unknown, because the provider may have received the message. Check with the provider before sending it again. {failure.Message}", failure);

    /// <summary>
    /// Delays before the next attempt using bounded exponential backoff and jitter, or longer when the server asks for it.
    /// </summary>
    internal static Task DelayAsync(
        int baseDelayMilliseconds,
        double backoff,
        int attempt,
        int maxDelayMilliseconds,
        int jitterMilliseconds,
        CancellationToken cancellationToken,
        TimeSpan? requested = null) {
        var delay = RetryDelayCalculator.Calculate(
            baseDelayMilliseconds,
            backoff,
            attempt,
            maxDelayMilliseconds,
            jitterMilliseconds);
        if (requested > delay) delay = requested.Value;
        return delay > TimeSpan.Zero
            ? Task.Delay(delay, cancellationToken)
            : Task.CompletedTask;
    }

    internal sealed class ProviderHttpRequestException : HttpRequestException, IServerWait {
#if NET5_0_OR_GREATER
        internal ProviderHttpRequestException(string message, HttpStatusCode statusCode, bool throttled, TimeSpan? retryAfter)
            : base(message, null, statusCode) {
#else
        internal ProviderHttpRequestException(string message, HttpStatusCode statusCode, bool throttled, TimeSpan? retryAfter)
            : base(message) {
            StatusCode = statusCode;
#endif
            IsThrottled = throttled;
            RetryAfter = retryAfter;
        }

#if NET5_0_OR_GREATER
        internal new HttpStatusCode StatusCode => base.StatusCode!.Value;
#else
        internal HttpStatusCode StatusCode { get; }
#endif
        internal bool IsThrottled { get; }
        public TimeSpan? RetryAfter { get; }
    }
}

/// <summary>An error of a server that can ask to wait before the next request.</summary>
internal interface IServerWait {
    TimeSpan? RetryAfter { get; }
}
