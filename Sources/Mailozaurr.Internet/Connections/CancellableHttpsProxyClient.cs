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

        var client = LocalEndPoint == null ? new TcpClient() : new TcpClient(LocalEndPoint);
        SslStream? stream = null;
        using var registration = cancellationToken.Register(client.Close);
        try {
            await client.ConnectAsync(ProxyHost, ProxyPort).ConfigureAwait(false);
            stream = new SslStream(client.GetStream(), false, _validation);
            await stream.AuthenticateAsClientAsync(ProxyHost, null, SslProtocols.None, true).ConfigureAwait(false);

            var authority = host.IndexOf(':') >= 0 ? $"[{host}]:{port}" : $"{host}:{port}";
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
            client.Close();
            if (cancellationToken.IsCancellationRequested) {
                throw new OperationCanceledException("The proxy connection was cancelled or timed out.", exception, cancellationToken);
            }

            throw;
        }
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
