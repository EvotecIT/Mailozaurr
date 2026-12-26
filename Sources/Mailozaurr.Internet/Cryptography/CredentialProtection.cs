using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Mailozaurr;

/// <summary>
/// Provides access to credential protection services and legacy compatibility helpers.
/// </summary>
public static class CredentialProtection {
    private static readonly object SyncRoot = new();
    private static ICredentialProtector? instance;

    /// <summary>
    /// Gets the default credential protector for the current platform.
    /// </summary>
    public static ICredentialProtector Default {
        get {
            if (instance != null) {
                return instance;
            }

            lock (SyncRoot) {
                instance ??= CreateDefaultProtector();
            }

            return instance;
        }
    }

    /// <summary>
    /// Allows tests to replace the default protector.
    /// </summary>
    /// <param name="protector">Protector instance used for subsequent operations.</param>
    internal static void SetDefault(ICredentialProtector protector) {
        if (protector == null) {
            throw new ArgumentNullException(nameof(protector));
        }

        lock (SyncRoot) {
            instance = protector;
        }
    }

    /// <summary>
    /// Resets the cached protector so the next access recreates it.
    /// </summary>
    internal static void Reset() {
        lock (SyncRoot) {
            instance = null;
        }
    }

    /// <summary>
    /// Attempts to decrypt <paramref name="protectedData"/> and gracefully falls back to
    /// plain Base64 decoding for legacy records created prior to introducing
    /// <see cref="ICredentialProtector"/> on non-Windows platforms.
    /// </summary>
    /// <param name="protectedData">Base64 encoded protected payload.</param>
    /// <returns>The decrypted secret, or an empty string when <paramref name="protectedData"/> is empty.</returns>
    internal static string UnprotectWithFallback(string? protectedData) => UnprotectWithFallback(Default, protectedData);

    internal static string UnprotectWithFallback(ICredentialProtector protector, string? protectedData) {
        string text = UnprotectText(protector, protectedData);
        // Copied from a queued SMTP message into another field, it would be sent where that field leads.
        return PendingSmtpSecret.IsBoundText(text)
            ? throw new CredentialProtectionException("The protected value is the password of a queued SMTP message and can't be used for anything else.")
            : text;
    }

    /// <summary>Like <see cref="UnprotectWithFallback(ICredentialProtector, string?)"/>, but also returns the bound password of a queued SMTP message.</summary>
    internal static string UnprotectText(ICredentialProtector protector, string? protectedData) {
        if (protector == null) {
            throw new ArgumentNullException(nameof(protector));
        }

        if (string.IsNullOrEmpty(protectedData)) {
            return string.Empty;
        }

        var isAuthenticatedPayload = IsAuthenticatedPayload(protectedData!);
        try {
            return protector.Unprotect(protectedData!);
        } catch (FormatException) {
            // Fall back to legacy behaviour below.
        } catch (CryptographicException) when (!isAuthenticatedPayload) {
            // Fall back to legacy behaviour below.
        } catch (ArgumentException) when (!isAuthenticatedPayload) {
            // Fall back to legacy behaviour below.
        }

        try {
            var raw = Convert.FromBase64String(protectedData);
            return Encoding.UTF8.GetString(raw);
        } catch (Exception ex) when (ex is FormatException or ArgumentException) {
            throw new CredentialProtectionException("Protected credential data could not be decoded.", ex);
        }
    }

    private static bool IsAuthenticatedPayload(string protectedData) {
        try {
            var payload = Convert.FromBase64String(protectedData);
            return payload.Length >= 4
                && payload[0] == (byte)'M'
                && payload[1] == (byte)'Z'
                && payload[2] == (byte)'C'
                && payload[3] == 2;
        } catch (FormatException) {
            return false;
        }
    }

    private static ICredentialProtector CreateDefaultProtector() {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            return new WindowsCredentialProtector();
        }

        return new AesCredentialProtector();
    }
}
