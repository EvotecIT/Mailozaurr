using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Mailozaurr.Tests;

/// <summary>Loopback POP3 server. Messages marked with DELE disappear after QUIT.</summary>
internal sealed class LoopbackPop3Server : IDisposable {
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly List<string> _messages;

    internal System.Collections.Concurrent.ConcurrentQueue<string> Commands { get; } = new();

    internal LoopbackPop3Server(string subject) : this(new[] { $"From: a@example.test\r\nSubject: {subject}\r\n\r\nbody\r\n" }) {
    }

    internal LoopbackPop3Server(IEnumerable<string> messages) {
        _messages = messages.ToList();
        _listener.Start();
        _ = AcceptAsync();
    }

    internal int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    internal string[] Messages { get { lock (_messages) return _messages.ToArray(); } }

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
                string[] session = Messages;
                var deleted = new HashSet<int>();
                string List(Func<int, string> describe) => "+OK\r\n" + string.Concat(session.Select((_, index) => index + 1).Where(number => !deleted.Contains(number)).Select(number => $"{number} {describe(number)}\r\n")) + ".";
                while (await reader.ReadLineAsync() is { } line) {
                    Commands.Enqueue(line);
                    string verb = line.Split(' ')[0].ToUpperInvariant();
                    int number = line.Split(' ') is { Length: > 1 } words && int.TryParse(words[1], out int parsed) ? parsed : 0;
                    if (verb is "RETR" or "TOP" or "DELE" && (number < 1 || number > session.Length || deleted.Contains(number))) {
                        await writer.WriteLineAsync("-ERR no such message");
                        continue;
                    }
                    if (verb == "DELE") deleted.Add(number);
                    if (verb == "QUIT") lock (_messages) _messages.RemoveAll(message => deleted.Any(index => ReferenceEquals(session[index - 1], message)));
                    await writer.WriteLineAsync(verb switch {
                        "CAPA" => "+OK\r\nUSER\r\nUIDL\r\nTOP\r\n.",
                        "STAT" => $"+OK {session.Length - deleted.Count} {session.Sum(message => message.Length)}",
                        "LIST" => List(index => session[index - 1].Length.ToString()),
                        "UIDL" => List(index => "id" + index),
                        "RETR" or "TOP" => $"+OK\r\n{session[number - 1]}.",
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
