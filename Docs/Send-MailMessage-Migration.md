# Moving from Send-MailMessage

Microsoft marked `Send-MailMessage` as obsolete and has no replacement for it in PowerShell. Change the command name to
`Send-EmailMessage` and the line keeps working. Check two things, because their defaults are different:

- **Body:** `-Body` is HTML. Use `-Text` for plain text.
- **Port:** the default is 587. Add `-Port 25` for a relay on port 25.

```powershell
# Before
Send-MailMessage -From 'Backup <backup@contoso.com>' -To 'ops@contoso.com', 'it@contoso.com' -Subject 'Backup' `
    -Body "Server: SRV01`nResult: OK" -SmtpServer 'relay.contoso.com' -Attachments 'C:\Logs\backup.log'

# After
Send-EmailMessage -From 'Backup <backup@contoso.com>' -To 'ops@contoso.com', 'it@contoso.com' -Subject 'Backup' `
    -Text "Server: SRV01`nResult: OK" -SmtpServer 'relay.contoso.com' -Attachments 'C:\Logs\backup.log' -Port 25
```

## Keep the old defaults

To change nothing but the command name, set both defaults once at the start of the script or in your PowerShell profile:

```powershell
$PSDefaultParameterValues['Send-EmailMessage:BodyAsHtml'] = $false   # -Body is plain text, unless -BodyAsHtml is given
$PSDefaultParameterValues['Send-EmailMessage:Port'] = 25             # unless -Port is given
```

`-HTML` and `-Text` are not affected.

Mailozaurr has no command named `Send-MailMessage`, because it would hide the built-in one. You can add an alias to your
own script, together with the two defaults above:

```powershell
Set-Alias Send-MailMessage Send-EmailMessage
```

## Parameters

Parameters keep their names, short names and positions: `Send-EmailMessage <to> <subject> <body> <server>`.

| Send-MailMessage | Send-EmailMessage |
| --- | --- |
| `-To`, `-Cc`, `-Bcc` | Same. Addresses such as `'Ann <ann@contoso.com>'` and arrays work. One string with several addresses, such as `'a@contoso.com,b@contoso.com'`, is refused by both. |
| `-From` | Same. |
| `-ReplyTo` | Same, with one or more addresses. Several addresses work with SMTP and Gmail. |
| `-Subject`, `-sub` | Same. Characters outside ASCII are kept without `-Encoding`. |
| `-Body` | **Different:** HTML. See `-BodyAsHtml`. Without the switch, a body of several lines and no HTML tags gives a warning, because a mail client would show it as one line. |
| `-BodyAsHtml`, `-BAH` | Same. Without the switch the body is HTML too. `-BodyAsHtml:$false` sends plain text. |
| `-SmtpServer`, `-ComputerName` | Same. With several servers, the next one is tried after a temporary failure, such as a server that can't be reached. A permanent failure, such as a rejected recipient or a refused sign-in, stops the message. So does a connection lost while sending, because the message may already have been accepted. |
| `$PSEmailServer` | Same, including port 25. It is used when no server is given. |
| `-Port` | **Different default:** 587 instead of 25, except with `$PSEmailServer`. |
| `-UseSsl` | Same: STARTTLS is required, and nothing is sent when the server doesn't offer it. Port 465 uses TLS from the start, unless `-SecureSocketOptions StartTls` is given. For another port that expects it, use `-SecureSocketOptions SslOnConnect`. |
| `-Credential` | **Stricter:** when the server refuses the sign-in, nothing is sent. `Send-MailMessage` tries to send anyway. |
| No `-Credential` | **Different:** no sign-in. `Send-MailMessage` without `-UseSsl` offers the Windows account of the user. Add `-UseDefaultCredentials $true` if the server needs it. |
| `-Attachments`, `-PsPath` | Same. **Different** for a missing file: `Send-EmailMessage` warns and sends the message without it. |
| Piped files | Same when the command has `-Body`, `-Text` or `-HTML`: the files are attached to one message. Without a body, `Send-EmailMessage` expects message files such as `.eml` or `.msg` and sends each of them. |
| `-Encoding`, `-BE` | Accepted, but not used. A message is sent in UTF-8, which has every character. |
| `-DeliveryNotificationOption`, `-DNO` | Same, as names, one string or `System.Net.Mail` values. |
| `-Priority` | Same. |

## Other differences

- **Encryption:** when the server offers STARTTLS, `Send-EmailMessage` uses it without `-UseSsl` and checks the certificate.
  `Send-MailMessage` sends without encryption in that case. If an internal relay has a certificate that this computer
  doesn't trust, install the certificate of its issuer. `-SecureSocketOptions None` keeps such a connection unencrypted,
  as before.
- **Result:** the command returns an object with `Status` and `Error`. `-Suppress` hides it, which keeps the output
  of a script clean. To check `Status`, leave `-Suppress` out and keep the result: `$result = Send-EmailMessage …`.
- **Errors:** when the server can't be reached or refuses the message, `Status` is `$false` and a warning says why. With
  `-ErrorAction Stop` the command throws, so `try` and `catch` work as before. A script that checks `$?` or `$Error` has
  to check `Status` instead. Check `Status` too with several servers, a server given as `smtp://…` or `smtps://…`,
  `-Strategy`, `-CircuitBreakMinutes` or `-DeliverySession`: these return the failed result with every attempt, also with
  `-ErrorAction Stop`.
- **Pipeline by property name:** `Send-MailMessage` in PowerShell 7 can take parameters from the properties of piped
  objects, such as rows with `To` and `Subject`. `Send-EmailMessage` can't. Use `ForEach-Object` and name the parameters:

  ```powershell
  Import-Csv 'mail.csv' | ForEach-Object {
      Send-EmailMessage -To $_.To -Subject $_.Subject -Text $_.Body -From 'ops@contoso.com' -SmtpServer 'relay.contoso.com' -Port 25
  }
  ```

## Microsoft 365

Exchange Online [turns password sign-in for SMTP off by default](https://techcommunity.microsoft.com/blog/exchange/updated-exchange-online-smtp-auth-basic-authentication-deprecation-timeline/4489835)
for existing tenants around the end of December 2026. Sign in as an app, or use Microsoft Graph:

```powershell
# Before
Send-MailMessage -From 'alerts@contoso.com' -To 'ops@contoso.com' -Subject 'Backup' -Body 'Done' `
    -SmtpServer 'smtp.office365.com' -Port 587 -UseSsl -Credential $userCredential

# After, with an app registration
$app = Connect-OAuthO365 -Login 'alerts@contoso.com' -ClientID $ClientId -TenantID $TenantId -ClientSecretSecretName 'mail-app'
Send-EmailMessage -From 'alerts@contoso.com' -To 'ops@contoso.com' -Subject 'Backup' -Text 'Done' `
    -SmtpServer 'smtp.office365.com' -Port 587 -UseSsl -OAuth2 -Credential $app
```

[OAuth authentication flows](OAuthFlows.md#microsoft-365-without-a-user-password) has the setup.
