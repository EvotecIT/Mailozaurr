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

    /// <summary>Resolves input files and expands wildcards. A pattern without a match is returned as a literal path.</summary>
    public static string[] ResolveInputFiles(SessionState sessionState, IEnumerable<string> paths) =>
        paths.SelectMany(path => {
            string literal = Resolve(sessionState, path);
            if (!WildcardPattern.ContainsWildcardCharacters(path) || File.Exists(literal)) return new[] { literal };
            string[] matches = sessionState.Path.GetResolvedProviderPathFromPSPath(path, out _).Where(File.Exists).ToArray();
            return matches.Length == 0 ? new[] { literal } : matches;
        }).ToArray();

    /// <summary>Resolves an optional path. A missing or blank one is returned unchanged.</summary>
    public static string? ResolveOptional(SessionState sessionState, string? path) =>
        string.IsNullOrWhiteSpace(path) ? path : Resolve(sessionState, path!);
}
