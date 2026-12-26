using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Mailozaurr.Tests;

/// <summary>Loopback POP3 server with one message.</summary>
internal sealed class LoopbackPop3Server : IDisposable {
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly string _message;

    internal System.Collections.Concurrent.ConcurrentQueue<string> Commands { get; } = new();

    internal LoopbackPop3Server(string subject) {
        _message = $"From: a@example.test\r\nSubject: {subject}\r\n\r\nbody\r\n";
        _listener.Start();
        _ = AcceptAsync();
    }

    internal int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    private async Task AcceptAsync() {
        try {
            while (true) _ = ServeAsync(await _listener.AcceptTcpClientAsync());
        } catch (Exception exception) when (exception is ObjectDisposedException or SocketException or InvalidOperationException) {
            // The test ended.
        }
    }

    private async Task ServeAsync(TcpClient client) {
        using (client) {
            try {
                using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
                using var writer = new StreamWriter(client.GetStream(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
                await writer.WriteLineAsync("+OK ready");
                while (await reader.ReadLineAsync() is { } line) {
                    Commands.Enqueue(line);
                    string verb = line.Split(' ')[0].ToUpperInvariant();
                    await writer.WriteLineAsync(verb switch {
                        "CAPA" => "+OK\r\nUSER\r\nUIDL\r\nTOP\r\n.",
                        "STAT" => $"+OK 1 {_message.Length}",
                        "LIST" => $"+OK\r\n1 {_message.Length}\r\n.",
                        "UIDL" => "+OK\r\n1 one\r\n.",
                        "RETR" or "TOP" => $"+OK\r\n{_message}.",
                        _ => "+OK"
                    });
                    if (verb == "QUIT") return;
                }
            } catch (IOException) {
                // The client closed the connection.
            }
        }
    }

    public void Dispose() => _listener.Stop();
}
