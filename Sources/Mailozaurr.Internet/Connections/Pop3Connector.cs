using MailKit.Net.Pop3;
using MailKit.Security;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Mailozaurr;

/// <summary>
/// Provides helper methods for connecting to POP3 servers with retry logic.
/// </summary>
public static class Pop3Connector {
    private static Pop3Client CreateDefaultClient() => new Pop3Client();

    /// <summary>
    /// Factory used to create <see cref="Pop3Client"/> instances.
    /// </summary>
    public static Func<Pop3Client> ClientFactory { get; set; } = CreateDefaultClient;

    /// <summary>
    /// Restores the default POP3 client factory.
    /// </summary>
    public static void ResetClientFactory() => ClientFactory = CreateDefaultClient;

    /// <summary>
    /// Delegate used to delay between connection retries.
    /// </summary>
    public static Func<int, CancellationToken, Task>? DelayAsync { get; set; }

    /// <summary>
    /// Connects and authenticates to a POP3 server using a reusable connection request.
    /// </summary>
    public static Task<Pop3Client> ConnectAsync(
        Pop3ConnectionRequest request,
        Func<Pop3Client, CancellationToken, Task> authenticateAsync,
        CancellationToken cancellationToken = default) {
        if (request == null) {
            throw new ArgumentNullException(nameof(request));
        }
        if (authenticateAsync == null) {
            throw new ArgumentNullException(nameof(authenticateAsync));
        }

        return ConnectAsync(
            request.Server,
            request.Port,
            request.Options,
            request.Timeout,
            request.SkipCertificateRevocation,
            request.SkipCertificateValidation,
            authenticateAsync,
            request.RetryCount,
            request.RetryDelayMilliseconds,
            request.RetryDelayBackoff,
            request.Proxy,
            cancellationToken);
    }
    /// <summary>
    /// Connects and authenticates to a POP3 server with retry support.
    /// </summary>
    /// <param name="server">Server hostname.</param>
    /// <param name="port">Server port.</param>
    /// <param name="options">Secure socket options.</param>
    /// <param name="timeout">Connection timeout.</param>
    /// <param name="skipCertificateRevocation">Skip certificate revocation check.</param>
    /// <param name="skipCertificateValidation">Skip certificate validation.</param>
    /// <param name="authenticateAsync">Delegate performing authentication.</param>
    /// <param name="retryCount">Number of retry attempts.</param>
    /// <param name="retryDelayMilliseconds">Initial delay between retries.</param>
    /// <param name="retryDelayBackoff">Multiplier for delay backoff.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>Authenticated <see cref="Pop3Client"/> instance.</returns>
    public static Task<Pop3Client> ConnectAsync(
        string server,
        int port,
        SecureSocketOptions options,
        int timeout,
        bool skipCertificateRevocation,
        bool skipCertificateValidation,
        Func<Pop3Client, CancellationToken, Task> authenticateAsync,
        int retryCount,
        int retryDelayMilliseconds,
        double retryDelayBackoff,
        CancellationToken cancellationToken = default) =>
        ConnectAsync(server, port, options, timeout, skipCertificateRevocation, skipCertificateValidation,
            authenticateAsync, retryCount, retryDelayMilliseconds, retryDelayBackoff, null, cancellationToken);

    /// <summary>
    /// Connects and authenticates through an optional proxy with retry support.
    /// </summary>
    /// <param name="server">Server hostname.</param>
    /// <param name="port">Server port.</param>
    /// <param name="options">Secure socket options.</param>
    /// <param name="timeout">Connection timeout.</param>
    /// <param name="skipCertificateRevocation">Skip certificate revocation check.</param>
    /// <param name="skipCertificateValidation">Skip certificate validation.</param>
    /// <param name="authenticateAsync">Delegate performing authentication.</param>
    /// <param name="retryCount">Number of retry attempts.</param>
    /// <param name="retryDelayMilliseconds">Initial delay between retries.</param>
    /// <param name="retryDelayBackoff">Multiplier for delay backoff.</param>
    /// <param name="proxy">Proxy used to reach the server, or null to connect directly.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>Authenticated client.</returns>
    public static Task<Pop3Client> ConnectAsync(
        string server,
        int port,
        SecureSocketOptions options,
        int timeout,
        bool skipCertificateRevocation,
        bool skipCertificateValidation,
        Func<Pop3Client, CancellationToken, Task> authenticateAsync,
        int retryCount,
        int retryDelayMilliseconds,
        double retryDelayBackoff,
        MailProxyOptions? proxy,
        CancellationToken cancellationToken) =>
        ConnectionRetrier.ConnectAsync(
            () => {
                var client = ClientFactory();
                if (proxy != null) client.ProxyClient = proxy.CreateClient();
                return client;
            },
            "POP3",
            server,
            port,
            options,
            timeout,
            skipCertificateRevocation,
            skipCertificateValidation,
            authenticateAsync,
            retryCount,
            retryDelayMilliseconds,
            retryDelayBackoff,
            DelayAsync,
            cancellationToken);
}
