---
external help file: Mailozaurr-help.xml
Module Name: Mailozaurr
online version: https://github.com/EvotecIT/MailoZaurr
schema: 2.0.0
---
# Send-EmailMessage
## SYNOPSIS
Sends an email message using SMTP, SendGrid, or Microsoft Graph from within PowerShell. Replaces the deprecated Send-MailMessage.

The Send-EmailMessage cmdlet sends an email message using a variety of providers and authentication methods. It supports SMTP (with or without SSL/TLS), SendGrid API, and Microsoft Graph API. The cmdlet allows for rich email composition, including HTML and text bodies, attachments, delivery notifications, and advanced logging. It is designed as a modern, secure, and flexible replacement for Send-MailMessage.

Authentication can be provided via credentials, OAuth2, or provider-specific tokens. The cmdlet supports multiple parameter sets for compatibility with different authentication and provider scenarios.

## SYNTAX
### Compatibility (Default)
```powershell
Send-EmailMessage [[-To] <Object[]>] [[-Subject] <string>] [[-Body] <string[]>] [[-Server] <string[]>] [-Content <Object>] [-DkimDomain <string>] [-DkimSelector <string>] [-DkimPrivateKeyPath <string>] [-DkimPrivateKey <string>] [-DkimHeader <string[]>] [-ListUnsubscribe <string[]>] [-ListUnsubscribeOneClick] [-Proxy <string>] [-ProxyCredential <pscredential>] [-Strategy <SmtpServerStrategy>] [-CircuitBreakMinutes <int>] [-DeliverySession <SmtpDeliverySession>] [-Port <int>] [-From <Object>] [-ReplyTo <string[]>] [-Cc <Object[]>] [-Bcc <Object[]>] [-Priority <MessagePriority>] [-Encoding <string>] [-DeliveryNotificationOption <DeliveryNotification[]>] [-DeliveryStatusNotificationType <DeliveryStatusNotificationType>] [-Credential <pscredential>] [-SecureSocketOptions <SecureSocketOptions>] [-UseSsl] [-SkipCertificateRevocation] [-SkipCertificateValidation] [-HTML <string[]>] [-BodyAsHtml] [-Text <string[]>] [-Attachment <Object[]>] [-InlineAttachment <Object[]>] [-Headers <hashtable>] [-Timeout <int>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-MaxDelayMilliseconds <int>] [-JitterMilliseconds <int>] [-RetryAlways] [-UseConnectionPool] [-ConnectionPoolSize <int>] [-Suppress] [-LogPath <string>] [-SentLogPath <string>] [-LogConsole] [-LogObject] [-LogTimestamps] [-LogSecrets] [-LogTimeStampsFormat <string>] [-LogServerPrefix <string>] [-LogClientPrefix <string>] [-LogOverwrite] [-MimeMessagePath <string>] [-LocalDomain <string>] [-SignOrEncrypt <EmailActionEncryption>] [-CertificatePath <string>] [-CertificatePassword <string>] [-CertificatePasswordAsSecureString <bool>] [-CertificateThumbprint <string>] [-Certificate <X509Certificate2>] [-PublicKeyPath <string>] [-PrivateKeyPath <string>] [-PrivateKeyPassword <string>] [-PrivateKeyPasswordAsSecureString <bool>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

### DefaultCredentials
```powershell
Send-EmailMessage [[-To] <Object[]>] [[-Subject] <string>] [[-Body] <string[]>] [[-Server] <string[]>] [-Content <Object>] [-DkimDomain <string>] [-DkimSelector <string>] [-DkimPrivateKeyPath <string>] [-DkimPrivateKey <string>] [-DkimHeader <string[]>] [-ListUnsubscribe <string[]>] [-ListUnsubscribeOneClick] [-Proxy <string>] [-ProxyCredential <pscredential>] [-Strategy <SmtpServerStrategy>] [-CircuitBreakMinutes <int>] [-DeliverySession <SmtpDeliverySession>] [-Port <int>] [-From <Object>] [-ReplyTo <string[]>] [-Cc <Object[]>] [-Bcc <Object[]>] [-Priority <MessagePriority>] [-Encoding <string>] [-DeliveryNotificationOption <DeliveryNotification[]>] [-DeliveryStatusNotificationType <DeliveryStatusNotificationType>] [-SecureSocketOptions <SecureSocketOptions>] [-UseSsl] [-SkipCertificateRevocation] [-SkipCertificateValidation] [-HTML <string[]>] [-BodyAsHtml] [-Text <string[]>] [-Attachment <Object[]>] [-InlineAttachment <Object[]>] [-Headers <hashtable>] [-Timeout <int>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-MaxDelayMilliseconds <int>] [-JitterMilliseconds <int>] [-RetryAlways] [-UseConnectionPool] [-ConnectionPoolSize <int>] [-Suppress] [-LogPath <string>] [-SentLogPath <string>] [-LogConsole] [-LogObject] [-LogTimestamps] [-LogSecrets] [-LogTimeStampsFormat <string>] [-LogServerPrefix <string>] [-LogClientPrefix <string>] [-LogOverwrite] [-MimeMessagePath <string>] [-LocalDomain <string>] [-UseDefaultCredentials <bool>] [-SignOrEncrypt <EmailActionEncryption>] [-CertificatePath <string>] [-CertificatePassword <string>] [-CertificatePasswordAsSecureString <bool>] [-CertificateThumbprint <string>] [-Certificate <X509Certificate2>] [-PublicKeyPath <string>] [-PrivateKeyPath <string>] [-PrivateKeyPassword <string>] [-PrivateKeyPasswordAsSecureString <bool>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

### SecureString
```powershell
Send-EmailMessage [[-To] <Object[]>] [[-Subject] <string>] [[-Body] <string[]>] [[-Server] <string[]>] [-Content <Object>] [-DkimDomain <string>] [-DkimSelector <string>] [-DkimPrivateKeyPath <string>] [-DkimPrivateKey <string>] [-DkimHeader <string[]>] [-ListUnsubscribe <string[]>] [-ListUnsubscribeOneClick] [-Proxy <string>] [-ProxyCredential <pscredential>] [-Strategy <SmtpServerStrategy>] [-CircuitBreakMinutes <int>] [-DeliverySession <SmtpDeliverySession>] [-Port <int>] [-From <Object>] [-ReplyTo <string[]>] [-Cc <Object[]>] [-Bcc <Object[]>] [-Priority <MessagePriority>] [-Encoding <string>] [-DeliveryNotificationOption <DeliveryNotification[]>] [-DeliveryStatusNotificationType <DeliveryStatusNotificationType>] [-Username <string>] [-Password <string>] [-AuthenticationMechanism <AuthenticationMechanism>] [-SecureSocketOptions <SecureSocketOptions>] [-UseSsl] [-SkipCertificateRevocation] [-SkipCertificateValidation] [-HTML <string[]>] [-BodyAsHtml] [-Text <string[]>] [-Attachment <Object[]>] [-InlineAttachment <Object[]>] [-Headers <hashtable>] [-Timeout <int>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-MaxDelayMilliseconds <int>] [-JitterMilliseconds <int>] [-RetryAlways] [-UseConnectionPool] [-ConnectionPoolSize <int>] [-AsSecureString] [-Suppress] [-LogPath <string>] [-SentLogPath <string>] [-LogConsole] [-LogObject] [-LogTimestamps] [-LogSecrets] [-LogTimeStampsFormat <string>] [-LogServerPrefix <string>] [-LogClientPrefix <string>] [-LogOverwrite] [-MimeMessagePath <string>] [-LocalDomain <string>] [-SignOrEncrypt <EmailActionEncryption>] [-CertificatePath <string>] [-CertificatePassword <string>] [-CertificatePasswordAsSecureString <bool>] [-CertificateThumbprint <string>] [-Certificate <X509Certificate2>] [-PublicKeyPath <string>] [-PrivateKeyPath <string>] [-PrivateKeyPassword <string>] [-PrivateKeyPasswordAsSecureString <bool>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

### oAuth
```powershell
Send-EmailMessage [[-To] <Object[]>] [[-Subject] <string>] [[-Body] <string[]>] [[-Server] <string[]>] -Credential <pscredential> [-Content <Object>] [-DkimDomain <string>] [-DkimSelector <string>] [-DkimPrivateKeyPath <string>] [-DkimPrivateKey <string>] [-DkimHeader <string[]>] [-ListUnsubscribe <string[]>] [-ListUnsubscribeOneClick] [-Proxy <string>] [-ProxyCredential <pscredential>] [-Strategy <SmtpServerStrategy>] [-CircuitBreakMinutes <int>] [-DeliverySession <SmtpDeliverySession>] [-Port <int>] [-From <Object>] [-ReplyTo <string[]>] [-Cc <Object[]>] [-Bcc <Object[]>] [-Priority <MessagePriority>] [-Encoding <string>] [-DeliveryNotificationOption <DeliveryNotification[]>] [-DeliveryStatusNotificationType <DeliveryStatusNotificationType>] [-SecureSocketOptions <SecureSocketOptions>] [-UseSsl] [-SkipCertificateRevocation] [-SkipCertificateValidation] [-HTML <string[]>] [-BodyAsHtml] [-Text <string[]>] [-Attachment <Object[]>] [-InlineAttachment <Object[]>] [-Headers <hashtable>] [-Timeout <int>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-MaxDelayMilliseconds <int>] [-JitterMilliseconds <int>] [-RetryAlways] [-UseConnectionPool] [-ConnectionPoolSize <int>] [-OAuth2] [-Suppress] [-LogPath <string>] [-SentLogPath <string>] [-LogConsole] [-LogObject] [-LogTimestamps] [-LogSecrets] [-LogTimeStampsFormat <string>] [-LogServerPrefix <string>] [-LogClientPrefix <string>] [-LogOverwrite] [-MimeMessagePath <string>] [-LocalDomain <string>] [-SignOrEncrypt <EmailActionEncryption>] [-CertificatePath <string>] [-CertificatePassword <string>] [-CertificatePasswordAsSecureString <bool>] [-CertificateThumbprint <string>] [-Certificate <X509Certificate2>] [-PublicKeyPath <string>] [-PrivateKeyPath <string>] [-PrivateKeyPassword <string>] [-PrivateKeyPasswordAsSecureString <bool>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

### Graph
```powershell
Send-EmailMessage [[-To] <Object[]>] [[-Subject] <string>] [[-Body] <string[]>] -Credential <pscredential> [-Content <Object>] [-DkimDomain <string>] [-DkimSelector <string>] [-DkimPrivateKeyPath <string>] [-DkimPrivateKey <string>] [-DkimHeader <string[]>] [-ListUnsubscribe <string[]>] [-ListUnsubscribeOneClick] [-Proxy <string>] [-ProxyCredential <pscredential>] [-From <Object>] [-ReplyTo <string[]>] [-Cc <Object[]>] [-Bcc <Object[]>] [-Priority <MessagePriority>] [-HTML <string[]>] [-BodyAsHtml] [-Text <string[]>] [-Attachment <Object[]>] [-InlineAttachment <Object[]>] [-Headers <hashtable>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-MaxDelayMilliseconds <int>] [-JitterMilliseconds <int>] [-RetryAlways] [-UseConnectionPool] [-ConnectionPoolSize <int>] [-GraphMaxConcurrency <int>] [-EnableSmtpFallback] [-ChunkSize <int>] [-RequestReadReceipt] [-RequestDeliveryReceipt] [-Graph] [-DoNotSaveToSentItems] [-Suppress] [-LogPath <string>] [-SentLogPath <string>] [-LogConsole] [-LogObject] [-LogTimestamps] [-LogSecrets] [-LogTimeStampsFormat <string>] [-LogServerPrefix <string>] [-LogClientPrefix <string>] [-LogOverwrite] [-WhatIf] [-Confirm] [<CommonParameters>]
```

### MgGraphRequest
```powershell
Send-EmailMessage [[-To] <Object[]>] [[-Subject] <string>] [[-Body] <string[]>] [-Content <Object>] [-DkimDomain <string>] [-DkimSelector <string>] [-DkimPrivateKeyPath <string>] [-DkimPrivateKey <string>] [-DkimHeader <string[]>] [-ListUnsubscribe <string[]>] [-ListUnsubscribeOneClick] [-Proxy <string>] [-ProxyCredential <pscredential>] [-From <Object>] [-ReplyTo <string[]>] [-Cc <Object[]>] [-Bcc <Object[]>] [-Priority <MessagePriority>] [-HTML <string[]>] [-BodyAsHtml] [-Text <string[]>] [-Attachment <Object[]>] [-InlineAttachment <Object[]>] [-Headers <hashtable>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-MaxDelayMilliseconds <int>] [-JitterMilliseconds <int>] [-RetryAlways] [-UseConnectionPool] [-ConnectionPoolSize <int>] [-GraphMaxConcurrency <int>] [-ChunkSize <int>] [-RequestReadReceipt] [-RequestDeliveryReceipt] [-Graph] [-MgGraphRequest] [-DoNotSaveToSentItems] [-Suppress] [-LogPath <string>] [-SentLogPath <string>] [-LogConsole] [-LogObject] [-LogTimestamps] [-LogSecrets] [-LogTimeStampsFormat <string>] [-LogServerPrefix <string>] [-LogClientPrefix <string>] [-LogOverwrite] [-WhatIf] [-Confirm] [<CommonParameters>]
```

### SendGrid
```powershell
Send-EmailMessage [[-To] <Object[]>] [[-Subject] <string>] [[-Body] <string[]>] -Credential <pscredential> [-Content <Object>] [-DkimDomain <string>] [-DkimSelector <string>] [-DkimPrivateKeyPath <string>] [-DkimPrivateKey <string>] [-DkimHeader <string[]>] [-ListUnsubscribe <string[]>] [-ListUnsubscribeOneClick] [-Proxy <string>] [-ProxyCredential <pscredential>] [-From <Object>] [-ReplyTo <string[]>] [-Cc <Object[]>] [-Bcc <Object[]>] [-Priority <MessagePriority>] [-HTML <string[]>] [-BodyAsHtml] [-Text <string[]>] [-Attachment <Object[]>] [-InlineAttachment <Object[]>] [-Headers <hashtable>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-MaxDelayMilliseconds <int>] [-JitterMilliseconds <int>] [-RetryAlways] [-UseConnectionPool] [-ConnectionPoolSize <int>] [-SendGrid] [-SeparateTo] [-Suppress] [-LogPath <string>] [-SentLogPath <string>] [-LogConsole] [-LogObject] [-LogTimestamps] [-LogSecrets] [-LogTimeStampsFormat <string>] [-LogServerPrefix <string>] [-LogClientPrefix <string>] [-LogOverwrite] [-WhatIf] [-Confirm] [<CommonParameters>]
```

### EmailProviders
```powershell
Send-EmailMessage [[-To] <Object[]>] [[-Subject] <string>] [[-Body] <string[]>] -Credential <pscredential> -EmailProvider <EmailProvider> [-Content <Object>] [-DkimDomain <string>] [-DkimSelector <string>] [-DkimPrivateKeyPath <string>] [-DkimPrivateKey <string>] [-DkimHeader <string[]>] [-ListUnsubscribe <string[]>] [-ListUnsubscribeOneClick] [-Proxy <string>] [-ProxyCredential <pscredential>] [-From <Object>] [-ReplyTo <string[]>] [-Cc <Object[]>] [-Bcc <Object[]>] [-Priority <MessagePriority>] [-HTML <string[]>] [-BodyAsHtml] [-Text <string[]>] [-Attachment <Object[]>] [-InlineAttachment <Object[]>] [-Headers <hashtable>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-MaxDelayMilliseconds <int>] [-JitterMilliseconds <int>] [-RetryAlways] [-Region <string>] [-GmailAccount <string>] [-UseConnectionPool] [-ConnectionPoolSize <int>] [-LogPath <string>] [-SentLogPath <string>] [-LogConsole] [-LogObject] [-LogTimestamps] [-LogSecrets] [-LogTimeStampsFormat <string>] [-LogServerPrefix <string>] [-LogClientPrefix <string>] [-LogOverwrite] [-WhatIf] [-Confirm] [<CommonParameters>]
```

## DESCRIPTION
Sends an email message using SMTP, SendGrid, or Microsoft Graph from within PowerShell. Replaces the deprecated Send-MailMessage.

The Send-EmailMessage cmdlet sends an email message using a variety of providers and authentication methods. It supports SMTP (with or without SSL/TLS), SendGrid API, and Microsoft Graph API. The cmdlet allows for rich email composition, including HTML and text bodies, attachments, delivery notifications, and advanced logging. It is designed as a modern, secure, and flexible replacement for Send-MailMessage.

Authentication can be provided via credentials, OAuth2, or provider-specific tokens. The cmdlet supports multiple parameter sets for compatibility with different authentication and provider scenarios.

## EXAMPLES

### EXAMPLE 1
```powershell
PS> Send-EmailMessage -From @{ Name = 'John Doe'; Email = 'john.doe@example.com' } -To 'recipient@example.com' -Server 'smtp.office365.com' -Credential (Get-Credential) -HTML 'Hello' -Subject 'Test Email'
```


### EXAMPLE 2
```powershell
PS> Send-EmailMessage -From 'john.doe@example.com' -To 'recipient@example.com' -Subject 'Report' -Body 'See attached.' -Attachment 'C:\Reports\report.pdf' -Priority High -Server 'smtp.office365.com' -Credential (Get-Credential)
```


### EXAMPLE 3
```powershell
PS> $cred = ConvertTo-SendGridCredential -SecretName 'sendgrid-api-key' -VaultName 'MailSecrets'
Send-EmailMessage -From 'john.doe@example.com' -To 'recipient@example.com' -Subject 'SendGrid Test' -Body 'Hello from SendGrid' -SendGrid -Credential $cred
```


### EXAMPLE 4
```powershell
PS> $cred = ConvertTo-GraphCredential -ClientID 'CLIENT_ID' -SecretName 'graph-client-secret' -VaultName 'MailSecrets' -DirectoryID 'TENANT_ID'
Send-EmailMessage -From @{ Name = 'John Doe'; Email = 'john.doe@example.com' } -To 'recipient@example.com' -Credential $cred -HTML 'Hello' -Subject 'Graph API Email' -Graph
```


### EXAMPLE 5
```powershell
PS> Send-EmailMessage -Message 'C:\Mail\invoice.eml' -Server 'smtp.office365.com' -Credential (Get-Credential)
```


### EXAMPLE 6
```powershell
PS> Get-ChildItem 'C:\Mail' -Filter *.msg | Send-EmailMessage -To 'archive@example.com' -Server 'smtp.office365.com' -Credential (Get-Credential)
```


## PARAMETERS

### -AsSecureString
Indicates that the provided password is a SecureString.

```yaml
Type: SwitchParameter
Parameter Sets: SecureString
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Attachment
Specifies file paths to attach to the email message. Files piped together with a body, such as Get-ChildItem *.csv | Send-EmailMessage -Text ..., are attached to one message. Alias: Attachments, PsPath.

```yaml
Type: Object[]
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: Attachments, PsPath
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -AuthenticationMechanism
Specifies the SASL mechanism for authentication. Defaults to Auto, which negotiates a mechanism advertised by the server.

```yaml
Type: AuthenticationMechanism
Parameter Sets: SecureString
Aliases: None
Possible values: Plain, Login, CramMd5, Auto

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Bcc
Specifies the email addresses that receive a blind carbon copy (BCC) of the email message.

```yaml
Type: Object[]
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Body
Specifies the body of the message. It is HTML, as with -HTML, unless -BodyAsHtml:$false is given. Send-MailMessage sent it as plain text unless -BodyAsHtml was given; use -Text for that.

```yaml
Type: String[]
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: 2
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -BodyAsHtml
Tells whether -Body is HTML. This is the default, so the switch exists for scripts written for Send-MailMessage. -BodyAsHtml:$false sends -Body as plain text.

```yaml
Type: SwitchParameter
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: BAH
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Cc
Specifies the email addresses to which a carbon copy (CC) of the email message is sent.

```yaml
Type: Object[]
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Certificate
Provides a certificate object used for S/MIME operations.

```yaml
Type: X509Certificate2
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificatePassword
Specifies the password for the certificate used in signing or encrypting the email.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificatePasswordAsSecureString
Indicates that the certificate password is provided as a SecureString.

```yaml
Type: Boolean
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificatePath
Specifies the path to the certificate used for signing or encrypting the email.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificateThumbprint
Specifies the thumbprint of the certificate used for signing or encrypting the email.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ChunkSize
Specifies chunk size in bytes used for Graph attachment uploads. Default is 4MB.

```yaml
Type: Int32
Parameter Sets: Graph, MgGraphRequest
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CircuitBreakMinutes
Minutes to keep a failing SMTP endpoint circuit open. Explicitly binding this parameter enables the delivery session, including for one server.

```yaml
Type: Int32
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ConnectionPoolSize
Maximum number of connections to keep in the pool.

```yaml
Type: Int32
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Content
Specifies a complete message to send as it is, or content for a new message.

A complete message is an EML, MSG, OFT or TNEF file path, the output of Import-MailFile, an OfficeIMO EmailDocument or composed reply, a MimeKit MimeMessage, or a message read from a mailbox. It goes to its own To, Cc and Bcc recipients with its own From. The From, To, Cc, Bcc, ReplyTo, Subject, Priority, Headers and ListUnsubscribe parameters override it, and -To replaces every recipient of the message. On a signed or encrypted message only the recipients can be overridden.

Content for a new message comes from Mailozaurr or a compatible renderer, with Subject, Html, PlainText, Attachments, InlineResources and Headers properties. Explicit parameters override or extend it. An object with content that can't be mapped is refused.

```yaml
Type: Object
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: Message, EmailContent, RenderResult
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: True (ByValue)
Accept wildcard characters: False
```

### -Credential
Specifies a user account or API key/token for authentication. Used for SMTP, SendGrid, and Graph API.

```yaml
Type: PSCredential
Parameter Sets: Compatibility, oAuth, Graph, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -DeliveryNotificationOption
Specifies the delivery notification options for the email message. Multiple options can be chosen.

```yaml
Type: DeliveryNotification[]
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: DNO
Possible values: None, Delay, Never, OnFailure, OnSuccess

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -DeliverySession
Optional caller-owned session preserving rotation and circuit state across invocations. The cmdlet never disposes a supplied session. Protocol logging uses connections owned by the invocation and closes them after sending; rotation and circuit state remain in the session.

```yaml
Type: SmtpDeliverySession
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -DeliveryStatusNotificationType
Specifies the delivery status notification type. Options are Full, HeadersOnly, Unspecified.

```yaml
Type: DeliveryStatusNotificationType
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values: Unspecified, Full, HeadersOnly

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -DkimDomain
Domain that signs the message with DKIM (the d= tag). SMTP only. Requires -DkimSelector and a private key.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -DkimHeader
Headers to DKIM sign instead of the default set. From and the unsubscribe headers are always signed.

```yaml
Type: String[]
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -DkimPrivateKey
PEM text of the DKIM private key, for keys kept in a secret store. Use instead of -DkimPrivateKeyPath.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -DkimPrivateKeyPath
Path to the unencrypted PEM private key used for DKIM signing (RSA or Ed25519).

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -DkimSelector
Selector under which the DKIM public key is published (the s= tag).

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -DoNotSaveToSentItems
Prevents saving the email to Sent Items (Graph API only).

```yaml
Type: SwitchParameter
Parameter Sets: Graph, MgGraphRequest
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -EmailProvider
Specifies the email provider to use (e.g., SendGrid, Mailgun, etc.).

```yaml
Type: EmailProvider
Parameter Sets: EmailProviders
Aliases: None
Possible values: None, SendGrid, Mailgun, SES, Gmail, Graph

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -EnableSmtpFallback
Enables SMTP fallback with -Graph after authentication succeeds. Eligible failures include definite rejection, a connection failure before submission, and draft creation or attachment upload failures. If delivery is unknown, the result sets DeliveryUnknown. Configure [Mailozaurr.MailozaurrOptions]::SmtpFallbackFactory to return one connected Smtp instance. Send-EmailMessage invokes a scriptblock factory on its PowerShell runspace.

```yaml
Type: SwitchParameter
Parameter Sets: Graph
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Encoding
Accepts the encodings of Send-MailMessage, as a name or a System.Text.Encoding object, so that existing scripts keep working. The value is not used: a message is always sent in ASCII or UTF-8, so no characters are lost.

Acceptable values: ASCII, BigEndianUnicode, Default, Unicode, UTF32, UTF7, UTF8.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: BE
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -From
Specifies the sender's email address. Can be a string or a hashtable with Name and Email keys. Required unless -Content is a complete message with a From address.

```yaml
Type: Object
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -GmailAccount
Specifies the Gmail account when using the Gmail provider.

```yaml
Type: String
Parameter Sets: EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Graph
Enables sending email via Microsoft Graph API.

```yaml
Type: SwitchParameter
Parameter Sets: Graph, MgGraphRequest
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -GraphMaxConcurrency
Overrides Graph concurrency for this invocation. When set, caps parallel Graph HTTP requests.

```yaml
Type: Int32
Parameter Sets: Graph, MgGraphRequest
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Headers
Custom message headers to include with the email.

```yaml
Type: Hashtable
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -HTML
Specifies the HTML body of the email message. Use for rich content emails. Alias: HtmlBody.

```yaml
Type: String[]
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: HtmlBody
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -InlineAttachment
Specifies inline attachments for the email message.

```yaml
Type: Object[]
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: InlineAttachments
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -JitterMilliseconds
Jitter window in milliseconds added to each retry delay. 0 disables jitter. Applies to all providers.

```yaml
Type: Int32
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ListUnsubscribe
Unsubscribe targets for the List-Unsubscribe header: a mailto address, an https URL, or one of each. With Microsoft Graph only for a complete message.

```yaml
Type: String[]
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ListUnsubscribeOneClick
Adds List-Unsubscribe-Post for RFC 8058 one-click unsubscribe. The https URL given to -ListUnsubscribe must accept the POST.

```yaml
Type: SwitchParameter
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -LocalDomain
Specifies the local domain name for the SMTP client.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -LogClientPrefix
Sets the log prefix for the client.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -LogConsole
Enables logging of communication with the server to the console.

```yaml
Type: SwitchParameter
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -LogObject
Enables logging of communication with the server to an object as a message property.

```yaml
Type: SwitchParameter
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -LogOverwrite
Overwrites the existing log file when using -LogPath.

```yaml
Type: SwitchParameter
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -LogPath
Specifies the path to save the communication log with the server.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -LogSecrets
Includes secrets in the log output.

```yaml
Type: SwitchParameter
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -LogServerPrefix
Sets the log prefix for the server.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -LogTimestamps
Enables timestamps in the log output.

```yaml
Type: SwitchParameter
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -LogTimeStampsFormat
Specifies the format for timestamps in the log file.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -MaxDelayMilliseconds
Maximum delay in milliseconds between retries. 0 disables capping. Applies to all providers.

```yaml
Type: Int32
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -MgGraphRequest
Enables sending email via Microsoft Graph API using Invoke-MgGraphRequest (requires Connect-MgGraph authentication).

```yaml
Type: SwitchParameter
Parameter Sets: MgGraphRequest
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -MimeMessagePath
Saves the email message to a file for troubleshooting purposes. For SMTP delivery sessions, a save failure after accepted delivery is reported in PostSendErrors without changing delivery success.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -OAuth2
Enables sending email via OAuth2 authentication for SMTP.

```yaml
Type: SwitchParameter
Parameter Sets: oAuth
Aliases: oAuth
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Password
Specifies the password for SMTP authentication. Used with Username. Can be clear text or secure string.

```yaml
Type: String
Parameter Sets: SecureString
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Port
Specifies the port to use on the SMTP server. The default is 587, or 25 when the server comes from $PSEmailServer. Send-MailMessage always used 25, so add -Port 25 for a relay on that port.

```yaml
Type: Int32
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Priority
Specifies the priority of the email message. Acceptable values are Normal, High, and Low.

```yaml
Type: MessagePriority
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: Importance
Possible values: High, Low, Normal

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -PrivateKeyPassword
Password for the private key when required.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -PrivateKeyPasswordAsSecureString
Indicates that PrivateKeyPassword is provided as a secure string.

```yaml
Type: Boolean
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -PrivateKeyPath
Path to the sender's private key used for PGP signing.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Proxy
Proxy for the SMTP connection, such as socks5://proxy.example.com:1080. Schemes: socks4, socks4a, socks5, http and https. SMTP only.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ProxyCredential
Credentials for the proxy.

```yaml
Type: PSCredential
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -PublicKeyPath
Path to the recipient's public key used for PGP operations.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Region
Specifies the AWS region when using the SES provider.

```yaml
Type: String
Parameter Sets: EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ReplyTo
Specifies the reply-to address for the email. SMTP and Gmail accept several. If not set, defaults to the From address.

```yaml
Type: String[]
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RequestDeliveryReceipt
Requests a delivery receipt for the email message (Graph API only).

```yaml
Type: SwitchParameter
Parameter Sets: Graph, MgGraphRequest
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RequestReadReceipt
Requests a read receipt for the email message (Graph API only).

```yaml
Type: SwitchParameter
Parameter Sets: Graph, MgGraphRequest
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RetryAlways
Allows retrying a wider range of failures. With -Graph, final sends stop on uncertain delivery. With -MgGraphRequest, the Microsoft Graph PowerShell SDK controls HTTP retries and Mailozaurr reports DeliveryUnknown when the final send fails without confirmation. SMTP delivery sessions stop on permanent rejection or uncertain delivery.

```yaml
Type: SwitchParameter
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RetryCount
Specifies the maximum number of retries. The default is 0 for SMTP and other direct providers. With -Graph, omitting RetryCount uses MailozaurrOptions.DefaultGraphPolicy (four eligible retries by default), and RetryCount 0 disables those retries. With -MgGraphRequest, the Microsoft Graph PowerShell SDK controls HTTP retries and Mailozaurr reports DeliveryUnknown when the final send fails without confirmation. For SMTP delivery sessions the total attempt budget is the greater of the server count and RetryCount + 1, capped at Int32.MaxValue. Failover visits eligible servers before revisiting them, and permanent or uncertain delivery failures may stop earlier.

```yaml
Type: Int32
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RetryDelayBackoff
Multiplicative backoff applied to the retry delay. Value of 1 disables backoff.

```yaml
Type: Double
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RetryDelayMilliseconds
Delay in milliseconds between retry attempts.

```yaml
Type: Int32
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -SecureSocketOptions
Specifies the secure socket options for SMTP connection. Options: None, Auto, StartTls, StartTlsWhenAvailable, SslOnConnect. Default is Auto.

```yaml
Type: SecureSocketOptions
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values: None, Auto, SslOnConnect, StartTls, StartTlsWhenAvailable

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -SendGrid
Enables sending email via SendGrid API.

```yaml
Type: SwitchParameter
Parameter Sets: SendGrid
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -SentLogPath
Specifies the path used to persist sent message metadata (opt-in).

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -SeparateTo
Sends each recipient in the To field as a separate email (SendGrid only). BCC/CC are ignored in this mode.

```yaml
Type: SwitchParameter
Parameter Sets: SendGrid
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Server
Specifies SMTP servers in preference order. Entries may be bare hosts or SMTP URIs with their own port and security mode. A URI automatically enables the delivery session, including for one server. Without it, SMTP uses the server in the $PSEmailServer variable. Alias: SmtpServer, ComputerName.

```yaml
Type: String[]
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: SmtpServer, ComputerName
Possible values:

Required: False
Position: 3
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -SignOrEncrypt
Specifies whether to sign or encrypt the email message. Requires certificate parameters.

```yaml
Type: EmailActionEncryption
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values: None, SMIMESign, SMIMESignPkcs7, SMIMEEncrypt, SMIMESignAndEncrypt, PGPSign, PGPEncrypt, PGPSignAndEncrypt

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -SkipCertificateRevocation
Skips certificate revocation check during SMTP connection.

```yaml
Type: SwitchParameter
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -SkipCertificateValidation
Skips certificate validation. Useful for self-signed certificates or IP-based SMTP servers.

```yaml
Type: SwitchParameter
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: SkipCertificateValidatation
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Strategy
Selects SMTP server ordering. Explicitly binding this parameter enables the delivery session, including for one server.

```yaml
Type: SmtpServerStrategy
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values: Failover, RoundRobin, Random

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Subject
Specifies the subject of the email message.

```yaml
Type: String
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: sub
Possible values:

Required: False
Position: 1
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Suppress
Suppresses output of the summary object.

```yaml
Type: SwitchParameter
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Text
Specifies the plain text body of the email message. Alias: TextBody.

```yaml
Type: String[]
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: TextBody
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Timeout
Specifies the maximum time (in milliseconds) to wait for the SMTP operation to complete. Default is 12000.

```yaml
Type: Int32
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -To
Specifies the recipient email addresses. Accepts a single address or an array of addresses.

```yaml
Type: Object[]
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: 0
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -UseConnectionPool
Enables reuse of SMTP connections via a connection pool.

```yaml
Type: SwitchParameter
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth, Graph, MgGraphRequest, SendGrid, EmailProviders
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -UseDefaultCredentials
Enables the use of default credentials for SMTP authentication.

```yaml
Type: Boolean
Parameter Sets: DefaultCredentials
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Username
Specifies the username for SMTP authentication. Used with Password.

```yaml
Type: String
Parameter Sets: SecureString
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -UseSsl
Makes encryption mandatory for the SMTP connection. StartTls and SslOnConnect in
SecureSocketOptions are used as given. With any other value, port 465 uses SslOnConnect
and every other port StartTls. Nothing is sent when the server doesn't offer encryption.

```yaml
Type: SwitchParameter
Parameter Sets: Compatibility, DefaultCredentials, SecureString, oAuth
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### CommonParameters
This cmdlet supports the common parameters: -Debug, -ErrorAction, -ErrorVariable, -InformationAction, -InformationVariable, -OutVariable, -OutBuffer, -PipelineVariable, -Verbose, -WarningAction, and -WarningVariable. For more information, see [about_CommonParameters](http://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

- `System.Object`

## OUTPUTS

- `None`

## RELATED LINKS

- [Mailozaurr Documentation](https://github.com/EvotecIT/Mailozaurr)
