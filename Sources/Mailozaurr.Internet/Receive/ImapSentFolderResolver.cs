using MailKit;
using MailKit.Net.Imap;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Mailozaurr;

/// <summary>
/// Resolves IMAP Sent-folder names using explicit overrides, server attributes, and known names.
/// </summary>
public static class ImapSentFolderResolver {
    /// <summary>
    /// Lightweight IMAP folder metadata used by the resolver.
    /// </summary>
    public sealed class ImapFolderInfo {
        /// <summary>Folder full name as used by IMAP.</summary>
        public string FullName { get; set; } = string.Empty;

        /// <summary>Folder display name.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>True when folder has the IMAP <see cref="FolderAttributes.Sent"/> attribute.</summary>
        public bool IsSent { get; set; }

        /// <summary>True when folder has the IMAP <see cref="FolderAttributes.Trash"/> attribute.</summary>
        public bool IsTrash { get; set; }

        /// <summary>True when folder has the IMAP <see cref="FolderAttributes.Archive"/> attribute.</summary>
        public bool IsArchive { get; set; }

        /// <summary>True when folder has the IMAP <see cref="FolderAttributes.Junk"/> attribute.</summary>
        public bool IsJunk { get; set; }

        /// <summary>True when folder has the IMAP <see cref="FolderAttributes.Drafts"/> attribute.</summary>
        public bool IsDrafts { get; set; }
    }

    /// <summary>
    /// Resolved special-folder mappings for IMAP.
    /// </summary>
    public sealed class ImapSpecialFolderMappings {
        /// <summary>Inbox folder name.</summary>
        public string Inbox { get; set; } = "INBOX";

        /// <summary>Sent folder name.</summary>
        public string Sent { get; set; } = "Sent";

        /// <summary>Drafts folder name, when resolved.</summary>
        public string? Drafts { get; set; }

        /// <summary>Trash folder name, when resolved.</summary>
        public string? Trash { get; set; }

        /// <summary>Archive folder name, when resolved.</summary>
        public string? Archive { get; set; }

        /// <summary>Junk folder name, when resolved.</summary>
        public string? Junk { get; set; }
    }

    /// <summary>
    /// Resolves Sent folder name by enumerating folders from an IMAP client.
    /// </summary>
    public static async Task<string> ResolveSentFolderNameAsync(
        ImapClient client,
        string? requestedFolder,
        string? configuredFolder = null,
        string fallbackFolder = "Sent",
        CancellationToken cancellationToken = default) {
        if (client == null) {
            throw new ArgumentNullException(nameof(client));
        }

        var requested = NormalizeOptionalFolder(requestedFolder);
        if (requested != null) {
            return requested;
        }

        var configured = NormalizeOptionalFolder(configuredFolder);
        if (configured != null) {
            return configured;
        }

        try {
            var folders = await GetFoldersInfoAsync(client, cancellationToken).ConfigureAwait(false);
            return ResolveSentFolderName(
                requestedFolder: null,
                configuredFolder: null,
                folders: folders,
                fallbackFolder: fallbackFolder);
        } catch {
            // Best-effort fallback for servers/providers that fail folder enumeration.
            return NormalizeOptionalFolder(fallbackFolder) ?? "Sent";
        }
    }

    /// <summary>
    /// Resolves Sent folder name from known folder metadata.
    /// </summary>
    public static string ResolveSentFolderName(
        string? requestedFolder,
        IEnumerable<ImapFolderInfo>? folders,
        string fallbackFolder = "Sent") {
        return ResolveSentFolderName(
            requestedFolder: requestedFolder,
            configuredFolder: null,
            folders: folders,
            fallbackFolder: fallbackFolder);
    }

    /// <summary>
    /// Resolves Sent folder name from known folder metadata.
    /// </summary>
    public static string ResolveSentFolderName(
        string? requestedFolder,
        string? configuredFolder,
        IEnumerable<ImapFolderInfo>? folders,
        string fallbackFolder = "Sent") {
        var resolved = ResolveSpecialFolderName(
            requestedFolder: requestedFolder,
            configuredFolder: configuredFolder,
            folders: folders,
            attributePredicate: x => x.IsSent,
            knownNames: SentNames,
            fallbackFolder: fallbackFolder);
        return resolved ?? ResolveFolderName(null, null, fallbackFolder);
    }

    /// <summary>
    /// Resolves Drafts folder name from known folder metadata.
    /// </summary>
    public static string? ResolveDraftsFolderName(
        string? requestedFolder,
        string? configuredFolder,
        IEnumerable<ImapFolderInfo>? folders,
        string? fallbackFolder = null) {
        return ResolveSpecialFolderName(
            requestedFolder: requestedFolder,
            configuredFolder: configuredFolder,
            folders: folders,
            attributePredicate: x => x.IsDrafts,
            knownNames: DraftsNames,
            fallbackFolder: fallbackFolder);
    }

    /// <summary>
    /// Resolves Trash folder name from known folder metadata.
    /// </summary>
    public static string? ResolveTrashFolderName(
        string? requestedFolder,
        string? configuredFolder,
        IEnumerable<ImapFolderInfo>? folders,
        string? fallbackFolder = null) {
        return ResolveSpecialFolderName(
            requestedFolder: requestedFolder,
            configuredFolder: configuredFolder,
            folders: folders,
            attributePredicate: x => x.IsTrash,
            knownNames: TrashNames,
            fallbackFolder: fallbackFolder);
    }

    /// <summary>
    /// Resolves Archive folder name from known folder metadata.
    /// </summary>
    public static string? ResolveArchiveFolderName(
        string? requestedFolder,
        string? configuredFolder,
        IEnumerable<ImapFolderInfo>? folders,
        string? fallbackFolder = null) {
        return ResolveSpecialFolderName(
            requestedFolder: requestedFolder,
            configuredFolder: configuredFolder,
            folders: folders,
            attributePredicate: x => x.IsArchive,
            knownNames: ArchiveNames,
            fallbackFolder: fallbackFolder);
    }

    /// <summary>
    /// Resolves Junk folder name from known folder metadata.
    /// </summary>
    public static string? ResolveJunkFolderName(
        string? requestedFolder,
        string? configuredFolder,
        IEnumerable<ImapFolderInfo>? folders,
        string? fallbackFolder = null) {
        return ResolveSpecialFolderName(
            requestedFolder: requestedFolder,
            configuredFolder: configuredFolder,
            folders: folders,
            attributePredicate: x => x.IsJunk,
            knownNames: JunkNames,
            fallbackFolder: fallbackFolder);
    }

    /// <summary>
    /// Resolves all primary special folders using configuration overrides, attributes, and known names.
    /// </summary>
    public static ImapSpecialFolderMappings ResolveSpecialFolderMappings(
        string? configuredInboxFolder,
        string? configuredSentFolder,
        string? configuredDraftsFolder,
        string? configuredTrashFolder,
        string? configuredArchiveFolder,
        string? configuredJunkFolder,
        IEnumerable<ImapFolderInfo>? folders,
        string? configuredImapFolder) {
        var inboxFallback = ResolveFolderName(null, configuredImapFolder, "INBOX");
        return new ImapSpecialFolderMappings {
            Inbox = ResolveFolderName(requestedFolder: null, configuredFolder: configuredInboxFolder, fallbackFolder: inboxFallback),
            Sent = ResolveSentFolderName(requestedFolder: null, configuredFolder: configuredSentFolder, folders: folders, fallbackFolder: "Sent"),
            Drafts = ResolveDraftsFolderName(requestedFolder: null, configuredFolder: configuredDraftsFolder, folders: folders),
            Trash = ResolveTrashFolderName(requestedFolder: null, configuredFolder: configuredTrashFolder, folders: folders),
            Archive = ResolveArchiveFolderName(requestedFolder: null, configuredFolder: configuredArchiveFolder, folders: folders),
            Junk = ResolveJunkFolderName(requestedFolder: null, configuredFolder: configuredJunkFolder, folders: folders)
        };
    }

    /// <summary>
    /// Lists IMAP folders with metadata suitable for special-folder resolution.
    /// </summary>
    public static async Task<IReadOnlyList<ImapFolderInfo>> ListFoldersInfoAsync(
        ImapClient client,
        CancellationToken cancellationToken = default) {
        if (client == null) {
            throw new ArgumentNullException(nameof(client));
        }

        var folders = await GetFoldersInfoAsync(client, cancellationToken).ConfigureAwait(false);
        folders.Sort((a, b) => string.Compare(a.FullName, b.FullName, StringComparison.OrdinalIgnoreCase));
        return folders;
    }

    /// <summary>
    /// Lists IMAP folder full names.
    /// </summary>
    public static async Task<IReadOnlyList<string>> ListFoldersAsync(
        ImapClient client,
        CancellationToken cancellationToken = default) {
        var folders = await ListFoldersInfoAsync(client, cancellationToken).ConfigureAwait(false);
        var output = new List<string>(folders.Count);
        foreach (var folder in folders) {
            if (string.IsNullOrWhiteSpace(folder.FullName)) {
                continue;
            }

            output.Add(folder.FullName);
        }
        return output;
    }

    private static async Task<List<ImapFolderInfo>> GetFoldersInfoAsync(ImapClient client, CancellationToken cancellationToken) {
        var output = new List<ImapFolderInfo>();
        if (client.PersonalNamespaces.Count > 0) {
            foreach (var ns in client.PersonalNamespaces) {
                var root = client.GetFolder(ns);
                await CollectFoldersInfoAsync(root, output, cancellationToken).ConfigureAwait(false);
            }
        } else {
            var inbox = client.Inbox;
            if (inbox != null) {
                await CollectFoldersInfoAsync(inbox, output, cancellationToken).ConfigureAwait(false);
            }
        }
        return output;
    }

    private static async Task CollectFoldersInfoAsync(IMailFolder folder, List<ImapFolderInfo> output, CancellationToken cancellationToken) {
        if (folder == null) {
            return;
        }

        try {
            var full = folder.FullName ?? folder.Name ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(full) &&
                !output.Exists(x => string.Equals(x.FullName, full, StringComparison.OrdinalIgnoreCase))) {
                output.Add(new ImapFolderInfo {
                    FullName = full,
                    Name = folder.Name is { Length: > 0 } name ? name : full.Split(folder.DirectorySeparator).Last(),
                    IsSent = folder.Attributes.HasFlag(FolderAttributes.Sent),
                    IsTrash = folder.Attributes.HasFlag(FolderAttributes.Trash),
                    IsArchive = folder.Attributes.HasFlag(FolderAttributes.Archive),
                    IsJunk = folder.Attributes.HasFlag(FolderAttributes.Junk),
                    IsDrafts = folder.Attributes.HasFlag(FolderAttributes.Drafts)
                });
            }
        } catch {
            // Best effort.
        }

        IList<IMailFolder> subfolders;
        try {
            subfolders = await folder.GetSubfoldersAsync(false, cancellationToken).ConfigureAwait(false);
        } catch {
            return;
        }

        foreach (var sub in subfolders) {
            await CollectFoldersInfoAsync(sub, output, cancellationToken).ConfigureAwait(false);
        }
    }

    // Names without spaces and punctuation, the most common one first.
    private static readonly string[] SentNames = { "sent", "sentitems", "sentmail", "sentmessages" };
    private static readonly string[] DraftsNames = { "drafts", "draft" };
    private static readonly string[] TrashNames = { "trash", "bin", "deleteditems", "deletedmessages", "deleted", "recyclebin", "wastebasket" };
    private static readonly string[] ArchiveNames = { "archive", "archives", "allmail" };
    private static readonly string[] JunkNames = { "junk", "spam", "junkemail", "junkmail", "bulkmail", "bulk" };

    /// <summary>Position of the folder's own name in the known names, or -1. A part of a name doesn't count: "Presentations" is not "Sent".</summary>
    private static int GetNameRank(ImapFolderInfo folder, string[] knownNames) {
        if (folder.Name.Length > 0) return GetRank(folder.Name, knownNames);
        // The dot can be part of the name, as in "Parent/Sent.Items", or separate folders, as in "INBOX.Sent".
        string leaf = folder.FullName.Split('/', '\\').Last();
        int rank = GetRank(leaf, knownNames);
        return rank >= 0 ? rank : GetRank(leaf.Split('.').Last(), knownNames);
    }

    private static int GetRank(string name, string[] knownNames) =>
        Array.IndexOf(knownNames, new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant());

    private static string? ResolveSpecialFolderName(
        string? requestedFolder,
        string? configuredFolder,
        IEnumerable<ImapFolderInfo>? folders,
        Func<ImapFolderInfo, bool> attributePredicate,
        string[] knownNames,
        string? fallbackFolder) {
        var requested = NormalizeOptionalFolder(requestedFolder);
        if (requested != null) {
            return requested;
        }

        var configured = NormalizeOptionalFolder(configuredFolder);
        if (configured != null) {
            return configured;
        }

        var available = folders?
            .Where(x => !string.IsNullOrWhiteSpace(x.FullName))
            .Select(x => new ImapFolderInfo {
                FullName = x.FullName.Trim(),
                Name = (x.Name ?? string.Empty).Trim(),
                IsSent = x.IsSent,
                IsTrash = x.IsTrash,
                IsArchive = x.IsArchive,
                IsJunk = x.IsJunk,
                IsDrafts = x.IsDrafts
            })
            .ToList() ?? new List<ImapFolderInfo>();

        if (available.Count == 0) {
            return NormalizeOptionalFolder(fallbackFolder);
        }

        var byAttribute = available.FirstOrDefault(attributePredicate);
        if (byAttribute != null) {
            return byAttribute.FullName;
        }

        var byName = available
            .Where(x => GetNameRank(x, knownNames) >= 0)
            .OrderBy(x => GetNameRank(x, knownNames))
            .ThenBy(x => x.FullName.Length)
            .FirstOrDefault();
        if (byName != null) {
            return byName.FullName;
        }

        return NormalizeOptionalFolder(fallbackFolder);
    }

    private static string ResolveFolderName(string? requestedFolder, string? configuredFolder, string fallbackFolder = "INBOX") {
        var requested = NormalizeOptionalFolder(requestedFolder);
        if (requested != null) {
            return requested;
        }

        var configured = NormalizeOptionalFolder(configuredFolder);
        if (configured != null) {
            return configured;
        }

        var fallback = NormalizeOptionalFolder(fallbackFolder);
        return fallback ?? "INBOX";
    }

    private static string? NormalizeOptionalFolder(string? value) {
        var trimmed = value?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }
}