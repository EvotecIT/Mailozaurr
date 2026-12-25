namespace Mailozaurr.PowerShell;

/// <summary>Turns the -Proxy and -ProxyCredential cmdlet parameters into library settings.</summary>
internal static class MailProxyCmdletSupport {
    internal static MailProxyOptions? Create(string? proxy, PSCredential? credential) {
        if (string.IsNullOrWhiteSpace(proxy)) {
            if (credential != null) {
                throw new PSArgumentException("-ProxyCredential requires -Proxy.");
            }

            return null;
        }

        return MailProxyOptions.Parse(proxy!, credential?.GetNetworkCredential());
    }
}
