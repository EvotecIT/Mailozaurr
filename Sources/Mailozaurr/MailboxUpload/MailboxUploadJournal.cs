using System.Text;
using System.Text.Json;

namespace Mailozaurr.MailboxUpload;

/// <summary>
/// Append-only record of an upload, one JSON object per line. A message is written down before its bytes leave and again when
/// the server answered, so a run that stopped in between knows which message to look for.
/// </summary>
internal sealed class MailboxUploadJournal : IDisposable {
    private const string Format = "Mailozaurr mailbox upload";
    private const int Version = 1;
    private readonly FileStream? _stream;
    private readonly HashSet<string> _done = new(StringComparer.Ordinal);
    private readonly HashSet<string> _serverIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MailboxUploadAttempt> _open = new(StringComparer.Ordinal);

    private MailboxUploadJournal(FileStream? stream) => _stream = stream;

    /// <summary>Whether the journal existed before.</summary>
    internal bool Resumed { get; private set; }

    /// <summary>Opens the journal for an upload, or only reads it for a plan.</summary>
    internal static MailboxUploadJournal Open(string path, string mailbox, bool readOnly) {
        if (readOnly && !File.Exists(path)) return new MailboxUploadJournal(null);
        FileStream stream;
        try {
            // Nobody else may write, so two runs can't upload the same messages at the same time. Only Windows can still let others read.
            FileShare share = Path.DirectorySeparatorChar == '\\' ? FileShare.Read : FileShare.None;
            stream = readOnly
                ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                : new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, share);
        } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            throw new IOException($"The upload journal '{path}' can't be opened. Another upload may be using it, or the folder can't be written. {exception.Message}", exception);
        }
        var journal = new MailboxUploadJournal(stream);
        try {
            journal.Load(path, mailbox, readOnly);
            return journal;
        } catch {
            stream.Dispose();
            throw;
        }
    }

    internal bool IsUploaded(string key) => _done.Contains(key);

    /// <summary>Whether a message on the server is already accounted for.</summary>
    internal bool IsKnownServerId(string serverId) => _serverIds.Contains(serverId);

    /// <summary>The attempt whose result was never recorded, or null.</summary>
    internal MailboxUploadAttempt? GetOpenAttempt(string key) => _open.TryGetValue(key, out MailboxUploadAttempt? attempt) ? attempt : null;

    internal void Start(string key, MailboxUploadAttempt attempt) {
        _open[key] = attempt;
        Append(writer => {
            writer.WriteString("key", key);
            writer.WriteString("state", "started");
            writer.WriteString("folder", attempt.Folder);
            writer.WriteString("messageId", attempt.MessageId);
            writer.WriteNumber("size", attempt.Size);
            writer.WriteString("content", attempt.ContentHash);
            writer.WriteString("position", attempt.Position);
        });
    }

    internal void Complete(string key, string? serverId) {
        Finish(key, serverId);
        Append(writer => {
            writer.WriteString("key", key);
            writer.WriteString("state", "uploaded");
            if (serverId != null) writer.WriteString("serverId", serverId);
        });
    }

    internal void Abandon(string key) {
        if (!_open.Remove(key)) return;
        Append(writer => {
            writer.WriteString("key", key);
            writer.WriteString("state", "refused");
        });
    }

    public void Dispose() => _stream?.Dispose();

    private void Finish(string key, string? serverId) {
        _open.TryGetValue(key, out MailboxUploadAttempt? finished);
        _open.Remove(key);
        _done.Add(key);
        if (serverId != null) {
            _serverIds.Add(serverId);
            return;
        }
        // The server didn't say which copy this is, so an equal message that is still open could be mistaken for it.
        foreach (MailboxUploadAttempt other in _open.Values) {
            if (other.ContentHash == finished?.ContentHash && other.Folder == finished.Folder) other.HasUnidentifiedCopy = true;
        }
    }

    private void Append(Action<Utf8JsonWriter> write) {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }
        buffer.WriteByte((byte)'\n');
        _stream!.Write(buffer.GetBuffer(), 0, (int)buffer.Length);
        _stream.Flush(flushToDisk: true);
    }

    private void Load(string path, string mailbox, bool readOnly) {
        using var reader = new StreamReader(_stream!, new UTF8Encoding(false), false, 1 << 16, leaveOpen: true);
        string text;
        long complete = 0;
        bool header = false;
        while ((text = reader.ReadLine()!) != null) {
            long end = complete + Encoding.UTF8.GetByteCount(text) + 1;
            // A line without its end was cut off while it was written. The attempt before it is still there.
            if (end > _stream!.Length) break;
            try {
                using JsonDocument line = JsonDocument.Parse(text);
                if (header) Apply(line.RootElement);
                else ReadHeader(line.RootElement, path, mailbox);
            } catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException) {
                throw new InvalidDataException($"'{path}' is not an upload journal, or it is damaged. Use another journal path.", exception);
            }
            header = true;
            complete = end;
        }
        if (header) {
            Resumed = true;
            if (readOnly) return;
            _stream!.SetLength(complete);
            _stream.Seek(0, SeekOrigin.End);
            return;
        }
        if (_stream!.Length > 0 && !IsCutOffHeader(path)) throw new InvalidDataException($"'{path}' is not an upload journal. Use another journal path.");
        if (readOnly) return;
        _stream.SetLength(0);
        Append(writer => {
            writer.WriteString("format", Format);
            writer.WriteNumber("version", Version);
            writer.WriteString("mailbox", mailbox);
        });
    }

    private bool IsCutOffHeader(string path) {
        byte[] start = Encoding.UTF8.GetBytes("{\"format\":\"" + Format);
        _stream!.Position = 0;
        foreach (byte expected in start) {
            int value = _stream.ReadByte();
            if (value < 0) return true;
            if (value != expected) return false;
        }
        return true;
    }

    private static void ReadHeader(JsonElement line, string path, string mailbox) {
        if (line.GetProperty("format").GetString() != Format || line.GetProperty("version").GetInt32() != Version) {
            throw new InvalidDataException($"'{path}' is not an upload journal of this version. Use another journal path.");
        }
        string? recorded = line.GetProperty("mailbox").GetString();
        if (!string.Equals(recorded, mailbox, StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidDataException($"The journal '{path}' belongs to the mailbox '{recorded}', not to '{mailbox}'. Use another journal path.");
        }
    }

    private void Apply(JsonElement line) {
        string key = line.GetProperty("key").GetString()!;
        switch (line.GetProperty("state").GetString()) {
            case "started":
                _open[key] = new MailboxUploadAttempt(line.GetProperty("folder").GetString()!, line.GetProperty("messageId").GetString(),
                    line.GetProperty("size").GetInt64(), line.GetProperty("content").GetString()!, line.GetProperty("position").GetString());
                break;
            case "uploaded":
                Finish(key, line.TryGetProperty("serverId", out JsonElement serverId) ? serverId.GetString() : null);
                break;
            case "refused":
                _open.Remove(key);
                break;
            default:
                throw new JsonException("Unknown state.");
        }
    }
}

/// <summary>What is needed to find a message whose upload got no answer.</summary>
internal sealed class MailboxUploadAttempt {
    internal MailboxUploadAttempt(string folder, string? messageId, long size, string contentHash, string? position) {
        Folder = folder;
        MessageId = messageId;
        Size = size;
        ContentHash = contentHash;
        Position = position;
    }

    internal string Folder { get; }
    internal string? MessageId { get; }
    internal long Size { get; }

    /// <summary>Hash of the uploaded bytes. Only a message with the same bytes is this one.</summary>
    internal string ContentHash { get; }

    /// <summary>Whether an equal message was uploaded after this one, without an id from the server.</summary>
    internal bool HasUnidentifiedCopy { get; set; }

    /// <summary>State of the mailbox before the upload. Only messages added after it can be this one.</summary>
    internal string? Position { get; }
}
