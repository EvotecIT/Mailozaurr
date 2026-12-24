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

    /// <summary>Resolves input files and expands wildcards. A path that cannot be resolved writes an error and is left out.</summary>
    public static string[] ResolveInputFiles(AsyncPSCmdlet cmdlet, IEnumerable<string> paths) {
        var files = new List<string>();
        foreach (string path in paths) {
            string[] matches = Array.Empty<string>();
            Exception? failure = null;
            try {
                string literal = Resolve(cmdlet.SessionState, path);
                // A backtick escapes a wildcard, as tab completion does for mail`[1`].eml, so only the provider can resolve it.
                matches = File.Exists(literal) || !WildcardPattern.ContainsWildcardCharacters(path) && path.IndexOf('`') < 0
                    ? new[] { literal }
                    : cmdlet.SessionState.Path.GetResolvedProviderPathFromPSPath(path, out _).Where(File.Exists).ToArray();
            } catch (ItemNotFoundException) {
                // Reported below, like a pattern without a match.
            } catch (Exception exception) when (exception is SessionStateException or ProviderInvocationException or PSArgumentException) {
                failure = exception;
            }
            if (matches.Length == 0) {
                cmdlet.WriteError(new ErrorRecord(failure ?? new FileNotFoundException($"No file matches '{path}'."),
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
