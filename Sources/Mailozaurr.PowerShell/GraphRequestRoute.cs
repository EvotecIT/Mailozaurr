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
}
