using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Net.Smtp;
using MailKit.Security;
using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace Mailozaurr;

/// <summary>
/// Protocol authentication mode used by IMAP/POP3/SMTP connectors.
/// </summary>
public enum ProtocolAuthMode {
    /// <summary>Username/password authentication.</summary>
    Basic = 0,

    /// <summary>OAuth2 (XOAUTH2) token authentication.</summary>
    OAuth2 = 1
}

/// <summary>
/// Shared protocol authentication helpers for IMAP/POP3/SMTP clients.
/// </summary>
public static class ProtocolAuth {
    /// <summary>
    /// Parses protocol auth mode text.
    /// </summary>
    public static ProtocolAuthMode ParseMode(string? raw, ProtocolAuthMode fallback = ProtocolAuthMode.Basic) {
        var value = (raw ?? string.Empty).Trim();
        if (value.Length == 0) {
            return fallback;
        }
        if (value.Equals("basic", StringComparison.OrdinalIgnoreCase)) {
            return ProtocolAuthMode.Basic;
        }
        if (value.Equals("oauth2", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("xoauth2", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("oauth", StringComparison.OrdinalIgnoreCase)) {
            return ProtocolAuthMode.OAuth2;
        }

        return fallback;
    }

    /// <summary>
    /// Authenticates an IMAP client using selected auth mode.
    /// </summary>
    public static Task AuthenticateImapAsync(
        ImapClient client,
        string userName,
        string secret,
        ProtocolAuthMode mode,
        CancellationToken cancellationToken = default) {
        if (client == null) {
            throw new ArgumentNullException(nameof(client));
        }
        if (string.IsNullOrWhiteSpace(userName)) {
            throw new InvalidOperationException("IMAP username is required.");
        }
        if (string.IsNullOrWhiteSpace(secret)) {
            throw new InvalidOperationException("IMAP secret/token is required.");
        }

        var normalizedUser = userName.Trim();
        if (mode == ProtocolAuthMode.OAuth2) {
            return AuthenticateOAuth2Async(client, "IMAP", normalizedUser, secret, cancellationToken);
        }

        return client.AuthenticateAsync(new NetworkCredential(normalizedUser, secret), cancellationToken);
    }

    /// <summary>
    /// Authenticates an SMTP client using selected auth mode.
    /// </summary>
    public static Task AuthenticateSmtpAsync(
        SmtpClient client,
        string userName,
        string secret,
        ProtocolAuthMode mode,
        CancellationToken cancellationToken = default) {
        if (client == null) {
            throw new ArgumentNullException(nameof(client));
        }
        if (string.IsNullOrWhiteSpace(userName)) {
            throw new InvalidOperationException("SMTP username is required.");
        }
        if (string.IsNullOrWhiteSpace(secret)) {
            throw new InvalidOperationException("SMTP secret/token is required.");
        }

        var normalizedUser = userName.Trim();
        if (mode == ProtocolAuthMode.OAuth2) {
            return AuthenticateOAuth2Async(client, "SMTP", normalizedUser, secret, cancellationToken);
        }

        return client.AuthenticateAsync(normalizedUser, secret, cancellationToken);
    }

    /// <summary>
    /// Authenticates a POP3 client using selected auth mode.
    /// </summary>
    public static Task AuthenticatePop3Async(
        Pop3Client client,
        string userName,
        string secret,
        ProtocolAuthMode mode,
        CancellationToken cancellationToken = default) {
        if (client == null) {
            throw new ArgumentNullException(nameof(client));
        }
        if (string.IsNullOrWhiteSpace(userName)) {
            throw new InvalidOperationException("POP3 username is required.");
        }
        if (string.IsNullOrWhiteSpace(secret)) {
            throw new InvalidOperationException("POP3 secret/token is required.");
        }

        var normalizedUser = userName.Trim();
        if (mode == ProtocolAuthMode.OAuth2) {
            return AuthenticateOAuth2Async(client, "POP3", normalizedUser, secret, cancellationToken);
        }

        return client.AuthenticateAsync(normalizedUser, secret, cancellationToken);
    }

    internal static async Task AuthenticateOAuth2Async(MailService client, string protocol, string userName, string token, CancellationToken cancellationToken) {
        SaslMechanismOAuth2 mechanism = CreateOAuth2Mechanism(client, protocol, userName, token);
        try {
            await client.AuthenticateAsync(mechanism, cancellationToken).ConfigureAwait(false);
        } catch (AuthenticationException exception) {
            throw ExplainOAuth2Rejection(exception, protocol, token);
        }
    }

    internal static void AuthenticateOAuth2(MailService client, string protocol, string userName, string token) {
        SaslMechanismOAuth2 mechanism = CreateOAuth2Mechanism(client, protocol, userName, token);
        try {
            client.Authenticate(mechanism);
        } catch (AuthenticationException exception) {
            throw ExplainOAuth2Rejection(exception, protocol, token);
        }
    }

    // Whoever reads the token can use the mailbox until it expires, so it never travels in clear text.
    private static SaslMechanismOAuth2 CreateOAuth2Mechanism(MailService client, string protocol, string userName, string token) {
        if (!client.IsSecure) {
            throw new InvalidOperationException($"The {protocol} connection is not encrypted, so the access token was not sent. Connect with SSL/TLS or STARTTLS.");
        }
        return new SaslMechanismOAuth2(userName, token.Trim());
    }

    private static AuthenticationException ExplainOAuth2Rejection(AuthenticationException exception, string protocol, string token) {
        // Microsoft issues JSON web tokens; the advice would be wrong for other providers.
        if (!token.TrimStart().StartsWith("eyJ", StringComparison.Ordinal)) return exception;
        string permission = protocol == "SMTP" ? "SMTP.SendAsApp" : $"{(protocol == "IMAP" ? "IMAP" : "POP")}.AccessAsApp";
        string mailbox = protocol == "SMTP" ? " Authenticated SMTP must also be allowed for the mailbox." : string.Empty;
        return new AuthenticationException($"{exception.Message.TrimEnd()} If this is an app signing in to Microsoft 365, check that it has the {permission} permission with admin consent, " +
            $"that its service principal is registered in Exchange Online with the object ID from Enterprise applications, and that it has access to this mailbox.{mailbox}", exception);
    }
}
