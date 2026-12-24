using System.Management.Automation;

namespace Mailozaurr.PowerShell;

internal static class PowerShellFileSystemPath {
    // Resolve on the pipeline thread before awaiting; provider-internal paths are not necessarily files.
    public static string Resolve(SessionState sessionState, string path) {
        // UNC paths are already complete, and a location such as Cert: or HKLM: would claim them for its own provider.
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return path;
        string resolved = sessionState.Path.GetUnresolvedProviderPathFromPSPath(path, out ProviderInfo provider, out _);
        if (provider.Name != "FileSystem") {
            throw new PSArgumentException("The path must be a FileSystem path.");
        }
        return resolved;
    }

    /// <summary>Resolves input files and expands wildcards. A pattern without a match writes an error and is left out.</summary>
    public static string[] ResolveInputFiles(AsyncPSCmdlet cmdlet, IEnumerable<string> paths) {
        var files = new List<string>();
        foreach (string path in paths) {
            string literal = Resolve(cmdlet.SessionState, path);
            // A backtick escapes a wildcard, as tab completion does for mail`[1`].eml, so only the provider can resolve it.
            if (File.Exists(literal) || !WildcardPattern.ContainsWildcardCharacters(path) && path.IndexOf('`') < 0) {
                files.Add(literal);
                continue;
            }
            string[] matches;
            try {
                matches = cmdlet.SessionState.Path.GetResolvedProviderPathFromPSPath(path, out _).Where(File.Exists).ToArray();
            } catch (ItemNotFoundException) {
                matches = Array.Empty<string>();
            }
            if (matches.Length == 0) {
                cmdlet.WriteError(new ErrorRecord(new FileNotFoundException($"No file matches '{path}'."),
                    "MailFileNotFound", ErrorCategory.ObjectNotFound, path));
            }
            files.AddRange(matches);
        }
        return files.ToArray();
    }

    /// <summary>Resolves an optional path. A missing or blank one is returned unchanged.</summary>
    public static string? ResolveOptional(SessionState sessionState, string? path) =>
        string.IsNullOrWhiteSpace(path) ? path : Resolve(sessionState, path!);
}
