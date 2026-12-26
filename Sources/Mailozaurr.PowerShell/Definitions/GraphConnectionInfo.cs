using Mailozaurr;

namespace Mailozaurr.PowerShell;

/// <summary>
/// Represents an authenticated Microsoft Graph connection.
/// </summary>
public class GraphConnectionInfo : ConnectionInfoBase {
    /// <summary>Graph credentials.</summary>
    public GraphCredential Credential { get; set; } = null!;

    /// <summary>Microsoft 365 cloud every command with this connection uses.</summary>
    public MicrosoftCloud Cloud => Credential?.Cloud ?? MicrosoftCloud.Global;

    /// <summary>
    /// OAuth credential obtained using device code or on-behalf-of flow.
    /// </summary>
    public OAuthCredential? OAuthCredential { get; set; }
}