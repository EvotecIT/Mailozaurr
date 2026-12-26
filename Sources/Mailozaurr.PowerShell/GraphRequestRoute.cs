using System.Collections;
using System.Collections.ObjectModel;

namespace Mailozaurr.PowerShell;

/// <summary>Chooses between a Mailozaurr connection and <c>Invoke-MgGraphRequest</c>.</summary>
internal static class GraphRequestRoute {
    /// <summary>Whether to use <c>Invoke-MgGraphRequest</c>, which has a sign-in of its own.</summary>
    /// <exception cref="PSArgumentException">Both were asked for.</exception>
    internal static bool UsesMgGraph(SwitchParameter mgGraphRequest, GraphConnectionInfo? connection) {
        if (mgGraphRequest.IsPresent && connection != null) throw new PSArgumentException("Use either -Connection or -MgGraphRequest. Invoke-MgGraphRequest uses the sign-in of Connect-MgGraph.");
        return mgGraphRequest.IsPresent;
    }

    /// <summary>Returns the address without its host, so <c>Invoke-MgGraphRequest</c> uses the cloud Connect-MgGraph signed in to.</summary>
    internal static string ForMgGraph(string address) {
        string root = MicrosoftCloudEndpoints.For(MicrosoftCloud.Global).GraphResource + "/";
        return address.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? address.Substring(root.Length) : address;
    }

    /// <summary>Reads every page of a list with <c>Invoke-MgGraphRequest</c>, up to a limit.</summary>
    internal static List<Dictionary<string, object>> List(PSCmdlet command, string address, int? limit = null) {
        var items = new List<Dictionary<string, object>>();
        string? next = ForMgGraph(address);
        while (!string.IsNullOrEmpty(next)) {
            string? following = null;
            foreach (PSObject result in Invoke(command, "GET", next!)) {
                if (ToNative(result) is not Dictionary<string, object> page) continue;
                if (page.TryGetValue("value", out object? value) && value is object[] entries) {
                    foreach (var item in entries.OfType<Dictionary<string, object>>()) {
                        items.Add(item);
                        if (limit.HasValue && items.Count >= limit.Value) return items;
                    }
                }
                if (page.TryGetValue("@odata.nextLink", out object? link) && link is string text) following = WithoutHost(text);
            }
            next = following;
        }
        return items;
    }

    /// <summary>Deletes an item with <c>Invoke-MgGraphRequest</c>.</summary>
    internal static void Delete(PSCmdlet command, string address) => Invoke(command, "DELETE", ForMgGraph(address));

    private static Collection<PSObject> Invoke(PSCmdlet command, string method, string address) {
        using var powerShell = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
        powerShell.AddCommand("Invoke-MgGraphRequest")
            .AddParameter("Method", method)
            .AddParameter("Uri", address)
            .AddParameter("ErrorAction", ActionPreference.Stop);
        return InvokeChecked(command, powerShell);
    }

    /// <summary>Runs Invoke-MgGraphRequest and also throws for an error it only reported.</summary>
    /// <exception cref="RuntimeException">Invoke-MgGraphRequest reported an error.</exception>
    internal static Collection<PSObject> InvokeChecked(PSCmdlet command, System.Management.Automation.PowerShell powerShell) {
        ErrorRecord? previousError = GetLatestError(command);
        Collection<PSObject> results = powerShell.Invoke();
        if (!powerShell.HadErrors && powerShell.Streams.Error.Count == 0) return results;

        ErrorRecord? failure = powerShell.Streams.Error.FirstOrDefault();
        ErrorRecord? latestError = GetLatestError(command);
        if (failure == null && !ReferenceEquals(previousError, latestError)) failure = latestError;
        string message = failure?.ErrorDetails?.Message ?? failure?.Exception?.Message
            ?? powerShell.InvocationStateInfo.Reason?.Message
            ?? "Invoke-MgGraphRequest reported an error.";
        throw new RuntimeException(message, failure?.Exception ?? new InvalidOperationException(message));
    }

    private static ErrorRecord? GetLatestError(PSCmdlet command) =>
        command.SessionState.PSVariable.GetValue("Error") is IList { Count: > 0 } errors ? errors[0] as ErrorRecord : null;

    /// <summary>The link to the next page names the host of the cloud Connect-MgGraph signed in to.</summary>
    private static string WithoutHost(string link) {
        foreach (MicrosoftCloud cloud in Enum.GetValues(typeof(MicrosoftCloud))) {
            string root = MicrosoftCloudEndpoints.For(cloud).GraphResource + "/";
            if (link.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return link.Substring(root.Length);
        }
        throw new InvalidOperationException("The link to the next page doesn't lead to Microsoft Graph.");
    }

    /// <summary>Invoke-MgGraphRequest returns hashtables, or objects when a proxy command converts them.</summary>
    private static object? ToNative(object? value) {
        if (value is PSObject wrapper) {
            if (wrapper.BaseObject is PSCustomObject) return wrapper.Properties.ToDictionary(property => property.Name, property => ToNative(property.Value)!);
            value = wrapper.BaseObject;
        }
        return value switch {
            IDictionary dictionary => dictionary.Keys.Cast<object>().ToDictionary(key => key.ToString()!, key => ToNative(dictionary[key])!),
            string => value,
            IEnumerable list => list.Cast<object?>().Select(ToNative).ToArray(),
            _ => value
        };
    }
}
