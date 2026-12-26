using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Mailozaurr.Tests;

/// <summary>
/// Local SOCKS4/4a, SOCKS5 and HTTP CONNECT proxy. Whatever host name a client asks for, the tunnel
/// goes to the requested port on the loopback address, so traffic cannot leave the machine and a name
/// that does not resolve proves that the connection really went through the proxy.
/// </summary>
internal sealed class LoopbackProxyServer : IAsyncDisposable {
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource shutdown = new();
    private readonly ConcurrentBag<TcpClient> clients = new();
    private readonly ConcurrentBag<Task> handlers = new();
    private readonly X509Certificate2? certificate;
    private readonly Task accepting;

    internal LoopbackProxyServer(X509Certificate2? tlsCertificate = null) {
        certificate = tlsCertificate;
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        accepting = AcceptAsync();
    }

    internal int Port { get; }

    /// <summary>Requested destinations as <c>host:port</c>.</summary>
    internal ConcurrentQueue<string> Targets { get; } = new();

    /// <summary>Credentials received from clients as <c>user:password</c>.</summary>
    internal ConcurrentQueue<string> Credentials { get; } = new();

    private async Task AcceptAsync() {
        try {
            while (!shutdown.IsCancellationRequested) {
                var client = await listener.AcceptTcpClientAsync();
                clients.Add(client);
                handlers.Add(HandleAsync(client));
            }
        } catch (ObjectDisposedException) when (shutdown.IsCancellationRequested) {
        } catch (SocketException) when (shutdown.IsCancellationRequested) {
        }
    }

    private async Task HandleAsync(TcpClient client) {
        try {
            using (client) {
                Stream stream = client.GetStream();
                if (certificate != null) {
                    var tls = new SslStream(stream, false);
                    await tls.AuthenticateAsServerAsync(certificate, false, SslProtocols.Tls12, false);
                    stream = tls;
                }

                var first = await ReadByteAsync(stream);
                var port = first switch {
                    4 => await Socks4Async(stream),
                    5 => await Socks5Async(stream),
                    _ => await HttpAsync(stream, (char)first)
                };

                // Only this handler disposes it, when the client side ends. On .NET Framework, disposing it from
                // outside during the connect makes EndConnect fail with a NullReferenceException.
                using var upstream = new TcpClient();
                await upstream.ConnectAsync(IPAddress.Loopback, port);
                var remote = upstream.GetStream();
                await Task.WhenAny(stream.CopyToAsync(remote), remote.CopyToAsync(stream));
            }
        } catch (IOException) {
        } catch (ObjectDisposedException) {
        } catch (SocketException) {
        } catch (AuthenticationException) {
        }
    }

    private async Task<int> Socks4Async(Stream stream) {
        var header = await ReadAsync(stream, 7); // command, port, address
        var port = (header[1] << 8) | header[2];
        var user = await ReadZeroTerminatedAsync(stream);
        var host = header[3] == 0 && header[4] == 0 && header[5] == 0 && header[6] != 0
            ? await ReadZeroTerminatedAsync(stream)
            : new IPAddress(new[] { header[3], header[4], header[5], header[6] }).ToString();
        if (user.Length > 0) Credentials.Enqueue(user + ":");
        Targets.Enqueue($"{host}:{port}");
        await WriteAsync(stream, new byte[] { 0, 0x5A, 0, 0, 0, 0, 0, 0 });
        return port;
    }

    private async Task<int> Socks5Async(Stream stream) {
        var methods = await ReadAsync(stream, await ReadByteAsync(stream));
        if (methods.Contains((byte)2)) {
            await WriteAsync(stream, new byte[] { 5, 2 });
            await ReadByteAsync(stream);
            var user = Encoding.UTF8.GetString(await ReadAsync(stream, await ReadByteAsync(stream)));
            var password = Encoding.UTF8.GetString(await ReadAsync(stream, await ReadByteAsync(stream)));
            Credentials.Enqueue(user + ":" + password);
            await WriteAsync(stream, new byte[] { 1, 0 });
        } else {
            await WriteAsync(stream, new byte[] { 5, 0 });
        }

        var request = await ReadAsync(stream, 4);
        var host = request[3] switch {
            1 => new IPAddress(await ReadAsync(stream, 4)).ToString(),
            3 => Encoding.ASCII.GetString(await ReadAsync(stream, await ReadByteAsync(stream))),
            _ => new IPAddress(await ReadAsync(stream, 16)).ToString()
        };
        var portBytes = await ReadAsync(stream, 2);
        var port = (portBytes[0] << 8) | portBytes[1];
        Targets.Enqueue($"{host}:{port}");
        await WriteAsync(stream, new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
        return port;
    }

    private async Task<int> HttpAsync(Stream stream, char first) {
        var text = new StringBuilder().Append(first);
        while (!text.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) {
            text.Append((char)await ReadByteAsync(stream));
        }

        var lines = text.ToString().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
        var target = lines[0].Split(' ')[1];
        const string authorization = "Proxy-Authorization: Basic ";
        var header = lines.FirstOrDefault(line => line.StartsWith(authorization, StringComparison.OrdinalIgnoreCase));
        if (header != null) Credentials.Enqueue(Encoding.UTF8.GetString(Convert.FromBase64String(header.Substring(authorization.Length))));
        Targets.Enqueue(target);
        await WriteAsync(stream, Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection established\r\n\r\n"));
        return int.Parse(target.Substring(target.LastIndexOf(':') + 1), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<byte[]> ReadAsync(Stream stream, int count) {
        var buffer = new byte[count];
        var offset = 0;
        while (offset < count) {
            var read = await stream.ReadAsync(buffer, offset, count - offset);
            if (read == 0) throw new IOException("Proxy client closed the connection.");
            offset += read;
        }

        return buffer;
    }

    private static async Task<int> ReadByteAsync(Stream stream) => (await ReadAsync(stream, 1))[0];

    private static async Task<string> ReadZeroTerminatedAsync(Stream stream) {
        var bytes = new List<byte>();
        for (var value = await ReadByteAsync(stream); value != 0; value = await ReadByteAsync(stream)) bytes.Add((byte)value);
        return Encoding.ASCII.GetString(bytes.ToArray());
    }

    private static async Task WriteAsync(Stream stream, byte[] data) {
        await stream.WriteAsync(data, 0, data.Length);
        await stream.FlushAsync();
    }

    public async ValueTask DisposeAsync() {
        shutdown.Cancel();
        listener.Stop();
        try {
            await accepting;
        } finally {
            foreach (var client in clients) client.Dispose();
            try { await Task.WhenAll(handlers); }
            finally { shutdown.Dispose(); }
        }
    }
}
