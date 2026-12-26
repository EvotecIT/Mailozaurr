using System.Globalization;
using System.Security.Cryptography;

namespace Mailozaurr;

/// <summary>Protects the passwords of a queued SMTP message together with the settings that decide where and how they are sent.</summary>
/// <remarks>
/// Whoever can edit the queue could otherwise change the server next to a protected password and receive it. The
/// settings are part of the protected text, so they can't be removed or replaced without the protector. Outside of it
/// is only a prefix that no Base64 text has: versions that don't know the settings fail to read the password instead
/// of using it. Whoever can use the protector, such as a program of the same user, can still read the password.
/// </remarks>
internal static class PendingSmtpSecret {
    /// <summary>Purpose of the password for the SMTP server.</summary>
    internal const string Server = "server";

    /// <summary>Purpose of the password for the proxy.</summary>
    internal const string Proxy = "proxy";

    private const string Prefix = "bound:";
    private const string Marker = "Mailozaurr-bound-1:";

    // Everything in ProviderData that a sender uses to connect. A setting that was missing has to stay missing.
    private static readonly string[] Settings = {
        "SecureSocketOptions", "UseSsl", "SkipCertificateValidation", "CheckCertificateRevocation",
        "ProxyType", "ProxyHost", "ProxyPort", "ProxyUserName"
    };

    /// <summary>Protects a password for the settings the record has now. Set them first.</summary>
    internal static string Protect(PendingMessageRecord record, string purpose, string secret, ICredentialProtector protector) =>
        Prefix + protector.Protect($"{Marker}{Describe(record, purpose)}:{secret}");

    /// <summary>Returns a password. One from an earlier version has no settings to compare.</summary>
    /// <exception cref="PendingMessageRefusedException">The record has other settings than the password was stored for.</exception>
    internal static string Unprotect(PendingMessageRecord record, string purpose, string? value, ICredentialProtector protector) {
        string text = CredentialProtection.UnprotectText(protector, IsBound(value) ? value!.Substring(Prefix.Length) : value);
        // Decided by the protected text. The prefix can be edited.
        if (!IsBoundText(text)) return text;
        string expected = $"{Marker}{Describe(record, purpose)}:";
        if (text.StartsWith(expected, StringComparison.Ordinal)) return text.Substring(expected.Length);
        throw new PendingMessageRefusedException(
            $"The message was not sent, because the settings in its record were changed after its {purpose} password was stored. " +
            "Restore the original server, port, user name, TLS, certificate and proxy settings, or queue the message again.");
    }

    /// <summary>Whether a stored value names its settings. Without the prefix it comes from an earlier version or was edited.</summary>
    internal static bool IsBound(string? value) => value != null && value.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Whether an unprotected text is one of these passwords, which must not be used anywhere else.</summary>
    internal static bool IsBoundText(string text) => text.StartsWith(Marker, StringComparison.Ordinal);

    /// <summary>Whether a record has a password that a change of its settings would send elsewhere.</summary>
    internal static bool HasUnboundPassword(PendingMessageRecord record) =>
        record.Provider == EmailProvider.None &&
        (!string.IsNullOrEmpty(record.UserName) && !string.IsNullOrEmpty(record.Password) && !IsBound(record.Password) ||
            record.ProviderData.TryGetValue(MailProxyOptions.PasswordKey, out var proxy) && !string.IsNullOrEmpty(proxy) && !IsBound(proxy));

    private static string Describe(PendingMessageRecord record, string purpose) {
        var text = new StringBuilder();
        void Add(string? value) => text.Append(value == null ? "-" : value.Length.ToString(CultureInfo.InvariantCulture) + ":" + value).Append(';');
        Add(purpose);
        Add(record.Server);
        Add(record.Port?.ToString(CultureInfo.InvariantCulture));
        Add(record.UserName);
        foreach (string setting in Settings) Add(record.ProviderData.TryGetValue(setting, out var value) ? value : null);
        using var hash = SHA256.Create();
        return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
