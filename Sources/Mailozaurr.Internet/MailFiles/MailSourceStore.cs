using OfficeIMO;
using OfficeIMO.Email;
using OfficeIMO.Email.Data;
using OfficeIMO.Email.Store;

namespace Mailozaurr;

/// <summary>An open mail archive that several message reads can share.</summary>
public sealed class MailSourceStore : IDisposable {
    private readonly MailSourceFile _source;
    private readonly EmailDataArtifact _data;
    private bool _disposed;

    private MailSourceStore(MailSourceFile source, EmailDataArtifact data) {
        _source = source;
        _data = data;
    }

    /// <summary>Absolute archive path.</summary>
    public string SourcePath => _source.Path;

    internal static MailSourceStore Open(string path, CancellationToken cancellationToken = default) {
        var source = new MailSourceFile(path);
        EmailDataArtifact data = source.Open(content: false, cancellationToken);
        if (data.Store == null) {
            data.Dispose();
            throw new ArgumentException("A mailbox store file is required.", nameof(path));
        }
        return new MailSourceStore(source, data);
    }

    internal MailSourceReadResult Read(MailSourceQuery query, CancellationToken cancellationToken = default) {
        if (_disposed) throw new ObjectDisposedException(nameof(MailSourceStore));
        return MailSourceReader.Read(_source, _data, query, cancellationToken);
    }

    /// <summary>Closes the archive. Messages already returned stay usable while their source is unchanged.</summary>
    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        _data.Dispose();
    }
}

internal sealed class MailSourceQuery {
    internal string? Folder { get; set; }
    internal bool Recurse { get; set; }
    internal string? SubjectContains { get; set; }
    internal string? SenderContains { get; set; }
    internal DateTimeOffset? Since { get; set; }
    internal DateTimeOffset? Before { get; set; }
    internal int First { get; set; } = 1000;
    internal int MaxItemsScanned { get; set; } = 1_000_000;

    internal EmailStoreQuery ToStoreQuery(EmailStoreFolderId? folderId) => new() {
        Scope = { FolderId = folderId, IncludeDescendants = Recurse },
        ItemKind = OutlookItemKind.Message,
        SubjectContains = SubjectContains,
        SenderContains = SenderContains,
        Since = Since,
        Before = Before,
        MaxItemsScanned = MaxItemsScanned,
        MaxResults = First,
        Resumable = false, // a checkpoint would read the complete archive once more
        ContinueOnError = false // the result has no place for skipped items
    };
}

internal sealed class MailSourceReadResult {
    internal MailSourceReadResult(IReadOnlyList<MailSourceMessage> messages, bool stoppedAtScanLimit) {
        Messages = messages;
        StoppedAtScanLimit = stoppedAtScanLimit;
    }

    internal IReadOnlyList<MailSourceMessage> Messages { get; }
    internal bool StoppedAtScanLimit { get; }
}

internal static class MailSourceReader {
    internal static MailSourceReadResult Read(string path, MailSourceQuery query,
        CancellationToken cancellationToken = default) {
        var source = new MailSourceFile(path);
        using EmailDataArtifact data = source.Open(content: false, cancellationToken);
        return Read(source, data, query, cancellationToken);
    }

    internal static MailSourceReadResult Read(MailSourceFile source, EmailDataArtifact data,
        MailSourceQuery query, CancellationToken cancellationToken) {
        source.Validate();
        if (query.Since > query.Before) throw new ArgumentException("Since must not be later than Before.", nameof(query));
        var messages = new List<MailSourceMessage>();
        if (data.Store != null) {
            EmailStore store = data.Store;
            EmailStoreSearchReport report = store.Search(
                query.ToStoreQuery(ResolveFolder(store, query.Folder)), cancellationToken: cancellationToken);
            foreach (EmailStoreSearchResult match in report.Results) {
                cancellationToken.ThrowIfCancellationRequested();
                EmailStoreItem item = store.ReadItem(match.Reference, new EmailStoreItemReadOptions {
                    Parts = EmailStoreItemReadParts.Metadata | EmailStoreItemReadParts.Bodies |
                        EmailStoreItemReadParts.Recipients | EmailStoreItemReadParts.AttachmentMetadata
                }, cancellationToken);
                messages.Add(new MailSourceMessage(source, item.Document, match.Reference,
                    FolderPath(store, item.FolderId), item.ContentAvailability));
            }
            source.Validate();
            return new MailSourceReadResult(messages.AsReadOnly(), report.StoppedAtItemLimit);
        }

        EmailDocument document = data.Email ??
            throw new InvalidDataException("The source is not an email or mail store.");
        if (!string.IsNullOrWhiteSpace(query.Folder))
            throw new ArgumentException("Folder filtering requires a mail store.", nameof(query));
        DateTimeOffset? date = document.ReceivedDate ?? document.Date;
        if (Contains(document.Subject, query.SubjectContains) &&
            Contains(document.From?.ToString(), query.SenderContains) &&
            (!query.Since.HasValue || date >= query.Since) && (!query.Before.HasValue || date < query.Before))
            messages.Add(new MailSourceMessage(source, document));
        source.Validate();
        return new MailSourceReadResult(messages.AsReadOnly(), stoppedAtScanLimit: false);
    }

    private static bool Contains(string? value, string? fragment) => string.IsNullOrWhiteSpace(fragment) ||
        (value ?? string.Empty).IndexOf(fragment!, StringComparison.OrdinalIgnoreCase) >= 0;

    private static string FolderPath(EmailStore store, EmailStoreFolderId id) =>
        string.Join("/", store.FolderCatalog.GetPath(id).Select(folder => folder.Name));

    private static EmailStoreFolderId? ResolveFolder(EmailStore store, string? path) {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string normalized = path!.Replace('\\', '/').Trim('/');
        var folders = store.Folders.Select(folder => (folder.Id, folder.Name, Path: FolderPath(store, folder.Id))).ToArray();
        var exact = folders.Where(folder =>
            string.Equals(folder.Path, normalized, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (exact.Length == 1) return exact[0].Id;
        var candidates = folders.Where(folder =>
            string.Equals(folder.Name, normalized, StringComparison.OrdinalIgnoreCase) ||
            folder.Path.EndsWith("/" + normalized, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (candidates.Length == 1) return candidates[0].Id;
        throw new ArgumentException(candidates.Length == 0
            ? $"Folder '{path}' was not found."
            : $"Folder '{path}' is ambiguous. Use its full folder path.", nameof(path));
    }
}

// Remembers the file's size and timestamp, so a later save can refuse a source that changed.
internal sealed class MailSourceFile {
    private readonly long _length;
    private readonly DateTime _lastWrite;

    internal MailSourceFile(string path) {
        Path = System.IO.Path.GetFullPath(path);
        var info = new FileInfo(Path);
        if (!info.Exists)
            throw new FileNotFoundException("An existing local email or store file is required.", Path);
        _length = info.Length;
        _lastWrite = info.LastWriteTimeUtc;
    }

    internal string Path { get; }

    internal void Validate() {
        var info = new FileInfo(Path);
        if (!info.Exists || info.Length != _length || info.LastWriteTimeUtc != _lastWrite)
            throw new IOException("The email source changed or was removed. Read it again before saving attachments or exporting.");
    }

    internal EmailDataArtifact Open(bool content, CancellationToken cancellationToken) {
        EmailDataArtifact data = EmailDataArtifact.Open(Path, new EmailDataOpenOptions {
            Email = new EmailLoadOptions {
                IncludeAttachmentContent = content, IncludeEmbeddedMessages = content,
                ContentStorage = content ? EmailReadContentStorage.TemporaryFiles : EmailReadContentStorage.Memory
            }
        }, cancellationToken);
        if (data.EmailReport?.HasErrors != true) return data;
        string errors = string.Join("; ", data.EmailReport.NativeDiagnostics
            .Where(diagnostic => diagnostic.Severity == OfficeDiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.Code + ": " + diagnostic.Message));
        data.Dispose();
        throw new InvalidDataException(errors);
    }
}
