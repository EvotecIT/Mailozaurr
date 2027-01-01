using MailKit.Security;

namespace Mailozaurr;

internal static class SmtpSecurityModeExtensions {
    internal static SecureSocketOptions ToMailKit(this SmtpSecurityMode securityMode) {
        return securityMode switch {
            SmtpSecurityMode.Auto => SecureSocketOptions.Auto,
            SmtpSecurityMode.None => SecureSocketOptions.None,
            SmtpSecurityMode.SslOnConnect => SecureSocketOptions.SslOnConnect,
            SmtpSecurityMode.StartTls => SecureSocketOptions.StartTls,
            SmtpSecurityMode.StartTlsWhenAvailable => SecureSocketOptions.StartTlsWhenAvailable,
            _ => throw new ArgumentOutOfRangeException(nameof(securityMode), securityMode, "Unsupported SMTP security mode.")
        };
    }

    internal static SmtpSecurityMode ToSmtpSecurityMode(this SecureSocketOptions secureSocketOptions) {
        return secureSocketOptions switch {
            SecureSocketOptions.Auto => SmtpSecurityMode.Auto,
            SecureSocketOptions.None => SmtpSecurityMode.None,
            SecureSocketOptions.SslOnConnect => SmtpSecurityMode.SslOnConnect,
            SecureSocketOptions.StartTls => SmtpSecurityMode.StartTls,
            SecureSocketOptions.StartTlsWhenAvailable => SmtpSecurityMode.StartTlsWhenAvailable,
            _ => throw new ArgumentOutOfRangeException(nameof(secureSocketOptions), secureSocketOptions, "Unsupported MailKit secure socket option.")
        };
    }

    /// <summary>Makes encryption mandatory when the caller asks for it, whatever the other option says.</summary>
    internal static SecureSocketOptions ResolveEffective(this SecureSocketOptions secureSocketOptions, bool useSsl, int port = 0) => secureSocketOptions switch {
        _ when !useSsl => secureSocketOptions,
        SecureSocketOptions.SslOnConnect => SecureSocketOptions.SslOnConnect,
        // This port starts with TLS, as MailKit's Auto also knows.
        SecureSocketOptions.Auto when port == 465 => SecureSocketOptions.SslOnConnect,
        _ => SecureSocketOptions.StartTls
    };
}
