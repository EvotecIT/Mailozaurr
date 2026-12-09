namespace Mailozaurr;

/// <summary>
/// Global options for Mailozaurr behavior.
/// </summary>
public static class MailozaurrOptions {
    static MailozaurrOptions() {
        // Internal default for PowerShell and other hosts that rebuild or do not execute psm1 init.
        // Can be overridden at runtime by assigning DefaultGraphPolicy.
        DefaultGraphPolicy = GraphSendPolicy.Default;
    }
    /// <summary>
    /// Default policy applied to all Graph send operations when an instance policy is not supplied.
    /// Leave <c>null</c> to preserve legacy behavior (no policy applied by default).
    /// </summary>
    public static GraphSendPolicy? DefaultGraphPolicy { get; set; }

    /// <summary>
    /// Optional global factory used to construct an SMTP sender for fallback scenarios.
    /// When the active <see cref="GraphSendPolicy"/> allows fallback, the factory returns a connected SMTP sender
    /// that Graph disposes after the attempt. Send-EmailMessage invokes this delegate on the PowerShell pipeline thread.
    /// </summary>
    public static Func<Graph, Smtp?>? SmtpFallbackFactory { get; set; }
}
