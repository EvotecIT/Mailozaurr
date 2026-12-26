using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using MailKit.Net.Imap;
using MailKit.Security;

namespace Mailozaurr.Tests;

/// <summary>Loopback IMAP mailbox with folders that keeps appended messages between connections.</summary>
internal sealed class LoopbackImapMailbox : IAsyncDisposable {
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly List<TcpClient> _clients = new();
    private readonly Task _accepting;

    internal LoopbackImapMailbox(char separator = '/', string capabilities = "NAMESPACE UIDPLUS SPECIAL-USE", string prefix = "") {
        Separator = separator;
        Capabilities = capabilities;
        Prefix = prefix;
        AddFolder("INBOX");
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _accepting = AcceptAsync();
    }

    internal int Port { get; }
    internal char Separator { get; }
    internal string Capabilities { get; }
    internal string Prefix { get; }
    internal string PermanentFlags { get; set; } = "\\Seen \\Answered \\Flagged \\Deleted \\Draft \\*";
    internal List<Folder> Folders { get; } = new();
    internal List<string> Commands { get; } = new();
    internal int Connections { get; private set; }

    /// <summary>Called for each append with its number and size. Returns what the server does with it.</summary>
    internal Func<int, int, string?>? OnAppend { get; set; }

    /// <summary>Called for each other command. Returns a NO answer, <see cref="DropBeforeStoring"/> to end the connection, or null.</summary>
    internal Func<string, string?>? OnCommand { get; set; }
    internal const string DropBeforeStoring = "drop-before";
    internal const string DropAfterStoring = "drop-after";
    private int _appends;

    internal Folder AddFolder(string name, string attributes = "") {
        var folder = new Folder(name, attributes);
        lock (Folders) Folders.Add(folder);
        return folder;
    }

    internal Folder this[string name] => Folders.Single(folder => folder.Name == name);

    internal async Task<ImapClient> ConnectAsync() {
        var client = new ImapClient();
        await client.ConnectAsync("127.0.0.1", Port, SecureSocketOptions.None);
        await client.AuthenticateAsync("user", "test-only");
        return client;
    }

    private async Task AcceptAsync() {
        while (true) {
            TcpClient client;
            try {
                client = await _listener.AcceptTcpClientAsync();
            } catch (Exception exception) when (exception is ObjectDisposedException or SocketException or InvalidOperationException) {
                return;
            }
            lock (_clients) {
                _clients.Add(client);
                Connections++;
            }
            _ = Task.Run(() => Serve(client));
        }
    }

    private void Serve(TcpClient client) {
        try {
            using var stream = client.GetStream();
            Folder? selected = null;
            Send(stream, $"* OK [CAPABILITY IMAP4rev1 {Capabilities}] loopback");
            while (ReadLine(stream) is { } line) {
                string tag = line.Substring(0, line.IndexOf(' '));
                string command = line.Substring(tag.Length + 1);
                lock (Commands) Commands.Add(command);
                string verb = command.Split(' ')[0].ToUpperInvariant();
                if (verb == "APPEND") {
                    if (!Append(stream, tag, command)) return;
                    continue;
                }
                string? instead = OnCommand?.Invoke(command);
                if (instead == DropBeforeStoring) return;
                if (instead != null) {
                    Send(stream, $"{tag} {instead}");
                    continue;
                }
                string result = "OK done";
                lock (Folders) {
                    switch (verb) {
                        case "CAPABILITY": Send(stream, $"* CAPABILITY IMAP4rev1 {Capabilities}"); break;
                        case "NAMESPACE": Send(stream, $"* NAMESPACE ((\"{Prefix}\" \"{Separator}\")) NIL NIL"); break;
                        case "LIST":
                            var list = Regex.Match(command, "^LIST (\\(SPECIAL-USE\\) )?\"[^\"]*\" (\"(?<p>[^\"]*)\"|(?<p>\\S+))");
                            var pattern = new Regex("^" + Regex.Escape(list.Groups["p"].Value).Replace("\\*", ".*").Replace("%", $"[^{Regex.Escape(Separator.ToString())}]*") + "$", RegexOptions.IgnoreCase);
                            if (list.Groups["p"].Length == 0) Send(stream, $"* LIST (\\Noselect) \"{Separator}\" \"\"");
                            foreach (var folder in Folders.Where(folder => pattern.IsMatch(folder.Name) && (!list.Groups[1].Success || folder.Attributes.Length > 0))) {
                                Send(stream, $"* LIST ({folder.Attributes}) \"{Separator}\" \"{folder.Name}\"");
                            }
                            break;
                        case "CREATE": AddFolder(Unquote(command.Substring(7)).TrimEnd(Separator)); break;
                        case "SELECT":
                        case "EXAMINE":
                            selected = Find(command.Substring(verb.Length + 1));
                            if (selected == null) {
                                result = "NO no such folder";
                                break;
                            }
                            Send(stream, "* FLAGS (\\Seen \\Answered \\Flagged \\Deleted \\Draft)");
                            Send(stream, $"* OK [PERMANENTFLAGS ({(verb == "SELECT" ? PermanentFlags : string.Empty)})] kept");
                            Send(stream, $"* {selected.Messages.Count} EXISTS");
                            Send(stream, $"* OK [UIDVALIDITY {selected.UidValidity}] valid");
                            Send(stream, $"* OK [UIDNEXT {selected.NextUid}] next");
                            result = verb == "SELECT" ? "OK [READ-WRITE] done" : "OK [READ-ONLY] done";
                            break;
                        case "STATUS":
                            var status = Find(Regex.Match(command, "^STATUS (.+) \\([^)]*\\)$").Groups[1].Value)!;
                            Send(stream, $"* STATUS \"{status.Name}\" (UIDNEXT {status.NextUid})");
                            break;
                        case "UID" when command.StartsWith("UID SEARCH"):
                            var matches = SearchCriteria(command.Substring("UID SEARCH ".Length), selected!.Messages);
                            Send(stream, "* SEARCH " + string.Join(" ", matches.Select(message => message.Uid)));
                            break;
                        case "FETCH":
                            int[][] numbers = command.Split(' ')[1].Split(',').Select(part => part.Split(':').Select(int.Parse).ToArray()).ToArray();
                            foreach (int number in numbers.SelectMany(range => Enumerable.Range(range[0], range[range.Length - 1] - range[0] + 1))) {
                                Send(stream, $"* {number} FETCH (UID {selected!.Messages[number - 1].Uid})");
                            }
                            break;
                        case "UID" when command.StartsWith("UID STORE"):
                            string[] store = command.Split(new[] { ' ' }, 5);
                            foreach (var message in InSet(store[2], selected!.Messages)) {
                                string[] flags = message.Flags.Split(' ').Except(store[4].Trim('(', ')').Split(' ')).Where(flag => flag.Length > 0).ToArray();
                                if (store[3].StartsWith("+")) flags = flags.Append(store[4].Trim('(', ')')).ToArray();
                                selected.Messages[selected.Messages.IndexOf(message)] = message with { Flags = string.Join(" ", flags) };
                            }
                            break;
                        case "SEARCH":
                            var numbered = SearchCriteria(command.Substring("SEARCH ".Length), selected!.Messages);
                            Send(stream, "* SEARCH " + string.Join(" ", numbered.Select(message => selected.Messages.IndexOf(message) + 1)));
                            break;
                        case "MOVE":
                        case "COPY":
                        case "UID" when command.StartsWith("UID MOVE") || command.StartsWith("UID COPY"):
                            string[] words = command.Split(' ');
                            var target = Find(words[words.Length - 1])!;
                            var chosen = verb == "UID" ? InSet(words[2], selected!.Messages) : words[1].Split(',').Select(number => selected!.Messages[int.Parse(number) - 1]).ToArray();
                            var added = chosen.Select(message => target.Add(message.Content, message.Flags, message.Date)).ToArray();
                            string mapping = $"OK [COPYUID {target.UidValidity} {string.Join(",", chosen.Select(message => message.Uid))} {string.Join(",", added.Select(message => message.Uid))}] done";
                            bool mapped = Capabilities.Contains("UIDPLUS") && chosen.Length > 0;
                            if (command.Contains("COPY ")) {
                                if (mapped) result = mapping;
                                break;
                            }
                            if (mapped) Send(stream, "* " + mapping);
                            foreach (var message in chosen) Remove(stream, selected!, message);
                            break;
                        case "EXPUNGE":
                        case "UID" when command.StartsWith("UID EXPUNGE"):
                            foreach (var message in (verb == "UID" ? InSet(command.Split(' ')[2], selected!.Messages) : selected!.Messages.ToArray()).Where(message => message.Flags.Contains("\\Deleted"))) {
                                Remove(stream, selected, message);
                            }
                            break;
                        case "UID" when command.StartsWith("UID FETCH"):
                            var messages = selected!.Messages;
                            foreach (var message in InSet(command.Split(' ')[2], messages)) {
                                if (command.Contains("BODY.PEEK[]")) {
                                    Send(stream, $"* {messages.IndexOf(message) + 1} FETCH (UID {message.Uid} BODY[] {{{message.Content.Length}}}");
                                    stream.Write(message.Content, 0, message.Content.Length);
                                    Send(stream, ")");
                                    continue;
                                }
                                if (command.Contains("HEADER")) {
                                    string content = Encoding.ASCII.GetString(message.Content);
                                    string header = content.Substring(0, content.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4);
                                    string section = Regex.Match(command, "\\[[^\\]]*\\]").Value;
                                    Send(stream, $"* {messages.IndexOf(message) + 1} FETCH (UID {message.Uid} BODY{section} {{{header.Length}}}\r\n{header})");
                                    continue;
                                }
                                Send(stream, $"* {messages.IndexOf(message) + 1} FETCH (UID {message.Uid} RFC822.SIZE {message.Content.Length} ENVELOPE (NIL NIL NIL NIL NIL NIL NIL NIL NIL {(message.MessageId.Length == 0 ? "NIL" : $"\"{message.MessageId}\"")}))");
                            }
                            break;
                        case "LOGIN": case "NOOP": case "SUBSCRIBE": case "UNSELECT": case "CLOSE": break;
                        case "LOGOUT":
                            Send(stream, "* BYE done");
                            break;
                        default: result = "BAD unexpected command: " + command; break;
                    }
                }
                Send(stream, $"{tag} {result}");
                if (verb == "LOGOUT") return;
            }
        } catch (Exception exception) when (exception is IOException or ObjectDisposedException) {
            // The client closed the connection.
        } finally {
            client.Dispose();
        }
    }

    private static void Remove(Stream stream, Folder folder, Message message) {
        Send(stream, $"* {folder.Messages.IndexOf(message) + 1} EXPUNGE");
        folder.Messages.Remove(message);
    }

    /// <summary>Messages of a UID set. As in the protocol, * is the newest message and a range works in both directions.</summary>
    private static Message[] InSet(string set, List<Message> messages) {
        uint newest = messages.Count == 0 ? 0 : messages.Max(message => message.Uid);
        var ranges = set.Split(',').Select(part => part.Split(':').Select(end => end == "*" ? newest : uint.Parse(end)).ToArray()).ToArray();
        return messages.Where(message => ranges.Any(range => message.Uid >= range.Min() && message.Uid <= range.Max())).ToArray();
    }

    /// <summary>Evaluates the criteria that the tests use. All of them have to match.</summary>
    private static IEnumerable<Message> SearchCriteria(string criteria, List<Message> messages) {
        var words = Regex.Matches(criteria, "\"[^\"]*\"|[^\\s()]+").Cast<Match>().Select(match => Unquote(match.Value)).ToList();
        IEnumerable<Message> found = messages;
        bool Header(Message message, string name, string text) =>
            Regex.IsMatch(Encoding.ASCII.GetString(message.Content), $"^{name}:.*{Regex.Escape(text)}", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        DateTime Day(string text) => DateTime.ParseExact(text, "d-MMM-yyyy", System.Globalization.CultureInfo.InvariantCulture);
        for (int index = 0; index < words.Count; index++) {
            string word = words[index].ToUpperInvariant();
            bool not = word == "NOT";
            if (not) word = words[++index].ToUpperInvariant();
            Func<Message, bool> match;
            switch (word) {
                case "ALL": match = _ => true; break;
                case "DELETED": match = message => message.Flags.Contains("\\Deleted"); break;
                case "UID": var set = InSet(words[++index], messages); match = message => set.Contains(message); break;
                case "SUBJECT": case "FROM": case "TO": string text = words[++index]; match = message => Header(message, word, text); break;
                case "SINCE": var since = Day(words[++index]); match = message => Day(message.Date) >= since; break;
                case "BEFORE": var before = Day(words[++index]); match = message => Day(message.Date) < before; break;
                case "HEADER": string name = words[++index], value = words[++index]; match = message => Header(message, name, value); break;
                default: throw new NotSupportedException("Unexpected search: " + criteria);
            }
            found = found.Where(message => match(message) != not).ToArray();
        }
        return found;
    }

    private bool Append(Stream stream, string tag, string command) {
        var match = Regex.Match(command, "^APPEND (?<folder>\"[^\"]*\"|\\S+)( \\((?<flags>[^)]*)\\))?( \"(?<date>[^\"]*)\")? \\{(?<size>\\d+)\\+?\\}$");
        int size = int.Parse(match.Groups["size"].Value);
        string? answer = OnAppend?.Invoke(++_appends, size);
        if (answer != null && answer.StartsWith("NO")) {
            Send(stream, $"{tag} {answer}");
            return true;
        }
        Send(stream, "+ go ahead");
        var content = new byte[size];
        int wanted = answer == DropBeforeStoring ? size / 2 : size;
        for (int read = 0, count; read < wanted; read += count) {
            count = stream.Read(content, read, wanted - read);
            if (count == 0) return false;
        }
        if (answer == DropBeforeStoring) return false;
        ReadLine(stream);
        Folder folder;
        Message message;
        lock (Folders) {
            folder = Find(match.Groups["folder"].Value)!;
            message = folder.Add(content, match.Groups["flags"].Value, match.Groups["date"].Value);
        }
        if (answer == DropAfterStoring) return false;
        Send(stream, $"{tag} OK {(Capabilities.Contains("UIDPLUS") ? $"[APPENDUID {folder.UidValidity} {message.Uid}] " : string.Empty)}done");
        return true;
    }

    private Folder? Find(string name) => Folders.FirstOrDefault(folder => string.Equals(folder.Name, Unquote(name), StringComparison.OrdinalIgnoreCase));

    private static string Unquote(string value) => value.Trim('"');

    private static void Send(Stream stream, string line) {
        byte[] bytes = Encoding.ASCII.GetBytes(line + "\r\n");
        stream.Write(bytes, 0, bytes.Length);
    }

    private static string? ReadLine(Stream stream) {
        var line = new StringBuilder();
        int value;
        while ((value = stream.ReadByte()) >= 0) {
            if (value == '\n') return line.ToString();
            if (value != '\r') line.Append((char)value);
        }
        return null;
    }

    public async ValueTask DisposeAsync() {
        _listener.Stop();
        lock (_clients) _clients.ForEach(client => client.Dispose());
        await _accepting;
    }

    internal sealed class Folder {
        internal Folder(string name, string attributes) {
            Name = name;
            Attributes = attributes;
        }

        internal string Name { get; }
        internal string Attributes { get; }
        internal uint UidValidity { get; set; } = 5;
        internal uint NextUid { get; private set; } = 1;
        internal List<Message> Messages { get; } = new();

        internal Message Add(byte[] content, string flags = "", string date = "") {
            string text = Encoding.ASCII.GetString(content);
            var message = new Message(NextUid++, content, flags, date, Regex.Match(text, "^Message-ID: *(\\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline).Groups[1].Value);
            Messages.Add(message);
            return message;
        }
    }

    internal sealed record Message(uint Uid, byte[] Content, string Flags, string Date, string MessageId) {
        internal string Subject => Regex.Match(Encoding.ASCII.GetString(Content), "^Subject: *([^\r\n]*)", RegexOptions.Multiline).Groups[1].Value;
    }
}
