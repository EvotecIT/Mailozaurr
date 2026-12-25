#if NETFRAMEWORK
using MailKit.Net.Proxy;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;

namespace Mailozaurr;

/// <summary>
/// HTTPS CONNECT proxy client for .NET Framework that closes its socket on cancellation, which is the
/// only way to end a TLS handshake there.
/// </summary>
internal sealed class CancellableHttpsProxyClient : ProxyClient {
    private const int MaximumResponseBytes = 16 * 1024;

    private readonly RemoteCertificateValidationCallback? _validation;

    internal CancellableHttpsProxyClient(string host, int port, NetworkCredential? credential,
        RemoteCertificateValidationCallback? validation) : base(host, port) {
        Credential = credential;
        _validation = validation;
    }

    private NetworkCredential? Credential { get; }

    public override Stream Connect(string host, int port, CancellationToken cancellationToken = default) =>
        ConnectAsync(host, port, cancellationToken).GetAwaiter().GetResult();

    public override async Task<Stream> ConnectAsync(string host, int port, CancellationToken cancellationToken = default) {
        if (string.IsNullOrEmpty(host)) throw new ArgumentException("A host is required.", nameof(host));
        cancellationToken.ThrowIfCancellationRequested();

        TcpClient? client = null;
        SslStream? stream = null;
        CancellationTokenRegistration registration = default;
        try {
            client = await OpenSocketAsync(cancellationToken).ConfigureAwait(false);
            registration = cancellationToken.Register(client.Close);
            // As in MailKit: the proxy's callback, then the process-wide one, then default validation,
            // with the proxy host as the sender.
            var validation = _validation ?? ServicePointManager.ServerCertificateValidationCallback;
            stream = new SslStream(client.GetStream(), false, validation == null
                ? null
                : (_, certificate, chain, errors) => validation(ProxyHost, certificate, chain, errors));
            await stream.AuthenticateAsClientAsync(ProxyHost, null, SslProtocols.None, true).ConfigureAwait(false);

            var authority = host.IndexOf(':') >= 0 && host[0] != '[' ? $"[{host}]:{port}" : $"{host}:{port}";
            var request = $"CONNECT {authority} HTTP/1.1\r\nHost: {authority}\r\n";
            if (Credential != null) {
                var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Credential.UserName}:{Credential.Password}"));
                request += $"Proxy-Authorization: Basic {token}\r\n";
            }

            var bytes = Encoding.UTF8.GetBytes(request + "\r\n");
            await stream.WriteAsync(bytes, 0, bytes.Length, cancellationToken).ConfigureAwait(false);
            await ReadResponseAsync(stream, authority, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return stream;
        } catch (Exception exception) {
            stream?.Dispose();
            client?.Close();
            if (cancellationToken.IsCancellationRequested) {
                throw new OperationCanceledException("The proxy connection was cancelled or timed out.", exception, cancellationToken);
            }

            throw;
        } finally {
            registration.Dispose();
        }
    }

    // A TcpClient without an address family is IPv4 only here, so the socket follows the resolved address.
    private async Task<TcpClient> OpenSocketAsync(CancellationToken cancellationToken) {
        var resolving = Dns.GetHostAddressesAsync(ProxyHost);
        await Task.WhenAny(resolving, Task.Delay(Timeout.Infinite, cancellationToken)).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        Exception? failure = null;
        foreach (var address in await resolving.ConfigureAwait(false)) {
            if (LocalEndPoint != null && LocalEndPoint.AddressFamily != address.AddressFamily) {
                continue;
            }

            TcpClient? client = null;
            CancellationTokenRegistration registration = default;
            try {
                client = LocalEndPoint == null ? new TcpClient(address.AddressFamily) : new TcpClient(LocalEndPoint);
                registration = cancellationToken.Register(client.Close);
                await client.ConnectAsync(address, ProxyPort).ConfigureAwait(false);
                return client;
            } catch (Exception exception) {
                client?.Close();
                cancellationToken.ThrowIfCancellationRequested();
                failure = exception;
            } finally {
                registration.Dispose();
            }
        }

        throw failure ?? new SocketException((int)SocketError.HostNotFound);
    }

    // One byte at a time, so that nothing the mail server sends after the headers is consumed.
    private static async Task ReadResponseAsync(Stream stream, string authority, CancellationToken cancellationToken) {
        var response = new StringBuilder();
        var next = new byte[1];
        while (!response.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) {
            if (response.Length >= MaximumResponseBytes ||
                await stream.ReadAsync(next, 0, 1, cancellationToken).ConfigureAwait(false) == 0) {
                throw new ProxyProtocolException($"The proxy did not answer the request to connect to {authority}.");
            }

            response.Append((char)next[0]);
        }

        var status = response.ToString().Split('\r')[0].Split(' ');
        if (status.Length < 2 || !status[0].StartsWith("HTTP/1.", StringComparison.OrdinalIgnoreCase) || status[1] != "200") {
            throw new ProxyProtocolException($"The proxy refused to connect to {authority}: {string.Join(" ", status.Skip(1))}");
        }
    }
}
#endif
