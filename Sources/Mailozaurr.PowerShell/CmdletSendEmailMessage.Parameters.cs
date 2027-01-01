using Mailozaurr;
using System;
using System.IO;
using System.Management.Automation;
using System.Security.Cryptography.X509Certificates;

namespace Mailozaurr.PowerShell;

public sealed partial class CmdletSendEmailMessage : PSCmdlet {
    /// <summary>
    /// <para>Specifies SMTP servers in preference order. Entries may be bare hosts or SMTP URIs with their own port and security mode. A URI automatically enables the delivery session, including for one server. Without it, SMTP uses the server in the $PSEmailServer variable. Alias: SmtpServer, ComputerName.</para>
    /// </summary>
    [Parameter(Mandatory = false, Position = 3, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, Position = 3, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, Position = 3, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, Position = 3, ParameterSetName = "DefaultCredentials")]
    [Alias("SmtpServer", "ComputerName")]
    [ValidateNotNullOrEmpty]
    public string[]? Server { get; set; }

    /// <summary>
    /// <para>Selects SMTP server ordering. Explicitly binding this parameter enables the delivery session, including for one server.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    public SmtpServerStrategy Strategy { get; set; } = SmtpServerStrategy.Failover;

    /// <summary>
    /// <para>Minutes to keep a failing SMTP endpoint circuit open. Explicitly binding this parameter enables the delivery session, including for one server.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [ValidateRange(0, int.MaxValue)]
    public int CircuitBreakMinutes { get; set; } = 2;

    /// <summary>
    /// <para>Optional caller-owned session preserving rotation and circuit state across invocations. The cmdlet never disposes a supplied session. Protocol logging uses connections owned by the invocation and closes them after sending; rotation and circuit state remain in the session.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    public SmtpDeliverySession? DeliverySession { get; set; }

    /// <summary>
    /// <para>Specifies the port to use on the SMTP server. The default is 587, or 25 when the server comes from $PSEmailServer. Send-MailMessage always used 25, so add -Port 25 for a relay on that port.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    public int Port { get; set; } = 587;

    /// <summary>
    /// <para>Specifies the sender's email address. Can be a string or a hashtable with Name and Email keys. Required unless -Content is a complete message with a From address.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, ParameterSetName = "EmailProviders")]
    [ValidateNotNullOrEmpty]
    public object? From { get; set; }

    /// <summary>
    /// <para>Specifies the reply-to address for the email. SMTP and Gmail accept several. If not set, defaults to the From address.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, ParameterSetName = "EmailProviders")]
    public string[]? ReplyTo { get; set; }

    /// <summary>
    /// <para>Specifies the email addresses to which a carbon copy (CC) of the email message is sent.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, ParameterSetName = "EmailProviders")]
    public object[]? Cc { get; set; }

    /// <summary>
    /// <para>Specifies the email addresses that receive a blind carbon copy (BCC) of the email message.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, ParameterSetName = "EmailProviders")]
    public object[]? Bcc { get; set; }

    /// <summary>
    /// <para>Specifies the recipient email addresses. Accepts a single address or an array of addresses.</para>
    /// </summary>
    [Parameter(Mandatory = false, Position = 0, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, Position = 0, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, Position = 0, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, Position = 0, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, Position = 0, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, Position = 0, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, Position = 0, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, Position = 0, ParameterSetName = "EmailProviders")]
    public object[]? To { get; set; }

    /// <summary>
    /// <para>Specifies the subject of the email message.</para>
    /// </summary>
    [Parameter(Mandatory = false, Position = 1, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, Position = 1, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, Position = 1, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, Position = 1, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, Position = 1, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, Position = 1, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, Position = 1, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, Position = 1, ParameterSetName = "EmailProviders")]
    [Alias("sub")]
    public string? Subject { get; set; }

    /// <summary>
    /// <para>Specifies the priority of the email message. Acceptable values are Normal, High, and Low.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, ParameterSetName = "EmailProviders")]
    [NetMailEnum]
    [Alias("Importance")]
    public MessagePriority Priority { get; set; } = MessagePriority.Normal;

    /// <summary>
    /// <para>Accepts the encodings of Send-MailMessage, as a name or a System.Text.Encoding object, so that existing scripts keep working. The value is not used: a message is always sent in ASCII or UTF-8, so no characters are lost.</para>
    /// <para>Acceptable values: ASCII, BigEndianUnicode, Default, Unicode, UTF32, UTF7, UTF8.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Alias("BE")]
    [MailEncoding]
    [ArgumentCompleter(typeof(MailEncodingAttribute))]
    public string? Encoding { get; set; } = "Default";

    /// <summary>
    /// <para>Specifies the delivery notification options for the email message. Multiple options can be chosen.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [NetMailEnum]
    [Alias("DNO")]
    public Mailozaurr.DeliveryNotification[]? DeliveryNotificationOption { get; set; }

    /// <summary>
    /// <para>Specifies the delivery status notification type. Options are Full, HeadersOnly, Unspecified.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public MailKit.DeliveryStatusNotificationType? DeliveryStatusNotificationType { get; set; }

    /// <summary>
    /// <para>Specifies a user account or API key/token for authentication. Used for SMTP, SendGrid, and Graph API.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = true, ParameterSetName = "Graph")]
    [Parameter(Mandatory = true, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = true, ParameterSetName = "EmailProviders")]
    [Parameter(Mandatory = true, ParameterSetName = "oAuth")]
    [ValidateNotNull]
    [Credential]
    public PSCredential? Credential { get; set; }

    /// <summary>
    /// <para>Specifies the username for SMTP authentication. Used with Password.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    public string? Username { get; set; }

    /// <summary>
    /// <para>Specifies the password for SMTP authentication. Used with Username. Can be clear text or secure string.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    public string? Password { get; set; }
    /// <summary>
    /// <para>Specifies the SASL mechanism for authentication. Defaults to Auto, which negotiates a mechanism advertised by the server.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    public AuthenticationMechanism AuthenticationMechanism { get; set; } = AuthenticationMechanism.Auto;
    /// <summary>
    /// <para>Specifies the secure socket options for SMTP connection. Options: None, Auto, StartTls, StartTlsWhenAvailable, SslOnConnect. Default is Auto.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public MailKit.Security.SecureSocketOptions SecureSocketOptions { get; set; } = MailKit.Security.SecureSocketOptions.Auto;

    /// <summary>
    /// <para>Makes encryption mandatory for the SMTP connection. StartTls and SslOnConnect in
    /// SecureSocketOptions are used as given. With any other value, port 465 uses SslOnConnect
    /// and every other port StartTls. Nothing is sent when the server doesn't offer encryption.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public SwitchParameter UseSsl { get; set; }

    /// <summary>
    /// <para>Skips certificate revocation check during SMTP connection.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public SwitchParameter SkipCertificateRevocation { get; set; }

    /// <summary>
    /// <para>Skips certificate validation. Useful for self-signed certificates or IP-based SMTP servers.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Alias("SkipCertificateValidatation")]
    public SwitchParameter SkipCertificateValidation { get; set; }

    /// <summary>
    /// <para>Specifies the HTML body of the email message. Use for rich content emails. Alias: HtmlBody.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, ParameterSetName = "EmailProviders")]
    [Alias("HtmlBody")]
    public string[]? HTML { get; set; }

    /// <summary>
    /// <para>Specifies the body of the message. It is HTML, as with -HTML, unless -BodyAsHtml:$false is given. Send-MailMessage sent it as plain text unless -BodyAsHtml was given; use -Text for that.</para>
    /// </summary>
    [Parameter(Mandatory = false, Position = 2, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, Position = 2, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, Position = 2, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, Position = 2, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, Position = 2, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, Position = 2, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, Position = 2, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, Position = 2, ParameterSetName = "EmailProviders")]
    public string[]? Body { get; set; }

    /// <summary>
    /// <para>Tells whether -Body is HTML. This is the default, so the switch exists for scripts written for Send-MailMessage. -BodyAsHtml:$false sends -Body as plain text.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, ParameterSetName = "EmailProviders")]
    [Alias("BAH")]
    public SwitchParameter BodyAsHtml { get; set; }

    /// <summary>
    /// <para>Specifies the plain text body of the email message. Alias: TextBody.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, ParameterSetName = "EmailProviders")]
    [Alias("TextBody")]
    public string[]? Text { get; set; }

    /// <summary>
    /// <para>Specifies file paths to attach to the email message. Files piped together with a body, such as Get-ChildItem *.csv | Send-EmailMessage -Text ..., are attached to one message. Alias: Attachments, PsPath.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, ParameterSetName = "EmailProviders")]
    [Alias("Attachments", "PsPath")]
    public object[]? Attachment { get; set; }

    /// <summary>
    /// <para>Specifies inline attachments for the email message.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, ParameterSetName = "EmailProviders")]
    [Alias("InlineAttachments")]
    public object[]? InlineAttachment { get; set; }

    /// <summary>
    /// Custom message headers to include with the email.
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, ParameterSetName = "EmailProviders")]
    public Hashtable? Headers { get; set; }

    /// <summary>
    /// <para>Specifies the maximum time (in milliseconds) to wait for the SMTP operation to complete. Default is 12000.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public int Timeout { get; set; } = 12000;

    /// <summary>
    /// <para>Specifies the maximum number of retries. The default is 0 for SMTP and other direct providers. With -Graph, omitting RetryCount uses MailozaurrOptions.DefaultGraphPolicy (four eligible retries by default), and RetryCount 0 disables those retries. With -MgGraphRequest, the Microsoft Graph PowerShell SDK controls HTTP retries and Mailozaurr reports DeliveryUnknown when the final send fails without confirmation. For SMTP delivery sessions the total attempt budget is the greater of the server count and RetryCount + 1, capped at Int32.MaxValue. Failover visits eligible servers before revisiting them, and permanent or uncertain delivery failures may stop earlier.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public int RetryCount { get; set; } = 0;

    /// <summary>
    /// <para>Delay in milliseconds between retry attempts.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public int RetryDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// <para>Multiplicative backoff applied to the retry delay. Value of 1 disables backoff.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public double RetryDelayBackoff { get; set; } = 1.0;

    /// <summary>
    /// <para>Maximum delay in milliseconds between retries. 0 disables capping. Applies to all providers.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public int MaxDelayMilliseconds { get; set; } = 0;

    /// <summary>
    /// <para>Jitter window in milliseconds added to each retry delay. 0 disables jitter. Applies to all providers.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public int JitterMilliseconds { get; set; } = 0;

    /// <summary>
    /// <para>Allows retrying a wider range of failures. With -Graph, final sends stop on uncertain delivery. With -MgGraphRequest, the Microsoft Graph PowerShell SDK controls HTTP retries and Mailozaurr reports DeliveryUnknown when the final send fails without confirmation. SMTP delivery sessions stop on permanent rejection or uncertain delivery.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public SwitchParameter RetryAlways { get; set; }

    /// <summary>
    /// <para>Specifies the AWS region when using the SES provider.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "EmailProviders")]
    public string? Region { get; set; }

    /// <summary>
    /// <para>Specifies the Gmail account when using the Gmail provider.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "EmailProviders")]
    public string? GmailAccount { get; set; }

    /// <summary>
    /// <para>Enables reuse of SMTP connections via a connection pool.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public SwitchParameter UseConnectionPool { get; set; }

    /// <summary>
    /// <para>Maximum number of connections to keep in the pool.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    [ValidateRange(1, int.MaxValue)]
    public int ConnectionPoolSize { get; set; } = 2;

    /// <summary>
    /// <para>Overrides Graph concurrency for this invocation. When set, caps parallel Graph HTTP requests.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    public int GraphMaxConcurrency { get; set; } = 0;

    /// <summary>
    /// <para>Enables SMTP fallback with -Graph after authentication succeeds. Eligible failures include definite rejection, a connection failure before submission, and draft creation or attachment upload failures. If delivery is unknown, the result sets DeliveryUnknown. Configure [Mailozaurr.MailozaurrOptions]::SmtpFallbackFactory to return one connected Smtp instance. Send-EmailMessage invokes a scriptblock factory on its PowerShell runspace.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    public SwitchParameter EnableSmtpFallback { get; set; }


    /// <summary>
    /// <para>Specifies chunk size in bytes used for Graph attachment uploads. Default is 4MB.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    [ValidateRange(1, Mailozaurr.Graph.MaxChunkSize)]
    public int ChunkSize { get; set; } = Mailozaurr.Graph.MaxChunkSize;

    /// <summary>
    /// <para>Enables sending email via OAuth2 authentication for SMTP.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Alias("oAuth")]
    public SwitchParameter OAuth2 { get; set; }

    /// <summary>
    /// <para>Requests a read receipt for the email message (Graph API only).</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    public SwitchParameter RequestReadReceipt { get; set; }

    /// <summary>
    /// <para>Requests a delivery receipt for the email message (Graph API only).</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    public SwitchParameter RequestDeliveryReceipt { get; set; }

    /// <summary>
    /// <para>Enables sending email via Microsoft Graph API.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    public SwitchParameter Graph { get; set; }

    /// <summary>
    /// <para>Enables sending email via Microsoft Graph API using Invoke-MgGraphRequest (requires Connect-MgGraph authentication).</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    public SwitchParameter MgGraphRequest { get; set; }

    /// <summary>
    /// <para>Indicates that the provided password is a SecureString.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    public SwitchParameter AsSecureString { get; set; }

    /// <summary>
    /// <para>Enables sending email via SendGrid API.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    public SwitchParameter SendGrid { get; set; }

    /// <summary>
    /// <para>Sends each recipient in the To field as a separate email (SendGrid only). BCC/CC are ignored in this mode.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    public SwitchParameter SeparateTo { get; set; }

    /// <summary>
    /// <para>Prevents saving the email to Sent Items (Graph API only).</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    public SwitchParameter DoNotSaveToSentItems { get; set; }

    /// <summary>
    /// <para>Suppresses output of the summary object.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ParameterSetName = "SendGrid")]
    public SwitchParameter Suppress { get; set; }

    /// <summary>
    /// <para>Specifies the path to save the communication log with the server.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public string? LogPath { get; set; }

    /// <summary>
    /// <para>Specifies the path used to persist sent message metadata (opt-in).</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public string? SentLogPath { get; set; }

    /// <summary>
    /// <para>Enables logging of communication with the server to the console.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public SwitchParameter LogConsole { get; set; }

    /// <summary>
    /// <para>Enables logging of communication with the server to an object as a message property.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public SwitchParameter LogObject { get; set; }

    /// <summary>
    /// <para>Enables timestamps in the log output.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public SwitchParameter LogTimestamps { get; set; }

    /// <summary>
    /// <para>Includes secrets in the log output.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public SwitchParameter LogSecrets { get; set; }

    /// <summary>
    /// <para>Specifies the format for timestamps in the log file.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public string? LogTimeStampsFormat { get; set; }

    /// <summary>
    /// <para>Sets the log prefix for the server.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public string? LogServerPrefix { get; set; }

    /// <summary>
    /// <para>Sets the log prefix for the client.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public string? LogClientPrefix { get; set; }

    /// <summary>
    /// <para>Overwrites the existing log file when using <c>-LogPath</c>.</para>
    /// </summary>
    [Parameter(Mandatory = false)]
    public SwitchParameter LogOverwrite { get; set; }

    /// <summary>
    /// <para>Saves the email message to a file for troubleshooting purposes. For SMTP delivery sessions, a save failure after accepted delivery is reported in PostSendErrors without changing delivery success.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public string? MimeMessagePath { get; set; }

    /// <summary>
    /// <para>Specifies the local domain name for the SMTP client.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public string? LocalDomain { get; set; }

    /// <summary>
    /// <para>Enables the use of default credentials for SMTP authentication.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    public bool UseDefaultCredentials { get; set; }

    /// <summary>
    /// <para>Specifies whether to sign or encrypt the email message. Requires certificate parameters.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public EmailActionEncryption SignOrEncrypt { get; set; } = EmailActionEncryption.None;

    /// <summary>
    /// <para>Specifies the path to the certificate used for signing or encrypting the email.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public string? CertificatePath { get; set; }

    /// <summary>
    /// <para>Specifies the password for the certificate used in signing or encrypting the email.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public string? CertificatePassword { get; set; }

    /// <summary>
    /// <para>Indicates that the certificate password is provided as a SecureString.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public bool CertificatePasswordAsSecureString { get; set; }

    /// <summary>
    /// <para>Specifies the thumbprint of the certificate used for signing or encrypting the email.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public string? CertificateThumbprint { get; set; }

    /// <summary>
    /// <para>Provides a certificate object used for S/MIME operations.</para>
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public X509Certificate2? Certificate { get; set; }

    /// <summary>
    /// Path to the recipient's public key used for PGP operations.
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public string? PublicKeyPath { get; set; }

    /// <summary>
    /// Path to the sender's private key used for PGP signing.
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public string? PrivateKeyPath { get; set; }

    /// <summary>
    /// Password for the private key when required.
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public string? PrivateKeyPassword { get; set; }

    /// <summary>
    /// Indicates that <see cref="PrivateKeyPassword"/> is provided as a secure string.
    /// </summary>
    [Parameter(Mandatory = false, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ParameterSetName = "Compatibility")]
    public bool PrivateKeyPasswordAsSecureString { get; set; }

    /// <summary>
    /// <para>Specifies the email provider to use (e.g., SendGrid, Mailgun, etc.).</para>
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "EmailProviders")]
    public EmailProvider EmailProvider { get; set; }
}
