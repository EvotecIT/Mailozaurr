namespace Mailozaurr;

/// <summary>
/// Shared defaults used by profile-based authentication flows.
/// </summary>
public static class MailProfileAuthDefaults {
    /// <summary>Default Gmail mail scope.</summary>
    public static readonly IReadOnlyList<string> GmailScopes = new[] { "https://mail.google.com/" };

    /// <summary>
    /// Opt-in Gmail scopes for the complete profile-backed mailbox service, including
    /// server-side filter management. These scopes are not requested by default.
    /// </summary>
    public static readonly IReadOnlyList<string> GmailMailboxFeatureScopes = new[] {
        "https://mail.google.com/",
        "https://www.googleapis.com/auth/gmail.settings.basic"
    };

    /// <summary>Default Microsoft Graph mail scopes.</summary>
    public static readonly IReadOnlyList<string> GraphScopes = GetGraphScopes(MicrosoftCloud.Global);

    /// <summary>
    /// Opt-in Microsoft Graph scopes for the complete profile-backed mailbox service,
    /// including Inbox rules and calendar events. These scopes are not requested by default.
    /// </summary>
    public static readonly IReadOnlyList<string> GraphMailboxFeatureScopes = GetGraphMailboxFeatureScopes(MicrosoftCloud.Global);

    /// <summary>Returns the <see cref="GraphScopes"/> of a Microsoft 365 cloud.</summary>
    /// <param name="cloud">Cloud of the tenant.</param>
    public static IReadOnlyList<string> GetGraphScopes(MicrosoftCloud cloud) =>
        BuildGraphScopes(cloud, "Mail.ReadWrite", "Mail.Send");

    /// <summary>Returns the <see cref="GraphMailboxFeatureScopes"/> of a Microsoft 365 cloud.</summary>
    /// <param name="cloud">Cloud of the tenant.</param>
    public static IReadOnlyList<string> GetGraphMailboxFeatureScopes(MicrosoftCloud cloud) =>
        BuildGraphScopes(cloud, "Mail.ReadWrite", "Mail.Send", "MailboxSettings.ReadWrite", "Calendars.ReadWrite");

    private static IReadOnlyList<string> BuildGraphScopes(MicrosoftCloud cloud, params string[] permissions) =>
        new[] { "email", "offline_access" }
            .Concat(permissions.Select(permission => $"{MicrosoftCloudEndpoints.For(cloud).GraphResource}/{permission}"))
            .ToArray();

    /// <summary>Default redirect URI used by native Microsoft identity flows in the worldwide cloud.</summary>
    public const string GraphRedirectUri = "https://login.microsoftonline.com/common/oauth2/nativeclient";

    /// <summary>Refresh window used when deciding whether a token should be reacquired.</summary>
    public static readonly TimeSpan TokenRefreshWindow = TimeSpan.FromMinutes(5);
}
