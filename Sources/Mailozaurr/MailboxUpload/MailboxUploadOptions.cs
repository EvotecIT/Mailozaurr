namespace Mailozaurr.MailboxUpload;

/// <summary>Options for <see cref="MailboxUploader"/>.</summary>
public sealed class MailboxUploadOptions {
    /// <summary>
    /// Message files (EML, MSG, OFT, TNEF, EMLX), mbox files, PST, OST, OLM and DBX stores, and mailbox directories such as Maildir.
    /// </summary>
    public IList<string> SourcePaths { get; } = new List<string>();

    /// <summary>
    /// File that records what was uploaded. When it exists, the upload continues from it and leaves out what the target already
    /// has. Keep it until the migration is finished, and use the same source paths each time.
    /// </summary>
    public string JournalPath { get; set; } = string.Empty;

    /// <summary>
    /// Folder or label that receives everything, such as <c>Old mail\2019</c>. Without it, Inbox, Sent, Drafts, Trash, Junk and
    /// Archive go to the folders the mailbox uses for them, other folders are created next to them, and single files go to the Inbox.
    /// </summary>
    public string? TargetFolder { get; set; }

    /// <summary>
    /// Store folder patterns to include, with <c>*</c> and <c>?</c> wildcards. A folder is selected when it or one of
    /// its parents matches. Paths use backslashes, for example <c>Inbox\Projects</c>. Empty selects every folder.
    /// Messages outside any folder of a store, such as those at the top of a Maildir, count as <c>Inbox</c>.
    /// </summary>
    public IList<string> IncludeFolders { get; } = new List<string>();

    /// <summary>Store folder patterns to exclude. A folder is excluded when it or one of its parents matches.</summary>
    public IList<string> ExcludeFolders { get; } = new List<string>();

    /// <summary>Inclusive lower bound for the received date, or the sent date when a message has no received date.</summary>
    public DateTimeOffset? StartDate { get; set; }

    /// <summary>Exclusive upper bound for the received date, or the sent date when a message has no received date.</summary>
    public DateTimeOffset? EndDate { get; set; }

    /// <summary>
    /// Leaves out messages whose Message-ID is already in the target folder. This asks the server about every message, so it is slower.
    /// Messages without a Message-ID are uploaded.
    /// </summary>
    public bool SkipExisting { get; set; }

    /// <summary>Stops at the first message that can't be read or uploaded instead of recording it and continuing.</summary>
    public bool StopOnItemError { get; set; }

    /// <summary>Largest number of entries kept in <see cref="MailboxUploadReport.Issues"/>. Counts stay exact.</summary>
    public int MaxReportedIssues { get; set; } = 1000;

    /// <summary>Optional progress receiver.</summary>
    public IProgress<MailboxUploadProgress>? Progress { get; set; }
}

/// <summary>Progress of a mailbox upload.</summary>
public sealed class MailboxUploadProgress {
    internal MailboxUploadProgress(string sourcePath, string folderPath, MailboxUploadCounts counts) {
        SourcePath = sourcePath;
        FolderPath = folderPath;
        Counts = counts;
    }

    /// <summary>File or directory being read.</summary>
    public string SourcePath { get; }

    /// <summary>Store folder being read. Empty for single files.</summary>
    public string FolderPath { get; }

    /// <summary>Counts so far.</summary>
    public MailboxUploadCounts Counts { get; }
}
