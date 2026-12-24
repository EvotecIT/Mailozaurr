using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Mailozaurr.Tests;

/// <summary>Loopback IMAP server with one INBOX that keeps its state between connections.</summary>
internal sealed class LoopbackImapFolder : IAsyncDisposable {
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly List<TcpClient> _clients = new();
    private readonly SortedDictionary<uint, Message> _messages = new();
    private readonly Dictionary<uint, ulong> _expunged = new();
    private readonly Task _accepting;
    private uint _nextUid = 1;
    private ulong _modSeq = 1;

    internal LoopbackImapFolder(string extensions = "") {
        Extensions = extensions;
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _accepting = AcceptAsync();
    }

    internal int Port { get; }
    internal string Extensions { get; set; }
    internal uint UidValidity { get; set; } = 7;
    /// <summary>Runs once while the next change query is answered. Messages it adds are not announced to that session.</summary>
    internal Action? DuringChangeQuery { get; set; }

    internal uint Add(string subject, string flags = "") {
        lock (_messages) {
            _messages.Add(_nextUid, new Message(subject, flags, ++_modSeq));
            return _nextUid++;
        }
    }

    internal void SetFlags(uint uid, string flags) {
        lock (_messages) _messages[uid] = _messages[uid] with { Flags = flags, ModSeq = ++_modSeq };
    }

    internal void Expunge(uint uid) {
        lock (_messages) {
            _messages.Remove(uid);
            _expunged[uid] = ++_modSeq;
        }
    }

    internal void ResetModSeq() {
        lock (_messages) _modSeq = 1;
    }

    private async Task AcceptAsync() {
        while (true) {
            TcpClient client;
            try {
                client = await _listener.AcceptTcpClientAsync();
            } catch (Exception exception) when (exception is ObjectDisposedException or SocketException or InvalidOperationException) {
                return;
            }
            lock (_clients) _clients.Add(client);
            _ = ServeAsync(client);
        }
    }

    private async Task ServeAsync(TcpClient client) {
        try {
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
            using var writer = new StreamWriter(stream, Encoding.ASCII, 1024, true) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync($"* PREAUTH [CAPABILITY IMAP4rev1 {Extensions}] loopback");
            bool quickResync = false;
            while (await reader.ReadLineAsync() is { } line) {
                var tag = line.Substring(0, line.IndexOf(' '));
                var command = line.Substring(tag.Length + 1);
                List<string>? response;
                lock (_messages) {
                    quickResync |= command.StartsWith("ENABLE ") && command.Contains("QRESYNC");
                    response = Respond(command, quickResync);
                }
                if (response == null) {
                    await writer.WriteLineAsync(tag + " BAD unexpected command: " + command);
                    continue;
                }
                foreach (var item in response) await writer.WriteLineAsync("* " + item);
                await writer.WriteLineAsync(tag + (command.StartsWith("EXAMINE") ? " OK [READ-ONLY] done" : " OK done"));
                if (command == "LOGOUT") return;
            }
        } catch (Exception exception) when (exception is IOException or ObjectDisposedException) {
            // The client closed the connection.
        }
    }

    private List<string>? Respond(string command, bool quickResync) {
        var words = command.Split(' ');
        if (command == "CAPABILITY") return new() { "CAPABILITY IMAP4rev1 " + Extensions };
        if (command.StartsWith("ENABLE ")) return new() { "ENABLED QRESYNC" };
        if (command == "LOGOUT") return new() { "BYE done" };
        if (command is "UNSELECT" or "CLOSE" or "NOOP") return new();
        if (words[0] == "LIST") return new() { "LIST (\\HasNoChildren) \"/\" INBOX" };
        if (words[0] == "EXAMINE") {
            return new() {
                "FLAGS (\\Seen \\Answered \\Flagged \\Deleted \\Draft)",
                _messages.Count + " EXISTS",
                $"OK [UIDVALIDITY {UidValidity}] stable",
                $"OK [UIDNEXT {_nextUid}] next",
                Extensions.Contains("CONDSTORE") ? $"OK [HIGHESTMODSEQ {_modSeq}] supported" : "OK [NOMODSEQ] unsupported"
            };
        }
        if (command.StartsWith("UID SEARCH ")) {
            var selected = command == "UID SEARCH ALL" ? _messages.Keys.ToList() : Select(words[words.Length - 1]);
            return new() { "SEARCH " + string.Join(" ", selected) };
        }
        if (command.StartsWith("UID FETCH ")) {
            var changedSince = ReadNumber(command, "CHANGEDSINCE ");
            var response = new List<string>();
            var selected = Select(words[2]);
            if (changedSince > 0 && DuringChangeQuery is { } change) {
                DuringChangeQuery = null;
                change();
            }
            if (command.Contains(" VANISHED")) {
                if (!quickResync) return null;
                var vanished = _expunged.Where(entry => entry.Value > changedSince).Select(entry => entry.Key).ToList();
                if (vanished.Count > 0) response.Add("VANISHED (EARLIER) " + string.Join(",", vanished));
            }
            foreach (var uid in selected) {
                var message = _messages[uid];
                if (message.ModSeq <= changedSince) continue;
                var index = _messages.Keys.ToList().IndexOf(uid) + 1;
                var items = $"UID {uid} FLAGS ({message.Flags})";
                if (command.Contains("MODSEQ") || command.Contains("CHANGEDSINCE")) items += $" MODSEQ ({message.ModSeq})";
                if (command.Contains("ENVELOPE")) items += $" ENVELOPE (NIL \"{message.Subject}\" NIL NIL NIL NIL NIL NIL NIL NIL)";
                response.Add($"{index} FETCH ({items})");
            }
            return response;
        }
        return null;
    }

    private static ulong ReadNumber(string command, string name) {
        var start = command.IndexOf(name, StringComparison.Ordinal);
        return start < 0 ? 0 : ulong.Parse(new string(command.Substring(start + name.Length).TakeWhile(char.IsDigit).ToArray()));
    }

    private List<uint> Select(string set) {
        if (_messages.Count == 0) return new();
        var highest = _messages.Keys.Last();
        var selected = new SortedSet<uint>();
        foreach (var part in set.Split(',')) {
            var ends = part.Split(':').Select(value => value == "*" ? highest : uint.Parse(value)).OrderBy(value => value).ToArray();
            selected.UnionWith(_messages.Keys.Where(uid => uid >= ends[0] && uid <= ends[ends.Length - 1]));
        }
        return selected.ToList();
    }

    public async ValueTask DisposeAsync() {
        _listener.Stop();
        lock (_clients) _clients.ForEach(client => client.Dispose());
        await _accepting;
    }

    private sealed record Message(string Subject, string Flags, ulong ModSeq);
}
