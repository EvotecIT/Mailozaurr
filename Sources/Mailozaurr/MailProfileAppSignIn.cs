namespace Mailozaurr;

/// <summary>
/// Sign-in without a user for Microsoft 365 profiles: an app registration for SMTP, IMAP, POP3 and Graph, and a managed
/// identity for Graph. Both get their token when a session starts, so the profile never stores one.
/// </summary>
internal static class MailProfileAppSignIn {
    internal const string ManagedIdentityGraphOnly =
        "A managed identity works with Graph profiles only. For SMTP, IMAP and POP3, set 'authFlow' to 'appOnly' and use an app registration with a client secret or certificate.";

    internal static bool UsesManagedIdentity(MailProfile profile) => HasFlow(profile, MailProfileAuthFlowNames.ManagedIdentity);

    internal static bool UsesAppOnly(MailProfile profile) => HasFlow(profile, MailProfileAuthFlowNames.AppOnly);

    internal static bool IsServerProfile(MailProfile profile) =>
        profile.Kind is MailProfileKind.Smtp or MailProfileKind.Imap or MailProfileKind.Pop3;

    /// <summary>Returns the Microsoft 365 cloud of the profile. Profiles without the setting use the worldwide one.</summary>
    internal static MicrosoftCloud GetCloud(MailProfile profile) {
        string? name = GetSetting(profile, MailProfileSettingsKeys.Cloud);
        if (name == null) return MicrosoftCloud.Global;
        return MicrosoftCloudEndpoints.TryParseCloud(name, out MicrosoftCloud cloud) ? cloud : throw new InvalidOperationException(UnknownCloud(name));
    }

    /// <summary>Saves the cloud. The worldwide one needs no setting, so profiles for it stay as they were.</summary>
    internal static void SetCloud(MailProfile profile, MicrosoftCloud cloud) {
        string? saved = GetSetting(profile, MailProfileSettingsKeys.Cloud) ?? nameof(MicrosoftCloud.Global);
        if (!MicrosoftCloudEndpoints.TryParseCloud(saved, out MicrosoftCloud savedCloud) || savedCloud != cloud) {
            // The saved redirect address and scopes name hosts of the saved cloud.
            profile.Settings.Remove(MailProfileSettingsKeys.RedirectUri);
            profile.Settings.Remove(MailProfileSettingsKeys.OAuthScopes);
        }
        if (cloud == MicrosoftCloud.Global) profile.Settings.Remove(MailProfileSettingsKeys.Cloud);
        else profile.Settings[MailProfileSettingsKeys.Cloud] = cloud.ToString();
    }

    private static string UnknownCloud(string name) =>
        $"Profile setting '{MailProfileSettingsKeys.Cloud}' has the unknown value '{name}'. {MicrosoftCloudEndpoints.KnownClouds}";

    /// <summary>Returns the protocol mode. An app always signs in with OAuth2, so the profile need not repeat it.</summary>
    internal static ProtocolAuthMode GetAuthMode(MailProfile profile) {
        if (UsesAppOnly(profile)) return ProtocolAuthMode.OAuth2;
        profile.Settings.TryGetValue(MailProfileSettingsKeys.AuthMode, out var rawMode);
        return ProtocolAuth.ParseMode(rawMode, ProtocolAuthMode.Basic);
    }

    /// <summary>Returns the password or access token for an SMTP, IMAP or POP3 session.</summary>
    internal static async Task<string> ResolveServerSecretAsync(MailProfile profile, string userName, IMailSecretStore? store, CancellationToken cancellationToken) {
        if (UsesManagedIdentity(profile)) throw new InvalidOperationException(ManagedIdentityGraphOnly);
        if (GetCloudError(profile) is { } cloudError) throw new InvalidOperationException(cloudError);
        if (UsesAppOnly(profile)) {
            GraphCredential credential = await CreateAppCredentialAsync(profile, store, cancellationToken).ConfigureAwait(false);
            return (await OAuthHelpers.AcquireO365AppOnlyTokenAsync(userName, credential, cancellationToken).ConfigureAwait(false)).AccessToken;
        }

        bool oauth = GetAuthMode(profile) == ProtocolAuthMode.OAuth2;
        string name = oauth ? MailSecretNames.AccessToken : MailSecretNames.Password;
        string? secret = await ReadAsync(store, profile, name, cancellationToken).ConfigureAwait(false);
        if (secret == null && oauth) secret = await ReadAsync(store, profile, MailSecretNames.Password, cancellationToken).ConfigureAwait(false);
        return secret ?? throw new InvalidOperationException($"Secret '{name}' is required for profile '{profile.Id}'.");
    }

    /// <summary>Returns the credential of a Graph profile that uses a managed identity.</summary>
    internal static GraphCredential CreateManagedIdentityCredential(MailProfile profile) {
        string? error = FindSettingErrors(profile).FirstOrDefault();
        if (error != null) throw new InvalidOperationException(error);
        return new GraphCredential {
            UseManagedIdentity = true,
            Cloud = GetCloud(profile),
            ClientId = GetSetting(profile, MailProfileSettingsKeys.ClientId) ?? string.Empty
        };
    }

    /// <summary>Explains what an app-only or managed identity profile lacks, judging by its settings alone.</summary>
    internal static IEnumerable<string> FindSettingErrors(MailProfile profile) {
        if (GetCloudError(profile) is { } cloudError) yield return cloudError;
        if (UsesManagedIdentity(profile)) {
            if (IsServerProfile(profile)) {
                yield return ManagedIdentityGraphOnly;
            } else if (profile.Kind == MailProfileKind.Graph) {
                string? clientId = GetSetting(profile, MailProfileSettingsKeys.ClientId);
                if (clientId != null && !Guid.TryParse(clientId, out _)) {
                    yield return "The client id of a user-assigned managed identity must be a GUID. Leave it out for the system-assigned identity.";
                }
                if (GetSetting(profile, MailProfileSettingsKeys.CertificatePath) != null) {
                    yield return "A managed identity needs no certificate. Remove 'certificatePath', or set 'authFlow' to 'appOnly'.";
                }
            }
        } else if (UsesAppOnly(profile) && (IsServerProfile(profile) || profile.Kind == MailProfileKind.Graph)) {
            foreach (string key in new[] { MailProfileSettingsKeys.ClientId, MailProfileSettingsKeys.TenantId }) {
                if (GetSetting(profile, key) == null) yield return $"Profile setting '{key}' is required when 'authFlow' is 'appOnly'.";
            }
            string? mode = GetSetting(profile, MailProfileSettingsKeys.AuthMode);
            if (IsServerProfile(profile) && mode != null && ProtocolAuth.ParseMode(mode) != ProtocolAuthMode.OAuth2) {
                yield return "An app signs in with OAuth2. Remove 'authMode', or set it to 'oauth2'.";
            }
        }
    }

    /// <summary>Explains an unknown cloud, or a mail server that would get a password or token of another cloud.</summary>
    private static string? GetCloudError(MailProfile profile) {
        if (!IsServerProfile(profile) && profile.Kind != MailProfileKind.Graph) return null;
        string? name = GetSetting(profile, MailProfileSettingsKeys.Cloud);
        if (name != null && !MicrosoftCloudEndpoints.TryParseCloud(name, out _)) return UnknownCloud(name);
        if (!IsServerProfile(profile) || name == null && !UsesAppOnly(profile)) return null;

        IEnumerable<string?> servers = profile.SmtpDelivery == null
            ? new[] { GetSetting(profile, MailProfileSettingsKeys.Server) }
            : (profile.SmtpDelivery.Servers ?? new()).Select(server => server?.Server);
        try {
            foreach (string? server in servers) {
                if (!string.IsNullOrWhiteSpace(server)) MicrosoftCloudEndpoints.For(GetCloud(profile)).RequireMailServer(server!);
            }
        } catch (InvalidOperationException exception) {
            return exception.Message;
        }
        return null;
    }

    private static async Task<GraphCredential> CreateAppCredentialAsync(MailProfile profile, IMailSecretStore? store, CancellationToken cancellationToken) {
        string? error = FindSettingErrors(profile).FirstOrDefault();
        if (error != null) throw new InvalidOperationException(error);
        string? clientSecret = await ReadAsync(store, profile, MailSecretNames.ClientSecret, cancellationToken).ConfigureAwait(false);
        string? certificatePath = GetSetting(profile, MailProfileSettingsKeys.CertificatePath);
        if (clientSecret == null && certificatePath == null) {
            throw new InvalidOperationException(
                $"Profile '{profile.Id}' signs in as an app and requires secret '{MailSecretNames.ClientSecret}' or setting '{MailProfileSettingsKeys.CertificatePath}'.");
        }
        return new GraphCredential {
            Cloud = GetCloud(profile),
            ClientId = GetSetting(profile, MailProfileSettingsKeys.ClientId)!,
            DirectoryId = GetSetting(profile, MailProfileSettingsKeys.TenantId)!,
            ClientSecret = clientSecret?.Trim(),
            CertificatePath = certificatePath,
            CertificatePassword = certificatePath == null
                ? null
                : await ReadAsync(store, profile, MailSecretNames.CertificatePassword, cancellationToken).ConfigureAwait(false)
        };
    }

    private static bool HasFlow(MailProfile profile, string flow) =>
        string.Equals(GetSetting(profile, MailProfileSettingsKeys.AuthFlow), flow, StringComparison.OrdinalIgnoreCase);

    private static string? GetSetting(MailProfile profile, string key) =>
        profile.Settings.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private static async Task<string?> ReadAsync(IMailSecretStore? store, MailProfile profile, string name, CancellationToken cancellationToken) {
        string? value = store == null ? null : await store.GetSecretAsync(profile.Id, name, cancellationToken).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
