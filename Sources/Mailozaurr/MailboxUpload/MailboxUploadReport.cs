namespace Mailozaurr.MailboxUpload;

/// <summary>Result of a mailbox upload, or of its plan.</summary>
public sealed class MailboxUploadReport {
    internal MailboxUploadReport(string mailbox, string journalPath, bool isPlan, bool resumed, MailboxUploadCounts counts,
        IReadOnlyDictionary<MailboxUploadSkipReason, int> skipped, IReadOnlyList<MailboxUploadFolder> folders,
        IReadOnlyList<MailboxUploadIssue> issues, IReadOnlyDictionary<string, int> notes, string? stopReason, TimeSpan duration) {
        Mailbox = mailbox;
        JournalPath = journalPath;
        IsPlan = isPlan;
        Resumed = resumed;
        Counts = counts;
        SkippedByReason = skipped;
        Folders = folders;
        Issues = issues;
        Notes = notes;
        StopReason = stopReason;
        Duration = duration;
    }

    /// <summary>Target mailbox.</summary>
    public string Mailbox { get; }

    /// <summary>File that records what was uploaded.</summary>
    public string JournalPath { get; }

    /// <summary>True when nothing was uploaded and the report only shows what an upload would do.</summary>
    public bool IsPlan { get; }

    /// <summary>Whether this run continued from an existing journal.</summary>
    public bool Resumed { get; }

    /// <summary>Counts of all messages and items that were read.</summary>
    public MailboxUploadCounts Counts { get; }

    /// <summary>Messages an upload would add. Only a plan counts them.</summary>
    public int ItemsPlanned => Counts.Planned;

    /// <summary>Messages added to the mailbox in this run.</summary>
    public int ItemsUploaded => Counts.Uploaded;

    /// <summary>Items that were left out on purpose. <see cref="SkippedByReason"/> has the reasons.</summary>
    public int ItemsSkipped => Counts.Skipped;

    /// <summary>Items that could not be read or that the server refused.</summary>
    public int ItemsFailed => Counts.Failed;

    /// <summary>Messages that may or may not be in the mailbox, because the server did not answer and could not tell afterwards.</summary>
    public int ItemsUncertain => Counts.Uncertain;

    /// <summary>Number of skipped items for each reason.</summary>
    public IReadOnlyDictionary<MailboxUploadSkipReason, int> SkippedByReason { get; }

    /// <summary>Source folders with their target folder and counts.</summary>
    public IReadOnlyList<MailboxUploadFolder> Folders { get; }

    /// <summary>Items that failed, are uncertain, were skipped or lost content, up to the configured limit.</summary>
    public IReadOnlyList<MailboxUploadIssue> Issues { get; }

    /// <summary>Properties the mailbox can't keep, with the number of messages.</summary>
    public IReadOnlyDictionary<string, int> Notes { get; }

    /// <summary>Why the upload stopped before the end, or null when it read every source.</summary>
    public string? StopReason { get; }

    /// <summary>Elapsed time of this run.</summary>
    public TimeSpan Duration { get; }

    /// <summary>True when every source was read and no item failed or is uncertain.</summary>
    public bool IsSuccessful => StopReason == null && ItemsFailed == 0 && ItemsUncertain == 0;
}

/// <summary>Item counts of an upload.</summary>
public sealed class MailboxUploadCounts {
    /// <summary>Messages an upload would add. Only a plan counts them.</summary>
    public int Planned { get; internal set; }

    /// <summary>Messages added to the mailbox.</summary>
    public int Uploaded { get; internal set; }

    /// <summary>Items left out on purpose.</summary>
    public int Skipped { get; internal set; }

    /// <summary>Items that could not be read or uploaded.</summary>
    public int Failed { get; internal set; }

    /// <summary>Messages that may or may not be in the mailbox.</summary>
    public int Uncertain { get; internal set; }

    internal MailboxUploadCounts Copy() => (MailboxUploadCounts)MemberwiseClone();

    /// <inheritdoc />
    public override string ToString() => Planned > 0
        ? $"Planned={Planned}; Skipped={Skipped}; Failed={Failed}; Uncertain={Uncertain}"
        : $"Uploaded={Uploaded}; Skipped={Skipped}; Failed={Failed}; Uncertain={Uncertain}";
}

/// <summary>One source folder and where its messages go.</summary>
public sealed class MailboxUploadFolder {
    internal MailboxUploadFolder(string sourcePath, string folderPath) {
        SourcePath = sourcePath;
        FolderPath = folderPath;
    }

    /// <summary>File or directory that holds the folder.</summary>
    public string SourcePath { get; }

    /// <summary>Folder path inside the source. Empty for single files.</summary>
    public string FolderPath { get; }

    /// <summary>Folder or label in the mailbox, or null when no message of this folder is uploaded.</summary>
    public string? TargetFolder { get; internal set; }

    /// <summary>Whether the target folder did not exist before.</summary>
    public bool IsNew { get; internal set; }

    /// <summary>Counts for this folder.</summary>
    public MailboxUploadCounts Counts { get; } = new();

    /// <inheritdoc />
    public override string ToString() => $"{FolderPath} -> {TargetFolder}: {Counts}";
}

/// <summary>Why an item was left out.</summary>
public enum MailboxUploadSkipReason {
    /// <summary>The journal says that the mailbox already has it.</summary>
    AlreadyUploaded,
    /// <summary>A message with the same Message-ID is in the target folder.</summary>
    AlreadyInFolder,
    /// <summary>The date is outside the requested range, or a range was given and the message has no date.</summary>
    OutsideDateRange,
    /// <summary>A contact, appointment, task, note or journal entry.</summary>
    NotMail,
    /// <summary>The source marks the message as deleted.</summary>
    Deleted
}

/// <summary>What happened to a reported item.</summary>
public enum MailboxUploadIssueKind {
    /// <summary>The message was uploaded but some of its content was not kept.</summary>
    Partial,
    /// <summary>The item was left out on purpose.</summary>
    Skipped,
    /// <summary>The item could not be read or uploaded.</summary>
    Failed,
    /// <summary>The message may or may not be in the mailbox.</summary>
    Uncertain
}

/// <summary>One reported item.</summary>
public sealed class MailboxUploadIssue {
    internal MailboxUploadIssue(MailboxUploadIssueKind kind, string sourcePath, string folderPath, string? itemId, string? subject, string message) {
        Kind = kind;
        SourcePath = sourcePath;
        FolderPath = folderPath;
        ItemId = itemId;
        Subject = subject;
        Message = message;
    }

    /// <summary>What happened to the item.</summary>
    public MailboxUploadIssueKind Kind { get; }

    /// <summary>File or directory that holds the item.</summary>
    public string SourcePath { get; }

    /// <summary>Folder path inside the source. Empty for single files.</summary>
    public string FolderPath { get; }

    /// <summary>Item id inside the source. Null for single files.</summary>
    public string? ItemId { get; }

    /// <summary>Subject, when it could be read.</summary>
    public string? Subject { get; }

    /// <summary>Reason.</summary>
    public string Message { get; }

    /// <inheritdoc />
    public override string ToString() => $"{Kind}: '{Subject ?? ItemId}' in '{SourcePath}'{(FolderPath.Length == 0 ? string.Empty : $" ({FolderPath})")}: {Message}";
}
