using System.Net.Http;
using Mailozaurr.MailboxUpload;

namespace Mailozaurr.PowerShell;

/// <summary>
/// <para type="synopsis">Uploads saved mail into an IMAP or Gmail mailbox, for example to move old PST files to a new server.</para>
/// </summary>
/// <remarks>
/// <para type="description">Reads EML, MSG, OFT, TNEF and EMLX files, mbox files, PST, OST, OLM and DBX stores, and mailbox directories such as Maildir. One message is read at a time, the source is not changed, and no mail is sent.</para>
/// <para type="description">EML, EMLX, Maildir and mbox messages go up as they are stored, so their signatures stay valid. Only LF line ends become CRLF, as mail protocols require, and over IMAP a message without a line end at its end gets one. Outlook items are converted to MIME, and the report lists what the conversion did not keep. Contacts, appointments, tasks, notes and messages marked as deleted are skipped and counted.</para>
/// <para type="description">Inbox, Sent, Drafts, Trash, Junk and Archive go to the folders the mailbox uses for them. Other folders are created. Single message files go to the Inbox. With TargetFolder, everything goes below that folder instead.</para>
/// <para type="description">An IMAP server keeps the received date, the read, flagged, answered and draft state, and categories when the folder accepts keywords. Gmail keeps the read and flagged state, turns folders and categories into labels and dates a message by its Date header. A message without a read state is uploaded as read.</para>
/// <para type="description">The journal file records every message, so the same command continues after an interruption without uploading a message twice. When the connection ends during an upload, the command looks for the message on the server before it tries again. The message counts as uploaded only when a new message in the target folder has the same content. If the command can't tell, for example because the server changes messages when it stores them, it reports the message as uncertain and does not upload it again. Keep the journal until the migration is finished, and run it with the same source paths, server and port. Do not change the sources between the runs: when messages are removed from an mbox file, the ones after them count as new.</para>
/// <para type="description">Use WhatIf to see the folders and message counts first. It reads the sources and the folder list of the mailbox, and writes nothing.</para>
/// </remarks>
/// <example>
///   <summary>Show what would be uploaded</summary>
///   <code>$imap = Connect-IMAP -Server 'imap.example.com' -Port 993 -Options SslOnConnect -Credential $credential
/// (Copy-MailToMailbox -Path 'C:\Mail\archive.pst' -Client $imap -WhatIf).Folders</code>
///   <para>Lists each folder of the PST with its target folder and the number of messages.</para>
/// </example>
/// <example>
///   <summary>Upload a PST and continue after an interruption</summary>
///   <code>Copy-MailToMailbox -Path 'C:\Mail\archive.pst' -Client $imap -JournalPath 'C:\Mail\archive.journal'</code>
///   <para>Run the same command again to continue. It skips the messages the journal has.</para>
/// </example>
/// <example>
///   <summary>Upload one year of an mbox file into one Gmail label</summary>
///   <code>Copy-MailToMailbox -Path './Archive.mbox' -GmailAccount 'user@example.com' -Credential $token -TargetFolder 'Old mail' -StartDate '2024-01-01' -EndDate '2025-01-01'</code>
///   <para>The credential has the account name and an access token with the scope gmail.modify.</para>
/// </example>
/// <example>
///   <summary>Upload a folder of EML files</summary>
///   <code>Get-ChildItem 'C:\Mail' -Filter *.eml | Copy-MailToMailbox -Client $imap -TargetFolder 'Imported' -SkipExisting</code>
///   <para>Leaves out messages whose Message-ID is already in the folder Imported.</para>
/// </example>
[Cmdlet(VerbsCommon.Copy, "MailToMailbox", SupportsShouldProcess = true, DefaultParameterSetName = "IMAP")]
[OutputType(typeof(MailboxUploadReport))]
public sealed class CmdletCopyMailToMailbox : MailStoreCmdletBase {
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);
    private readonly List<string> _paths = new();

    /// <summary>Message files, mbox files, stores or mailbox directories. File names can have wildcards.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [Alias("FullName")]
    [ValidateNotNullOrEmpty]
    [SupportsWildcards]
    [FullPath]
    public string[] Path { get; set; } = Array.Empty<string>();

    /// <summary>IMAP connection from Connect-IMAP. Defaults to the current session.</summary>
    [Parameter(ParameterSetName = "IMAP")]
    [ValidateNotNull]
    public ImapConnectionInfo? Client { get; set; }

    /// <summary>Gmail account that receives the messages.</summary>
    [Parameter(Mandatory = true, ParameterSetName = "Gmail")]
    [ValidateNotNullOrEmpty]
    public string? GmailAccount { get; set; }

    /// <summary>Credential with the access token as the password, from Connect-OAuthGoogle. The token needs the scope gmail.modify or https://mail.google.com/.</summary>
    [Parameter(Mandatory = true, ParameterSetName = "Gmail")]
    [ValidateNotNull]
    public PSCredential? Credential { get; set; }

    /// <summary>Folder or label that receives everything, such as 'Old mail\2019'. The folders of the source are created below it.</summary>
    [Parameter]
    public string? TargetFolder { get; set; }

    /// <summary>Folder path patterns of a store to upload, such as 'Inbox' or 'Inbox\Projects*'. A matching folder's subfolders are included. Messages outside any folder, such as those at the top of a Maildir, count as 'Inbox'.</summary>
    [Parameter]
    [SupportsWildcards]
    public string[]? IncludeFolder { get; set; }

    /// <summary>Folder path patterns of a store to leave out, such as 'Deleted Items'. A matching folder's subfolders are left out too.</summary>
    [Parameter]
    [SupportsWildcards]
    public string[]? ExcludeFolder { get; set; }

    /// <summary>Uploads messages received on or after this time. The sent date counts when a message has no received date.</summary>
    [Parameter]
    public DateTime? StartDate { get; set; }

    /// <summary>Uploads messages received before this time.</summary>
    [Parameter]
    public DateTime? EndDate { get; set; }

    /// <summary>Leaves out messages whose Message-ID is already in the target folder. The server is asked about every message, so this is slower. WhatIf counts these messages too.</summary>
    [Parameter]
    public SwitchParameter SkipExisting { get; set; }

    /// <summary>File that records what was uploaded. Defaults to mailbox-upload.ACCOUNT.journal next to the first source.</summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string? JournalPath { get; set; }

    /// <summary>Stops at the first message that can't be read or uploaded instead of listing it in the report.</summary>
    [Parameter]
    public SwitchParameter StopOnItemError { get; set; }

    /// <summary>Collects the sources.</summary>
    protected override Task ProcessRecordAsync() {
        foreach (string path in Path) {
            // Tab completion escapes the brackets of a folder name with backticks.
            string literal = PowerShellFileSystemPath.Resolve(SessionState, path);
            if (!Directory.Exists(literal) && !WildcardPattern.ContainsWildcardCharacters(path)) literal = PowerShellFileSystemPath.Resolve(SessionState, WildcardPattern.Unescape(path));
            if (Directory.Exists(literal)) _paths.Add(literal);
            else _paths.AddRange(PowerShellFileSystemPath.ResolveInputFiles(this, new[] { path }));
        }
        return Task.CompletedTask;
    }

    /// <summary>Runs the upload.</summary>
    protected override async Task EndProcessingAsync() {
        if (_paths.Count == 0) return;
        string account;
        MailboxUploadTarget target;
        GmailApiClient? gmail = null;
        if (ParameterSetName == "Gmail") {
            account = GmailAccount!;
            // The default timeout of 100 seconds is too short for a large message on a slow line.
            gmail = new GmailApiClient(new HttpClient { Timeout = TimeSpan.FromMinutes(15) },
                credential: new OAuthCredential { UserName = account, AccessToken = Credential!.GetNetworkCredential().Password, ExpiresOn = DateTimeOffset.MaxValue },
                ownsHttpClient: true);
            target = new GmailMailboxUploadTarget(gmail, account);
        } else {
            ImapConnectionInfo? connection = Client ?? DefaultSessions.ImapSession;
            if (connection?.Data == null) {
                WriteWarning("Copy-MailToMailbox - Client not provided and no default session available.");
                return;
            }
            if (string.IsNullOrWhiteSpace(connection.UserName)) {
                throw new PSArgumentException("The connection has no user name. Use a connection from Connect-IMAP.", nameof(Client));
            }
            account = connection.UserName!;
            string server = Uri.TryCreate(connection.Uri, UriKind.Absolute, out Uri? uri) ? $"{uri.Host}:{uri.Port}" : connection.Uri;
            Func<CancellationToken, Task<MailKit.Net.Imap.ImapClient>>? reconnect = connection.Reconnect == null ? null : async token => {
                MailKit.Net.Imap.ImapClient lost = connection.Data;
                connection.Data = await connection.Reconnect(token).ConfigureAwait(false);
                lost.Dispose();
                return connection.Data;
            };
            target = new ImapMailboxUploadTarget(connection.Data, $"{account} on {server}", reconnect);
        }
        using GmailApiClient? ownedGmail = gmail;

        string journal = JournalPath != null
            ? PowerShellFileSystemPath.Resolve(SessionState, JournalPath)
            : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_paths[0].TrimEnd('\\', '/')) ?? _paths[0], $"mailbox-upload.{CmdletExportGraphMailboxToPst.SanitizeFileName(account)}.journal");
        var progress = new ThrottledProgress(this, account);
        MailboxUploadOptions options = BuildOptions(journal, progress);
        var uploader = new MailboxUploader(target, options);
        string sources = _paths.Count == 1 ? $"'{_paths[0]}'" : $"{_paths.Count} sources";
        bool upload = ShouldProcess(account, $"Upload mail from {sources}");
        if (!upload && !IsWhatIf()) return;
        try {
            MailboxUploadReport report = await (upload ? uploader.UploadAsync(CancelToken) : uploader.PlanAsync(CancelToken)).ConfigureAwait(false);
            progress.Complete();
            foreach (MailboxUploadIssue issue in report.Issues) {
                if (issue.Kind is MailboxUploadIssueKind.Failed or MailboxUploadIssueKind.Uncertain) WriteWarning(issue.ToString());
                else WriteVerbose(issue.ToString());
            }
            foreach (KeyValuePair<string, int> note in report.Notes) WriteVerbose($"{note.Key} Messages: {note.Value}.");
            WriteObject(report);
            if (report.StopReason != null) {
                WriteError(new ErrorRecord(new InvalidOperationException(report.StopReason), "MailboxUploadStopped", ErrorCategory.WriteError, account));
            }
        } catch (Exception exception) when (!CancelToken.IsCancellationRequested) {
            progress.Complete();
            WriteError(new ErrorRecord(exception, "MailboxUploadFailed", ErrorCategory.WriteError, account));
        }
    }

    private MailboxUploadOptions BuildOptions(string journal, IProgress<MailboxUploadProgress> progress) {
        var options = new MailboxUploadOptions {
            JournalPath = journal,
            TargetFolder = TargetFolder,
            StartDate = ToOffset(StartDate),
            EndDate = ToOffset(EndDate),
            SkipExisting = SkipExisting.IsPresent,
            StopOnItemError = StopOnItemError.IsPresent,
            Progress = progress
        };
        foreach (string path in _paths) options.SourcePaths.Add(path);
        foreach (string pattern in IncludeFolder ?? Array.Empty<string>()) options.IncludeFolders.Add(pattern);
        foreach (string pattern in ExcludeFolder ?? Array.Empty<string>()) options.ExcludeFolders.Add(pattern);
        return options;
    }

    // Answering no to a confirmation also ends here, and must not start a plan.
    private bool IsWhatIf() => MyInvocation.BoundParameters.TryGetValue("WhatIf", out object? value)
        ? value is SwitchParameter { IsPresent: true }
        : LanguagePrimitives.IsTrue(SessionState.PSVariable.GetValue("WhatIfPreference"));

    private static DateTimeOffset? ToOffset(DateTime? value) => value is { } date
        ? new DateTimeOffset(date.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(date, DateTimeKind.Local) : date)
        : null;

    /// <summary>Windows PowerShell turns an item of Get-ChildItem into its name without the folder.</summary>
    private sealed class FullPathAttribute : ArgumentTransformationAttribute {
        public override object Transform(EngineIntrinsics engineIntrinsics, object inputData) =>
            (inputData as PSObject)?.BaseObject is FileSystemInfo item ? WildcardPattern.Escape(item.FullName) : inputData;
    }

    private sealed class ThrottledProgress : IProgress<MailboxUploadProgress> {
        private readonly CmdletCopyMailToMailbox _cmdlet;
        private readonly ProgressRecord _record;
        private DateTime _lastWrite = DateTime.MinValue;

        internal ThrottledProgress(CmdletCopyMailToMailbox cmdlet, string account) {
            _cmdlet = cmdlet;
            _record = new ProgressRecord(1, $"Uploading mail to {account}", "Reading folders");
        }

        public void Report(MailboxUploadProgress value) {
            DateTime now = DateTime.UtcNow;
            if (now - _lastWrite < ProgressInterval) return;
            _lastWrite = now;
            _record.StatusDescription = $"{System.IO.Path.GetFileName(value.SourcePath)} {value.FolderPath}: {value.Counts}";
            _cmdlet.WriteProgress(_record);
        }

        internal void Complete() {
            _record.RecordType = ProgressRecordType.Completed;
            _cmdlet.WriteProgress(_record);
        }
    }
}
