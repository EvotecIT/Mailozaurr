using Microsoft.Identity.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

namespace Mailozaurr;

/// <summary>
/// Helper methods for acquiring OAuth tokens for various services.
/// </summary>
public static class OAuthHelpers {
    internal static string[] NormalizeScopes(IEnumerable<string> scopes) =>
        scopes?
            .Where(scope => !string.IsNullOrWhiteSpace(scope))
            .Select(scope => scope.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(scope => scope, StringComparer.OrdinalIgnoreCase)
            .ToArray()
        ?? Array.Empty<string>();

    private static string BuildO365LegacyCacheKey(string userName) => $"o365:{userName}";

    private static string? BuildO365CacheKey(
        string? login,
        string clientId,
        string tenantId,
        string redirectUri,
        IEnumerable<string> scopes) {
        if (string.IsNullOrWhiteSpace(login)) {
            return null;
        }

        var normalizedScopes = NormalizeScopes(scopes);
        var scopeKey = normalizedScopes.Length == 0 ? "default" : string.Join(" ", normalizedScopes);
        return $"o365:{login!.Trim()}|{clientId.Trim()}|{tenantId.Trim()}|{redirectUri.Trim()}|{scopeKey}";
    }

    private static async Task PersistO365CredentialAsync(
        OAuthCredential credential,
        string clientId,
        string tenantId,
        string redirectUri,
        IEnumerable<string> scopes) {
        if (credential == null) {
            throw new ArgumentNullException(nameof(credential));
        }
        if (string.IsNullOrWhiteSpace(credential.UserName)) {
            return;
        }

        credential.ClientId = clientId;
        await OAuthTokenCache.SetAsync(BuildO365LegacyCacheKey(credential.UserName), credential).ConfigureAwait(false);

        var compositeKey = BuildO365CacheKey(credential.UserName, clientId, tenantId, redirectUri, scopes);
        if (compositeKey != null) {
            await OAuthTokenCache.SetAsync(compositeKey, credential).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Acquires an OAuth token for Office 365 using an interactive browser flow.
    /// </summary>
    /// <param name="login">Optional login hint for the account.</param>
    /// <param name="clientId">The application (client) identifier.</param>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <param name="redirectUri">The redirect URI registered for the application.</param>
    /// <param name="scopes">The scopes to request for the token.</param>
    /// <returns>A credential containing the access token.</returns>
    public static async Task<OAuthCredential> AcquireO365TokenInteractiveAsync(
        string? login,
        string clientId,
        string tenantId,
        string redirectUri,
        IEnumerable<string> scopes) {
        var options = new PublicClientApplicationOptions {
            ClientId = clientId,
            TenantId = tenantId,
            RedirectUri = redirectUri
        };
        var app = PublicClientApplicationBuilder.CreateWithApplicationOptions(options).Build();
        TokenCacheHelper.RegisterCache(app.UserTokenCache);
        AuthenticationResult result;
        var accounts = await app.GetAccountsAsync();
        IAccount? account = null;
        if (!string.IsNullOrWhiteSpace(login)) {
            account = accounts.FirstOrDefault(a => string.Equals(a.Username, login, StringComparison.OrdinalIgnoreCase));
        } else {
            account = accounts.FirstOrDefault();
        }
        if (account != null) {
            try {
                result = await app.AcquireTokenSilent(scopes, account).ExecuteAsync();
            } catch (MsalUiRequiredException) {
                result = await AcquireO365TokenInteractivePromptAsync(app, login, scopes).ConfigureAwait(false);
            }
        } else {
            result = await AcquireO365TokenInteractivePromptAsync(app, login, scopes).ConfigureAwait(false);
        }
        var cred = new OAuthCredential {
            UserName = result.Account.Username,
            AccessToken = result.AccessToken,
            ExpiresOn = result.ExpiresOn,
            ClientId = clientId
        };
        await PersistO365CredentialAsync(cred, clientId, tenantId, redirectUri, scopes).ConfigureAwait(false);
        return cred;
    }

    private static Task<AuthenticationResult> AcquireO365TokenInteractivePromptAsync(
        IPublicClientApplication app,
        string? login,
        IEnumerable<string> scopes) {
        var builder = app.AcquireTokenInteractive(scopes);
        if (!string.IsNullOrWhiteSpace(login)) {
            builder = builder.WithLoginHint(login);
        }

        return builder.ExecuteAsync();
    }

    /// <summary>
    /// Attempts to silently acquire a new Office 365 access token using the cached refresh token.
    /// </summary>
    private static async Task<OAuthCredential?> AcquireO365TokenSilentAsync(
        string? login,
        string clientId,
        string tenantId,
        string redirectUri,
        IEnumerable<string> scopes) {
        var options = new PublicClientApplicationOptions {
            ClientId = clientId,
            TenantId = tenantId,
            RedirectUri = redirectUri
        };
        var app = PublicClientApplicationBuilder.CreateWithApplicationOptions(options).Build();
        TokenCacheHelper.RegisterCache(app.UserTokenCache);
        var accounts = await app.GetAccountsAsync();
        IAccount? account = null;
        if (!string.IsNullOrWhiteSpace(login)) {
            account = accounts.FirstOrDefault(a => string.Equals(a.Username, login, StringComparison.OrdinalIgnoreCase));
        } else {
            account = accounts.FirstOrDefault();
        }
        if (account == null) {
            return null;
        }
        try {
            var result = await app.AcquireTokenSilent(scopes, account).ExecuteAsync();
            return new OAuthCredential {
                UserName = result.Account.Username,
                AccessToken = result.AccessToken,
                ExpiresOn = result.ExpiresOn,
                ClientId = clientId
            };
        } catch (MsalUiRequiredException) {
            return null;
        }
    }

    /// <summary>
    /// Attempts to retrieve a cached Office 365 token or acquire a new one if necessary.
    /// </summary>
    public static async Task<OAuthCredential> AcquireO365TokenCachedAsync(
        string? login,
        string clientId,
        string tenantId,
        string redirectUri,
        IEnumerable<string> scopes) {
        var normalizedScopes = NormalizeScopes(scopes);
        var cacheKey = BuildO365CacheKey(login, clientId, tenantId, redirectUri, normalizedScopes);
        if (cacheKey != null) {
            var cached = await OAuthTokenCache.GetAsync(cacheKey);
            if (cached != null && cached.ExpiresOn > DateTimeOffset.UtcNow.AddMinutes(5)) {
                return cached;
            }
            if (cached != null) {
                var refreshed = await AcquireO365TokenSilentAsync(login, clientId, tenantId, redirectUri, normalizedScopes);
                if (refreshed != null) {
                    await PersistO365CredentialAsync(refreshed, clientId, tenantId, redirectUri, normalizedScopes).ConfigureAwait(false);
                    return refreshed;
                }
            }
        }

        var cred = await AcquireO365TokenInteractiveAsync(login, clientId, tenantId, redirectUri, normalizedScopes);
        return cred;
    }

    /// <summary>
    /// Attempts to silently acquire an Office 365 token from the existing token cache without prompting the user.
    /// </summary>
    /// <param name="login">Optional login hint for the cached account.</param>
    /// <param name="clientId">The application (client) identifier.</param>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <param name="redirectUri">The redirect URI registered for the application.</param>
    /// <param name="scopes">The scopes to request for the token.</param>
    /// <returns>The refreshed credential when available; otherwise <c>null</c>.</returns>
    public static async Task<OAuthCredential?> TryAcquireO365TokenSilentAsync(
        string? login,
        string clientId,
        string tenantId,
        string redirectUri,
        IEnumerable<string> scopes) {
        var normalizedScopes = NormalizeScopes(scopes);
        var credential = await AcquireO365TokenSilentAsync(login, clientId, tenantId, redirectUri, normalizedScopes).ConfigureAwait(false);
        if (credential != null) {
            await PersistO365CredentialAsync(credential, clientId, tenantId, redirectUri, normalizedScopes).ConfigureAwait(false);
        }

        return credential;
    }

    /// <summary>
    /// Acquires an Office 365 access token using the device code flow.
    /// </summary>
    /// <param name="clientId">The application (client) identifier.</param>
    /// <param name="tenantId">The tenant (directory) identifier.</param>
    /// <param name="scopes">Scopes to request for the token.</param>
    /// <param name="deviceCodeCallback">Optional callback to display the device code.</param>
    /// <returns>The acquired credential.</returns>
    public static async Task<OAuthCredential> AcquireO365TokenDeviceCodeAsync(
        string clientId,
        string tenantId,
        IEnumerable<string> scopes,
        Func<DeviceCodeResult, Task>? deviceCodeCallback = null) {
        var options = new PublicClientApplicationOptions {
            ClientId = clientId,
            TenantId = tenantId
        };
        var app = PublicClientApplicationBuilder.CreateWithApplicationOptions(options).Build();
        TokenCacheHelper.RegisterCache(app.UserTokenCache);
        deviceCodeCallback ??= result => {
            Console.WriteLine(result.Message);
            return Task.CompletedTask;
        };
        var result = await app.AcquireTokenWithDeviceCode(scopes, deviceCodeCallback).ExecuteAsync();
        var cred = new OAuthCredential {
            UserName = result.Account.Username,
            AccessToken = result.AccessToken,
            ExpiresOn = result.ExpiresOn,
            ClientId = clientId
        };
        await OAuthTokenCache.SetAsync(BuildO365LegacyCacheKey(cred.UserName), cred).ConfigureAwait(false);
        return cred;
    }

    /// <summary>
    /// Acquires an Office 365 access token on behalf of a user using an existing token.
    /// </summary>
    /// <param name="clientId">The application (client) identifier.</param>
    /// <param name="tenantId">The tenant (directory) identifier.</param>
    /// <param name="clientSecret">The client secret for the application.</param>
    /// <param name="userAccessToken">The user access token to exchange.</param>
    /// <param name="scopes">Scopes to request for the new token.</param>
    /// <returns>The acquired credential.</returns>
    public static async Task<OAuthCredential> AcquireO365TokenOnBehalfOfAsync(
        string clientId,
        string tenantId,
        string clientSecret,
        string userAccessToken,
        IEnumerable<string> scopes) {
        var app = ConfidentialClientApplicationBuilder
            .Create(clientId)
            .WithTenantId(tenantId)
            .WithClientSecret(clientSecret)
            .Build();
        var assertion = new UserAssertion(userAccessToken);
        var result = await app.AcquireTokenOnBehalfOf(scopes, assertion).ExecuteAsync();
        return new OAuthCredential {
            UserName = result.Account.Username,
            AccessToken = result.AccessToken,
            ExpiresOn = result.ExpiresOn
        };
    }

    /// <summary>
    /// Acquires an app-only Microsoft Graph token using a certificate.
    /// </summary>
    /// <param name="clientId">The application (client) identifier.</param>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <param name="certificatePath">Path to the certificate file (PFX).</param>
    /// <param name="certificatePassword">Password for the certificate.</param>
    /// <param name="scopes">Optional scopes to request.</param>
    /// <returns>The authorization information including access token.</returns>
    public static async Task<GraphAuthorization> AcquireGraphCertificateTokenAsync(
        string clientId,
        string tenantId,
        string certificatePath,
        string certificatePassword,
        IEnumerable<string>? scopes = null) {
        using var certificate = CertificateDataLoader.LoadPkcs12File(certificatePath, certificatePassword, GraphCertificateStore.ImportKeyStorageFlags);
        return await AcquireGraphCertificateTokenAsync(clientId, tenantId, certificate, scopes).ConfigureAwait(false);
    }

    /// <summary>
    /// Acquires an app-only token using a certificate provided as a byte array.
    /// </summary>
    /// <param name="clientId">The application (client) identifier.</param>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <param name="certificateBytes">Certificate bytes in PFX format.</param>
    /// <param name="certificatePassword">Password for the certificate.</param>
    /// <param name="scopes">Optional scopes to request.</param>
    /// <returns>The authorization information including access token.</returns>
    public static async Task<GraphAuthorization> AcquireGraphCertificateTokenAsync(
        string clientId,
        string tenantId,
        byte[] certificateBytes,
        string certificatePassword,
        IEnumerable<string>? scopes = null) {
        using var certificate = CertificateDataLoader.LoadPkcs12(certificateBytes, certificatePassword, GraphCertificateStore.ImportKeyStorageFlags);
        return await AcquireGraphCertificateTokenAsync(clientId, tenantId, certificate, scopes).ConfigureAwait(false);
    }

    /// <summary>
    /// Acquires an app-only token using a PEM encoded certificate file.
    /// </summary>
    /// <param name="clientId">The application (client) identifier.</param>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <param name="pemPath">Path to the PEM certificate file.</param>
    /// <param name="scopes">Optional scopes to request.</param>
    /// <returns>The authorization information including access token.</returns>
    public static async Task<GraphAuthorization> AcquireGraphCertificatePemTokenAsync(
        string clientId,
        string tenantId,
        string pemPath,
        IEnumerable<string>? scopes = null) {
#if NET5_0_OR_GREATER
        using var certificate = X509Certificate2.CreateFromPemFile(pemPath);
        return await AcquireGraphCertificateTokenAsync(clientId, tenantId, certificate, scopes).ConfigureAwait(false);
#else
        await Task.CompletedTask.ConfigureAwait(false);
        throw new NotSupportedException("PEM certificates are not supported on this framework.");
#endif
    }

    /// <summary>Acquires a Graph token using a caller-owned certificate without exporting its private key.</summary>
    /// <param name="clientId">The application identifier.</param>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <param name="certificate">The certificate with a private key, including a non-exportable store key.</param>
    /// <param name="scopes">Optional application scopes.</param>
    /// <param name="cancellationToken">Cancels authentication.</param>
    /// <returns>The authorization including its expiry.</returns>
    public static async Task<GraphAuthorization> AcquireGraphCertificateTokenAsync(
        string clientId,
        string tenantId,
        X509Certificate2 certificate,
        IEnumerable<string>? scopes = null,
        System.Threading.CancellationToken cancellationToken = default) {
        if (certificate == null) throw new ArgumentNullException(nameof(certificate));
        using var client = new GraphAuthenticationClient(new GraphCredential {
            ClientId = clientId, DirectoryId = tenantId, Certificate = certificate
        }, scopes: scopes);
        return await client.GetAuthorizationAsync(cancellationToken).ConfigureAwait(false);
    }

    private const string ExchangeOnlineResource = "https://outlook.office365.com";
    private const string AppSignInFailure = "Microsoft 365 app sign-in failed.";
    private static readonly GraphTokenMemoryCache AppOnlyMailTokens = new();

    /// <summary>Replaces the HTTP connection to Microsoft Entra for app-only mail tokens in tests.</summary>
    internal static Func<Func<HttpRequestMessage>, CancellationToken, Task<HttpResponseMessage>>? AppOnlyMailTokenTransport { get; set; }

    /// <summary>
    /// Signs an app registration in to Exchange Online for SMTP, IMAP or POP3, without a user. The token is kept in memory
    /// only and is renewed five minutes before it expires.
    /// </summary>
    /// <param name="mailbox">Mailbox to open or send from. The app needs access to it in Exchange Online.</param>
    /// <param name="credential">Client ID, tenant ID, and a client secret or certificate.</param>
    /// <param name="cancellationToken">Cancels signing in.</param>
    /// <returns>The mailbox name and access token to use with OAuth2 (XOAUTH2).</returns>
    /// <exception cref="InvalidOperationException">Sign-in failed. The message holds no secret and no text from the provider.</exception>
    public static async Task<OAuthCredential> AcquireO365AppOnlyTokenAsync(string mailbox, GraphCredential credential, CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(mailbox)) throw new ArgumentException("A mailbox is required.", nameof(mailbox));
        if (credential == null) throw new ArgumentNullException(nameof(credential));
        if (credential.UseManagedIdentity) {
            throw new InvalidOperationException("A managed identity works with Microsoft Graph only. For SMTP, IMAP and POP3, use an app registration with a client secret or certificate.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        string key = MicrosoftGraphUtils.BuildGraphTokenCacheKey(credential, credential.DirectoryId, ExchangeOnlineResource);
        GraphAuthorization authorization = await AppOnlyMailTokens.GetAsync(key, TimeSpan.FromMinutes(5), async token => {
            using GraphAuthenticationClient client = CreateAppOnlyMailClient(credential);
            return await client.GetAuthorizationAsync(token).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return new OAuthCredential {
            UserName = mailbox.Trim(),
            AccessToken = authorization.AccessToken,
            ExpiresOn = authorization.ExpiresOn,
            ClientId = credential.ClientId
        };
    }

    private static GraphAuthenticationClient CreateAppOnlyMailClient(GraphCredential credential) {
        try {
            return new GraphAuthenticationClient(credential, send: AppOnlyMailTokenTransport, scopes: new[] { ExchangeOnlineResource + "/.default" }) {
                DescribeFailure = exception => exception is MsalServiceException rejected
                    ? GraphAuthenticationError.Describe(rejected.ResponseBody, AppSignInFailure)
                    : AppSignInFailure + " The Microsoft sign-in service did not give a usable answer."
            };
        } catch (GraphAuthenticationClient.CertificateNotSupportedException exception) {
            throw new InvalidOperationException($"{AppSignInFailure} {exception.Message}");
        } catch (InvalidOperationException) {
            throw new InvalidOperationException(AppSignInFailure +
                " Give a client secret, or a certificate file that can be read with this password and holds the private key.");
        }
    }
}
