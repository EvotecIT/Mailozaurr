using System.Diagnostics;

namespace Mailozaurr.MailboxUpload;

/// <summary>
/// Uploads saved mail into a mailbox: message files, mbox files, Outlook, Thunderbird, Apple Mail and Maildir stores with their folders.
/// Nothing is sent, and the source is only read.
/// </summary>
/// <remarks>
/// Every upload is recorded in a journal, so an interrupted upload can be repeated. A message whose upload got no answer is looked up
/// on the server before it is uploaded again. It counts as uploaded only when a new message in the target folder has the same bytes.
/// When it can't be told whether the message arrived, it is reported as uncertain, left alone and looked up again by the next run.
/// The sources must not change between the runs. The place of a message in an mbox file is part of its journal entry.
/// </remarks>
public sealed class MailboxUploader {
    private const int MaxAttempts = 6;
    private readonly MailboxUploadTarget _target;
    private readonly MailboxUploadOptions _options;

    /// <summary>Creates an uploader.</summary>
    /// <param name="target">Mailbox that receives the messages.</param>
    /// <param name="options">Sources, filters and journal.</param>
    public MailboxUploader(MailboxUploadTarget target, MailboxUploadOptions options) {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>Shortest wait before another attempt. Tests set it to zero.</summary>
    internal int RetryDelayMilliseconds { get; set; } = 1000;

    /// <summary>Reads the sources and shows where the messages would go. Nothing is written to the mailbox or the journal.</summary>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    public Task<MailboxUploadReport> PlanAsync(CancellationToken cancellationToken = default) => RunAsync(plan: true, cancellationToken);

    /// <summary>Uploads the messages.</summary>
    /// <param name="cancellationToken">Token used to cancel the operation. The next run continues from the journal.</param>
    /// <exception cref="FileNotFoundException">A source path does not exist.</exception>
    /// <exception cref="InvalidDataException">The journal belongs to another mailbox or is damaged.</exception>
    public Task<MailboxUploadReport> UploadAsync(CancellationToken cancellationToken = default) => RunAsync(plan: _target.IsDryRun, cancellationToken);

    private async Task<MailboxUploadReport> RunAsync(bool plan, CancellationToken cancellationToken) {
        if (_options.SourcePaths.Count == 0) throw new ArgumentException("At least one source path is required.");
        if (string.IsNullOrWhiteSpace(_options.JournalPath)) throw new ArgumentException("A journal path is required.");
        string[] sources = _options.SourcePaths.Select(Path.GetFullPath).ToArray();
        foreach (string source in sources) {
            if (!File.Exists(source) && !Directory.Exists(source)) throw new FileNotFoundException($"The source '{source}' was not found.", source);
        }
        string mailbox;
        try {
            mailbox = await CallAsync(() => _target.GetMailboxAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        } catch (MailboxUploadException exception) {
            throw new InvalidOperationException(exception.Message, exception);
        }
        string journalPath = Path.GetFullPath(_options.JournalPath);
        using MailboxUploadJournal journal = MailboxUploadJournal.Open(journalPath, mailbox, readOnly: plan);
        var run = new Run(this, journal, plan);
        await run.UploadAsync(sources, cancellationToken).ConfigureAwait(false);
        return run.CreateReport(mailbox, journalPath);
    }

    /// <summary>Repeats a request that is safe to repeat.</summary>
    private async Task<T> CallAsync<T>(Func<Task<T>> request, CancellationToken cancellationToken) {
        bool reconnect = false;
        for (int attempt = 0; ; attempt++) {
            try {
                cancellationToken.ThrowIfCancellationRequested();
                if (reconnect) await _target.ReconnectAsync(cancellationToken).ConfigureAwait(false);
                reconnect = false;
                return await request().ConfigureAwait(false);
            } catch (MailboxUploadException exception) when (exception.Failure is MailboxUploadFailure.Throttled or MailboxUploadFailure.NoAnswer) {
                if (attempt + 1 >= MaxAttempts) throw new MailboxUploadException(MailboxUploadFailure.Stop, exception.Message, exception);
                reconnect |= exception.Failure == MailboxUploadFailure.NoAnswer;
                await WaitAsync(attempt, exception.RetryAfter, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private Task WaitAsync(int attempt, TimeSpan? retryAfter, CancellationToken cancellationToken) => retryAfter is { } wait
        ? Task.Delay(wait, cancellationToken)
        : HttpRetryPolicy.DelayAsync(RetryDelayMilliseconds, 2, attempt, 60_000, RetryDelayMilliseconds, cancellationToken);

    /// <summary>State of one run.</summary>
    private sealed class Run {
        private readonly MailboxUploader _owner;
        private readonly MailboxUploadOptions _options;
        private readonly MailboxUploadTarget _target;
        private readonly MailboxUploadJournal _journal;
        private readonly bool _plan;
        private readonly string[] _root;
        private readonly Stopwatch _elapsed = Stopwatch.StartNew();
        private readonly MailboxUploadCounts _counts = new();
        private readonly Dictionary<MailboxUploadSkipReason, int> _skipped = new();
        private readonly List<MailboxUploadIssue> _issues = new();
        private readonly Dictionary<string, int> _notes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, MailboxUploadFolder> _folders = new(StringComparer.Ordinal);
        private readonly List<MailboxUploadFolder> _folderOrder = new();
        private readonly Dictionary<string, MailboxUploadTargetFolder> _targetFolders = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _targetErrors = new(StringComparer.Ordinal);
        private string? _stopReason;

        internal Run(MailboxUploader owner, MailboxUploadJournal journal, bool plan) {
            _owner = owner;
            _options = owner._options;
            _target = owner._target;
            _journal = journal;
            _plan = plan;
            _root = (_options.TargetFolder ?? string.Empty).Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(name => name.Trim()).Where(name => name.Length > 0).ToArray();
        }

        internal async Task UploadAsync(string[] sources, CancellationToken cancellationToken) {
            foreach (string source in sources) {
                foreach (MailboxUploadItem item in MailboxUploadSource.Read(source, IsSelected, cancellationToken)) {
                    cancellationToken.ThrowIfCancellationRequested();
                    MailboxUploadFolder folder = GetFolder(item.Folder);
                    int problems = _counts.Failed + _counts.Uncertain;
                    try {
                        await ProcessAsync(item, folder, cancellationToken).ConfigureAwait(false);
                    } catch (MailboxUploadException exception) when (exception.Failure == MailboxUploadFailure.Stop) {
                        Fail(item, folder, exception.Message);
                        _stopReason = exception.Message;
                    } catch (Exception) when (cancellationToken.IsCancellationRequested) {
                        // The connection reports a canceled request in its own way.
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                    if (_stopReason == null && _options.StopOnItemError && _counts.Failed + _counts.Uncertain > problems) {
                        _stopReason = "The upload stopped at the first item that failed.";
                    }
                    _options.Progress?.Report(new MailboxUploadProgress(source, item.Folder.Path, _counts.Copy()));
                    if (_stopReason != null) return;
                }
            }
        }

        internal MailboxUploadReport CreateReport(string mailbox, string journalPath) => new(mailbox, journalPath, _plan, _journal.Resumed, _counts, _skipped, _folderOrder, _issues, _notes, _stopReason, _elapsed.Elapsed);

        private async Task ProcessAsync(MailboxUploadItem item, MailboxUploadFolder folder, CancellationToken cancellationToken) {
            if (item.Error != null) {
                Fail(item, folder, item.Error);
                return;
            }
            if (!item.IsMail) {
                Skip(item, folder, MailboxUploadSkipReason.NotMail, "This is not a mail message.");
                return;
            }
            if (item.IsDeleted) {
                Skip(item, folder, MailboxUploadSkipReason.Deleted, "The source marks this message as deleted.");
                return;
            }
            if (_options.StartDate != null && !(item.Date >= _options.StartDate) || _options.EndDate != null && !(item.Date < _options.EndDate)) {
                Skip(item, folder, MailboxUploadSkipReason.OutsideDateRange, null);
                return;
            }
            string key = GetKey(item);
            if (_journal.IsUploaded(key)) {
                Skip(item, folder, MailboxUploadSkipReason.AlreadyUploaded, null);
                return;
            }

            MailboxUploadTargetFolder target;
            try {
                target = await GetTargetAsync(item.Folder, folder, cancellationToken).ConfigureAwait(false);
            } catch (MailboxUploadException exception) when (exception.Failure == MailboxUploadFailure.Refused) {
                Fail(item, folder, exception.Message);
                return;
            }
            if (_plan) {
                Count(folder, counts => counts.Planned++);
                return;
            }

            MailboxUploadMessage message;
            try {
                message = item.Read(cancellationToken);
            } catch (Exception exception) when (MailboxUploadSource.IsReadError(exception)) {
                Fail(item, folder, exception.Message);
                return;
            }
            try {
                if (_journal.GetOpenAttempt(key) is { } earlier && await SettleAsync(item, folder, key, earlier, cancellationToken).ConfigureAwait(false)) return;
                if (_options.SkipExisting && message.MessageId != null &&
                    await _owner.CallAsync(() => _target.ContainsAsync(target, message.MessageId, cancellationToken), cancellationToken).ConfigureAwait(false)) {
                    Skip(item, folder, MailboxUploadSkipReason.AlreadyInFolder, "A message with the same Message-ID is in the target folder.");
                    return;
                }
                await SendAsync(item, folder, key, target, message, cancellationToken).ConfigureAwait(false);
            } catch (MailboxUploadException exception) when (exception.Failure == MailboxUploadFailure.Refused) {
                Fail(item, folder, exception.Message);
            }
        }

        private async Task SendAsync(MailboxUploadItem item, MailboxUploadFolder folder, string key, MailboxUploadTargetFolder target, MailboxUploadMessage message, CancellationToken cancellationToken) {
            for (int attempt = 0; ; attempt++) {
                string? position = await _owner.CallAsync(() => _target.GetPositionAsync(target, cancellationToken), cancellationToken).ConfigureAwait(false);
                byte[] sent = _target.GetSentBytes(message.Content);
                var started = new MailboxUploadAttempt(target.Id, message.MessageId, sent.LongLength, MailboxUploadSource.Hash(sent), position);
                _journal.Start(key, started);
                var notes = new HashSet<string>(StringComparer.Ordinal);
                MailboxUploadException failure;
                try {
                    string? serverId = await _target.UploadAsync(target, message, text => notes.Add(text), cancellationToken).ConfigureAwait(false);
                    _journal.Complete(key, serverId);
                    foreach (string note in notes) _notes[note] = _notes.TryGetValue(note, out int count) ? count + 1 : 1;
                    CountUploaded(item, folder, message);
                    return;
                } catch (MailboxUploadFolderChangedException) {
                    _journal.Abandon(key);
                    _targetFolders.Clear();
                    target = await GetTargetAsync(item.Folder, folder, cancellationToken).ConfigureAwait(false);
                    continue;
                } catch (MailboxUploadException exception) when (exception.Failure is MailboxUploadFailure.Stop or MailboxUploadFailure.Refused) {
                    // The server answered that it did not take the message.
                    _journal.Abandon(key);
                    throw;
                } catch (MailboxUploadException exception) {
                    failure = exception;
                }
                bool last = attempt + 1 >= MaxAttempts;
                if (failure.Failure == MailboxUploadFailure.Throttled) {
                    _journal.Abandon(key);
                    if (last) throw new MailboxUploadException(MailboxUploadFailure.Stop, $"The server keeps asking to slow down. Run the same upload later; it continues from the journal. {failure.Message}", failure);
                    await _owner.WaitAsync(attempt, failure.RetryAfter, cancellationToken).ConfigureAwait(false);
                    continue;
                }
                await _owner.WaitAsync(attempt, null, cancellationToken).ConfigureAwait(false);
                if (await SettleAsync(item, folder, key, started, cancellationToken, message).ConfigureAwait(false)) return;
                if (last) throw new MailboxUploadException(MailboxUploadFailure.Stop, failure.Message, failure);
            }
        }

        /// <summary>Finds out what happened to an upload without an answer.</summary>
        /// <returns>False when the message is not in the mailbox and can be uploaded again.</returns>
        private async Task<bool> SettleAsync(MailboxUploadItem item, MailboxUploadFolder folder, string key, MailboxUploadAttempt attempt, CancellationToken cancellationToken, MailboxUploadMessage? message = null) {
            MailboxUploadSearchResult result;
            try {
                result = await FindAsync().ConfigureAwait(false);
                if (result.Search == MailboxUploadSearch.Missing) {
                    // The server can still be working on a message it received just before the connection ended.
                    await _owner.WaitAsync(1, null, cancellationToken).ConfigureAwait(false);
                    result = await FindAsync().ConfigureAwait(false);
                }
            } catch (MailboxUploadException exception) when (exception.Failure == MailboxUploadFailure.Stop) {
                // The journal keeps the attempt, so the next run looks for the message first.
                Report(MailboxUploadIssueKind.Uncertain, item, "The connection ended during the upload. The next run checks whether the message arrived.");
                Count(folder, counts => counts.Uncertain++);
                _stopReason = exception.Message;
                return true;
            } catch (MailboxUploadException exception) when (exception.Failure == MailboxUploadFailure.Refused) {
                Report(MailboxUploadIssueKind.Uncertain, item, $"The server did not answer the upload and refused to look for the message in '{attempt.Folder}'. The next run looks again. {exception.Message}");
                Count(folder, counts => counts.Uncertain++);
                return true;
            }
            switch (result.Search) {
                case MailboxUploadSearch.Found when !attempt.HasUnidentifiedCopy:
                    _journal.Complete(key, result.ServerId);
                    if (message != null) CountUploaded(item, folder, message);
                    else Skip(item, folder, MailboxUploadSkipReason.AlreadyUploaded, null);
                    return true;
                case MailboxUploadSearch.Missing:
                    _journal.Abandon(key);
                    return false;
                default:
                    Report(MailboxUploadIssueKind.Uncertain, item, $"The server did not answer the upload, and it can't be told whether the message is in '{attempt.Folder}'. Check the folder before you upload the message again.");
                    Count(folder, counts => counts.Uncertain++);
                    return true;
            }

            Task<MailboxUploadSearchResult> FindAsync() => _owner.CallAsync(() => _target.FindAsync(attempt, _journal.IsKnownServerId, cancellationToken), cancellationToken);
        }

        private async Task<MailboxUploadTargetFolder> GetTargetAsync(MailboxUploadSourceFolder source, MailboxUploadFolder folder, CancellationToken cancellationToken) {
            string id = source.Target.Role + "|" + string.Join("\n", _root.Length > 0 ? source.Names : source.Target.Names);
            if (_targetErrors.TryGetValue(id, out string? error)) throw new MailboxUploadException(MailboxUploadFailure.Refused, error);
            if (!_targetFolders.TryGetValue(id, out MailboxUploadTargetFolder? target)) {
                MailboxUploadFolderPath path = GetTargetPath(source);
                try {
                    target = await _owner.CallAsync(() => _target.GetFolderAsync(path, create: !_plan, cancellationToken), cancellationToken).ConfigureAwait(false);
                } catch (MailboxUploadException exception) when (exception.Failure == MailboxUploadFailure.Refused) {
                    _targetErrors[id] = $"The target folder can't be used. {exception.Message}";
                    throw new MailboxUploadException(MailboxUploadFailure.Refused, _targetErrors[id], exception);
                }
                _targetFolders[id] = target;
            }
            folder.TargetFolder = target.Name;
            folder.IsNew |= target.IsNew;
            return target;
        }

        private MailboxUploadFolderPath GetTargetPath(MailboxUploadSourceFolder source) {
            if (_root.Length > 0) {
                // Everything stays together below the chosen folder, with the folder names of the source.
                return new MailboxUploadFolderPath(MailboxUploadFolderRole.None, _root.Concat(source.Names).ToArray());
            }
            return source.Target.Names.Count == 0 ? new MailboxUploadFolderPath(MailboxUploadFolderRole.Inbox, new[] { "Inbox" }) : source.Target;
        }

        private MailboxUploadFolder GetFolder(MailboxUploadSourceFolder source) {
            string id = source.SourcePath + "|" + source.Path;
            if (!_folders.TryGetValue(id, out MailboxUploadFolder? folder)) {
                folder = new MailboxUploadFolder(source.SourcePath, source.Path);
                _folders.Add(id, folder);
                _folderOrder.Add(folder);
            }
            return folder;
        }

        // The same message can be uploaded once from each source, and once below each target folder.
        private string GetKey(MailboxUploadItem item) {
            string source = Path.DirectorySeparatorChar == '\\' ? item.Folder.SourcePath.ToUpperInvariant() : item.Folder.SourcePath;
            return MailboxUploadSource.Hash(string.Join("\n", string.Join("\\", _root), source, item.Id, item.Identity));
        }

        private bool IsSelected(string path) => (_options.IncludeFolders.Count == 0 || Matches(path, _options.IncludeFolders)) && !Matches(path, _options.ExcludeFolders);

        private static bool Matches(string path, IList<string> patterns) => MailboxExport.GraphMailboxPstExporter.MatchesSelfOrParent(path, patterns);

        private void CountUploaded(MailboxUploadItem item, MailboxUploadFolder folder, MailboxUploadMessage message) {
            Count(folder, counts => counts.Uploaded++);
            if (message.Losses.Count > 0) Report(MailboxUploadIssueKind.Partial, item, string.Join(" ", message.Losses));
        }

        private void Fail(MailboxUploadItem item, MailboxUploadFolder folder, string message) {
            Count(folder, counts => counts.Failed++);
            Report(MailboxUploadIssueKind.Failed, item, message);
        }

        private void Skip(MailboxUploadItem item, MailboxUploadFolder folder, MailboxUploadSkipReason reason, string? message) {
            Count(folder, counts => counts.Skipped++);
            _skipped[reason] = _skipped.TryGetValue(reason, out int count) ? count + 1 : 1;
            if (message != null) Report(MailboxUploadIssueKind.Skipped, item, message);
        }

        private void Count(MailboxUploadFolder folder, Action<MailboxUploadCounts> change) {
            change(_counts);
            change(folder.Counts);
        }

        private void Report(MailboxUploadIssueKind kind, MailboxUploadItem item, string message) {
            if (_issues.Count < _options.MaxReportedIssues) _issues.Add(new MailboxUploadIssue(kind, item.Folder.SourcePath, item.Folder.Path, item.Id, item.Subject, message));
        }
    }
}
