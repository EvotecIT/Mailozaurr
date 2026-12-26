using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Mailozaurr;

/// <summary>
/// Classification, waiting and backoff helpers for Microsoft Graph requests.
/// </summary>
internal static class GraphRetryHelper {
    private const int StatusRequestTimeout = 408;
    private const int StatusTooManyRequests = 429;
    private const int StatusServerErrorMin = 500;
    private const int StatusServerErrorMax = 599;
    private static readonly string[] ThrottleMarkers = new[]
    {
        "ApplicationThrottled",
        "MailboxConcurrency",
        "TooManyRequests",
        "Throttled"
    };

    // A final send POST can have reached Exchange even if a gateway or client lost its response.
    internal static bool IsSendRejection(HttpStatusCode status) =>
        (int)status is >= 400 and < 500 && (int)status != StatusRequestTimeout;

    internal static bool IsUnsubmittedSend(Exception exception) {
        if (exception is GraphApiException response) return IsSendRejection(response.StatusCode);
        if (exception is not HttpRequestException request) return false;
#if NET8_0_OR_GREATER
        if (request.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError) return true;
#endif
        return request.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused or SocketError.HostNotFound or SocketError.TryAgain }
            or WebException { Status: WebExceptionStatus.NameResolutionFailure or WebExceptionStatus.ProxyNameResolutionFailure
                or WebExceptionStatus.TrustFailure or WebExceptionStatus.SecureChannelFailure };
    }

    internal static bool IsRetryableSendRejection(Exception exception) => exception is GraphApiException response
        ? (int)response.StatusCode == StatusTooManyRequests
        : IsUnsubmittedSend(exception);

    // Error details are optional once the server's status is known. Bound the
    // read independently because HttpClient stops timing out at response headers.
    internal static async Task<string> ReadSendErrorContentAsync(HttpResponseMessage response,
        TimeSpan timeout, CancellationToken cancellationToken) {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try {
            var read = ProviderResponseParser.ReadContentAsync(response, deadline.Token);
#if NET5_0_OR_GREATER
            return await read.WaitAsync(deadline.Token).ConfigureAwait(false);
#else
            var canceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = deadline.Token.Register(() => canceled.TrySetResult(true));
            if (await Task.WhenAny(read, canceled.Task).ConfigureAwait(false) == read)
                return await read.ConfigureAwait(false);
            _ = read.ContinueWith(task => _ = task.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return string.Empty;
#endif
        } catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException) {
            return string.Empty;
        }
    }

    /// <summary>The longest wait a server can ask for that is still made. After a longer one the caller gets the error with the time.</summary>
    internal static readonly TimeSpan MaximumServerWait = TimeSpan.FromMinutes(5);

    /// <summary>Whether the server asks to wait longer than <see cref="MaximumServerWait"/>. The request must not be repeated then.</summary>
    internal static bool AsksToWaitTooLong(Exception exception) => AsksToWaitTooLong((exception as GraphApiException)?.RetryAfter);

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

    /// <summary>Returns the wait before a command repeats a request: the configured one, or a longer one the server asked for.</summary>
    internal static TimeSpan GetRetryDelay(Exception exception, int configuredMilliseconds) {
        TimeSpan configured = TimeSpan.FromMilliseconds(Math.Max(0, configuredMilliseconds));
        return exception is GraphApiException { RetryAfter: { } requested } && requested > configured ? requested : configured;
    }

    internal static bool IsThrottled(Exception ex) {
        if (ex is GraphApiException gex) {
            if ((int)gex.StatusCode == StatusTooManyRequests) {
                return true;
            }
            var parsed = GraphApiErrorParser.Parse(gex.ResponseContent, gex.StatusCode);
            var code = parsed?.Error?.Code ?? string.Empty;
            foreach (var marker in ThrottleMarkers) {
                if (code.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            if (!string.IsNullOrWhiteSpace(parsed?.Raw)) {
                foreach (var marker in ThrottleMarkers) {
                    if (parsed!.Raw.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
        }

        if (ex is HttpRequestException httpEx) {
#if NET5_0_OR_GREATER
            if (httpEx.StatusCode.HasValue && (int)httpEx.StatusCode.Value == StatusTooManyRequests)
                return true;
#endif
        }

        return false;
    }

    internal static bool IsTransient(Exception ex) {
        if (IsThrottled(ex)) {
            return true;
        }

        if (ex is GraphApiException gex) {
            var code = (int)gex.StatusCode;
            if (code == StatusRequestTimeout || code == StatusTooManyRequests)
                return true;
            if (code >= StatusServerErrorMin && code <= StatusServerErrorMax)
                return true;

            var parsed = GraphApiErrorParser.Parse(gex.ResponseContent, gex.StatusCode);
            var message = parsed?.Error?.Message ?? parsed?.Raw ?? string.Empty;
            if (message.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (message.IndexOf("temporarily", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (message.IndexOf("gateway", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (message.IndexOf("503", StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }

        // Fall back to generic library-wide transient classification.
        return Helpers.IsTransient(ex);
    }

    /// <summary>
    /// Calculate exponential backoff delay with optional jitter and cap.
    /// </summary>
    internal static TimeSpan CalculateDelay(GraphSendPolicy policy, int attempt) =>
        RetryDelayCalculator.Calculate(
            policy.BaseDelayMs,
            2.0,
            attempt,
            policy.MaxDelayMs,
            policy.JitterMs);
}
