namespace Mailozaurr;

/// <summary>
/// Policy controlling how Graph send operations are throttled and retried.
/// </summary>
public sealed class GraphSendPolicy {
    /// <summary>Maximum number of concurrent Graph HTTP requests. Applies globally.</summary>
    public int MaxConcurrency { get; set; } = 2;

    /// <summary>Maximum number of retries after a retryable failure. Zero disables retries.</summary>
    public int MaxRetries { get; set; } = 4;

    /// <summary>Base delay in milliseconds for backoff calculation.</summary>
    public int BaseDelayMs { get; set; } = 1000;

    /// <summary>Maximum delay in milliseconds between retries. The wait is longer when Microsoft Graph asks for it.</summary>
    public int MaxDelayMs { get; set; } = 30000;

    /// <summary>Jitter window in milliseconds added to each delay.</summary>
    public int JitterMs { get; set; } = 500;

    /// <summary>Retry only when the error is classified as transient or throttling related.</summary>
    public bool RetryOnTransient { get; set; } = true;

    /// <summary>When true and SMTP is configured, fall back only if Graph did not accept the message.</summary>
    public bool EnableSmtpFallback { get; set; } = false;

    /// <summary>Returns a conservative default policy suitable for most workloads.</summary>
    public static GraphSendPolicy Default => new GraphSendPolicy();

    internal GraphSendPolicy Clone() => (GraphSendPolicy)MemberwiseClone();
}
