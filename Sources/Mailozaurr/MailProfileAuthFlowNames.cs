namespace Mailozaurr;

/// <summary>
/// Well-known authentication flow names persisted with reusable profiles.
/// </summary>
public static class MailProfileAuthFlowNames {
    /// <summary>Interactive user login backed by provider token cache.</summary>
    public const string Interactive = "interactive";

    /// <summary>Manually supplied access token.</summary>
    public const string ManualToken = "manualToken";

    /// <summary>
    /// The app registration signs in without a user, with a client secret or certificate. Works for Graph, SMTP, IMAP and
    /// POP3 profiles; a new token is requested when one is needed and is not stored.
    /// </summary>
    public const string AppOnly = "appOnly";

    /// <summary>
    /// The managed identity of the Azure resource signs in, without any stored secret. Graph profiles only. Set the client id
    /// for a user-assigned identity.
    /// </summary>
    public const string ManagedIdentity = "managedIdentity";
}