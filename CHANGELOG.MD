#### Unreleased

- **Encryption:** `-UseSsl` on `Send-EmailMessage` always means that the message is encrypted or not sent. Together with `-SecureSocketOptions None` or `StartTlsWhenAvailable`, with `-SecureSocketOptions Auto`, or with a server given as `smtp://`, the message could go out without encryption. Port 465 now uses TLS from the start unless you ask for `StartTls`. The same applies to `UseSsl` in saved profiles and in .NET.
- **No email twice:** SendGrid, Mailgun, Amazon SES and Gmail no longer send again after a lost connection, a timeout or a server error, because the provider may already have the message. The result has `DeliveryUnknown` set and says so, and the message is not queued again. Gmail and `-ErrorAction Stop` throw `MailDeliveryUnknownException`. A queued message with an unknown delivery is held, as for SMTP and Microsoft Graph. Check with the provider before you send it again.
- SendGrid, Mailgun and Amazon SES repeat a message only when the provider asks to slow down or the connection could not be made. They wait as long as the provider asks. After a request to wait more than five minutes they stop, and a queued message waits that long. `-RetryAlways` also repeats other refusals, but never an unknown delivery.
- Delivery routes in .NET wait as long as SendGrid, Mailgun, Amazon SES, Gmail or Microsoft Graph asks before they try the same profile again, and try the other profiles first. A profile that asks for more than five minutes is not repeated.
- SendGrid accepts a message with an encrypted file as an attachment. It refused the message as encrypted before.
- A failing webhook no longer makes SendGrid, Mailgun or Amazon SES send the message again.
- **Hidden recipients:** `-SeparateTo` with SendGrid sends one email to each `-To` recipient, as its help says. Everyone was in one email before and could see the others. `-Cc` and `-Bcc` are ignored with a warning.
- Verbose logs of SMTP and SendGrid no longer list Bcc recipients, and SendGrid no longer logs "Sent email" for a refused message.
- Microsoft Graph in .NET stops before sending when an attached file is missing or can't be read. It sent the message without the file before.
- Microsoft Graph does not send a message when the upload of a large attachment is incomplete. `Graph.SendAttachmentChunk` throws a `GraphApiException` when a part is refused; it only logged a warning before.
- Graph profiles and Graph drafts keep linked images without a disposition, attached messages and named text files of a message. Encrypted files and signed messages that are attached go along unchanged. Both refuse a message that is itself signed or encrypted, an invitation and a message with several separate text parts, which lost content before.
- A queued Amazon SES template is sent as the template. It was sent with the plain text of the client before.
- `Graph.RetryCount` and `Graph.RetryDelayMilliseconds` take effect in .NET, also `RetryCount = 0`. The default policy replaced them before. `MaxDelayMs` no longer shortens the wait that Microsoft Graph asks for.
- A Gmail rate limit that comes as 403 no longer asks for another sign-in. In .NET the message is queued when the client has a queue, like after other rate limits. `Send-EmailMessage` has no queue for Gmail and reports the error. Gmail messages that are refused for good are no longer queued.
- Sending a large message through Gmail needs much less memory.
- `-InlineAttachment` without `-HTML` adds the file as an ordinary attachment. It was left out before.
- Long mail text that is cut when reading IMAP messages no longer ends with a broken character.

#### 4.0.0 - 2026.12.28

Mailozaurr 4.0.0 changes several defaults and the names of properties that commands return. Read **Check your scripts** before you update.

**Check your scripts**

- `Send-EmailMessage` sends with normal priority. It was High, so every message was marked urgent. Add `-Priority High` where you want that.
- `-Content` refuses an object it can't read completely. It could send a message without its body or attachments before.
- `-From` is no longer mandatory, because an existing message has its own sender. Leaving it out for a new message writes an error instead of asking for it.
- `Test-MimeMessageSignature` returns `$false` for a PGP signature that doesn't match. It returned `$true` for every PGP signed message whose key was known, also after the content was changed.
- Microsoft Graph commands without a connection stop with an error. They wrote a warning before, and the script went on as if the work was done.
- `ConvertFrom-EmlToMsg` and `ConvertFrom-MsgToEml` write an error for each file that wasn't converted. Scripts with `-ErrorAction Stop` stop there.
- An OAuth2 access token is no longer sent over an unencrypted SMTP, IMAP or POP3 connection. The connection fails and says why.
- The renamed properties, the changes to `-Delete` and the message ranges are described below.

**New**

- `Send-EmailMessage` signs messages with DKIM (`-DkimDomain`, `-DkimSelector` and `-DkimPrivateKeyPath` or `-DkimPrivateKey`), and adds unsubscribe headers with `-ListUnsubscribe` and `-ListUnsubscribeOneClick`.
- `Send-EmailMessage`, `Connect-IMAP`, `Connect-POP3` and `Test-SmtpConnection` can use a SOCKS or HTTP proxy.
- `Send-EmailMessage -Message` sends an existing EML or MSG file or a loaded message as it is, with its signatures, invitations and inline images.
- `Send-EmailMessage` accepts `Send-MailMessage` command lines after you change the command name. [Moving from Send-MailMessage](Docs/Send-MailMessage-Migration.md) lists the differences.
- Sign in to Microsoft 365 without a user's password: with a managed identity for Microsoft Graph, or with an app registration for SMTP, IMAP and POP3. [OAuth sign-in](Docs/OAuthFlows.md) has the steps.
- `Copy-MailToMailbox` uploads PST, mbox, EML and other saved mail to IMAP or Gmail with its folders. An interrupted upload continues with the same command.
- `Get-MailChange` returns what changed in an IMAP folder since the last call. `Send-JMAPEmail` sends through a JMAP profile.
- `InMemoryMailInbox` lets .NET applications test their mail code without a server.
- After `Connect-IMAP`, `Connect-POP3` or `Connect-EmailGraph`, the next commands use that connection without `-Client` or `-Connection`. In 3.1.6 it was lost between commands.
- File paths are resolved from the current PowerShell location. `Import-MailFile ./message.eml` failed after `cd` before.

**Fixes and other changes**

- **Data loss in earlier versions:** `-All -Delete` ignored the other filters. `Get-EmailGraphMessage`, `Get-IMAPMessage` and `Get-POP3Message` with, for example, `-All -Subject 'Report' -Delete` deleted every message, not only the matching ones. This now stops with an error before anything is deleted: leave out `-All` to delete the matching messages, or the filters to delete all. Check scripts that use both.
- The same commands also stop with `-Delete` when a filter has no value, such as an empty variable for `-Subject`. The filter was ignored before, so everything else matched.
- **Data loss in earlier versions:** `Get-IMAPMessage` ignored `-UidStart`, `-UidEnd`, `-SequenceStart` and `-SequenceEnd`, and `Get-POP3Message` ignored `-Index` and `-Count`. They returned every message that matched the rest, and with `-Delete` deleted them. The ranges work again, also with `-Delete`, together with the filters. They also apply with `-All`, which still ignores the filters listed in its help. Scripts that give a range now get fewer messages:
  - Both ends are included. `-UidStart` or `-SequenceStart` alone selects one message, and `-Index` alone too. `-SequenceStart` and `-Index` count from 0, the first message in the folder or mailbox.
  - Only the messages of the range are downloaded.
  - A range without a matching message returns nothing and writes a warning. An empty value, an end without a start, or an end before the start is an error.
- `-All` with an ignored filter but without `-Delete` returns the same messages as before, with a warning that names the ignored parameters.
- `MessageFetcher.Fetch` in .NET throws an `ArgumentException` for `all` and `delete` together with a filter that `all` ignores, and for `delete` with an empty subject, sender or recipient filter. It deleted every message before, or every message that matched the rest.
- `Remove-IMAPMessage`, `Set-IMAPMessage` and `Move-IMAPMessage` refuse an empty `-Folder`, `-SourceFolder` or `-DestinationFolder`, such as an unset variable. It stood for the inbox before. Leave `-Folder` or `-SourceFolder` out to use the folder opened with `Get-IMAPFolder` or `Set-IMAPFolder`, or the inbox. `-WhatIf`, `-Confirm` and `-Verbose` now name the folder.
- `Move-IMAPMessage` moves messages again. It opened the destination last, which closed the source folder, and always failed. `mailozaurr mail move`, `archive` and `trash` had the same fault with IMAP profiles.
- `Set-GraphMessage` without `-Read` stops with an error. It marked the message as unread before. Use `-Read:$false` for that.
- `mailozaurr mail delete`, `move`, `archive`, `trash`, `mark-read` and `flag`, the action plans and the matching MCP tools change the mailbox given with `--mailbox` or in a Graph profile. They ignored it for Microsoft 365 and Gmail. An IMAP profile reaches one mailbox, so another name is refused; the same UID could be a different message there. A move without a destination folder is refused.
- CLI commands that change something refuse an empty option, such as `--folder ""`. An empty `--plan-name` or `--index` selected every plan of a batch, and an empty `--action` every action.
- `Clear-IMAPJunk` refuses an empty `-Folder`. It cleared the inbox before.
- `Get-EmailGraphMessage -Delete -Limit 0` is refused. It deleted one message before.
- Microsoft 365 tenants in the US Government GCC High and DoD clouds and in China (21Vianet) work with `-Cloud USGov`, `USGovDoD` or `China` on `Connect-EmailGraph`, `Connect-OAuthO365`, `ConvertTo-GraphCredential` and `ConvertTo-GraphCertificateCredential`, with the profile setting `cloud`, and with `GraphCredential.Cloud` in .NET. The connection, credential or profile carries the cloud to later commands. The default is still the worldwide cloud, and saved profiles keep working. `-MgGraphRequest` follows the environment of `Connect-MgGraph`.
- Microsoft Graph tokens stay in their cloud. Page links, change cursors and upload addresses that lead to another host are refused, and redirects are no longer followed.
- `Get-GraphAutomaticReply` and `Set-GraphAutomaticReply` read and set automatic replies (out of office) with their schedule, the internal and external text and the external audience. Only the settings you give are changed. They need the `MailboxSettings.Read` or `MailboxSettings.ReadWrite` permission.
- Deleting something through Microsoft Graph no longer reports an error after the deletion succeeded, when the answer has no content.
- `-RetryCount` on the Microsoft Graph commands also covers server errors such as 503. Commands that read, set the same values again or delete one item repeat after throttling, a server error or a lost connection. Commands that could do something twice, such as `New-GraphEvent` or `Move-GraphMessage`, no longer repeat after a lost connection or a server error, only when Microsoft Graph didn't take the request. The help of each command says which applies.
- When Microsoft Graph or its sign-in asks to wait more than five minutes, the request fails with that time in the error instead of waiting for days or trying again too early. The time is in `GraphApiException.RetryAfter`, now also for a rejected sign-in. A mailbox export to PST stops there and can continue from its checkpoint when it has one.
- A queued SendGrid or Mailgun message only goes to the provider over HTTPS, or to the endpoint your application gives to `SendGridPendingMessageSender` or `MailgunPendingMessageSender`. A record that names another server stays in the queue with a warning, and its API key is not sent. The `endpoint` of `SendGridPendingMessageSender` was ignored before and now takes effect.
- The password of a queued SMTP message, and of its proxy, only works with the server, port, user name, TLS, certificate and proxy settings it was queued with. A record with changed settings stays in the queue with a warning, and nothing connects. Messages queued by earlier versions are still sent, with a warning. Senders of your own that decode `PendingMessageRecord.Password` must now call `UnprotectPassword`. Earlier versions can't send newly queued SMTP messages with a password.
- A failing observer, log subscriber or retry delay of your application no longer stops `PendingMessageProcessor`. Before, it could leave a message that wasn't sent marked as possibly delivered, so it was never sent. The same is fixed for canceling the queue right when a send fails.
- Reading many pages from Microsoft Graph, for example with `Get-GraphMailboxStatistics`, renews the sign-in on the way. A large mailbox could outlast the token before.
- `Get-EmailGraphMessage -MgGraphRequest -Delete` deletes the messages it finds, on every page or up to `-Limit`, and returns them like the command does with a connection. It ignored `-Delete` before.
- `Clear-GraphJunk -MgGraphRequest` reads every page and applies its skip parameters. It could not delete anything before.
- `Get-EmailGraphMessage` applies `-Priority`, which it ignored before. An `or` in `-Filter` no longer goes around the other conditions.
- Sending an existing message warns when the DKIM, DomainKeys or ARC signatures of its original delivery are removed. That happens with an Outlook file, with changed headers, and with every ARC signature. The warning is also in `PreparedMessage.Warnings`, in `SendResult.Warnings`, and in the output of `mailozaurr send` and the MCP tools.
- A signed Outlook message (`.msg`) with an added or removed attachment or a changed RTF body is refused instead of being sent without the change.
- An IMAP folder given as `Parent/Sent.Items` without a separate name is recognized as the Sent folder.

**Mail files and archives use OfficeIMO 4.1.** Cmdlet names and parameters stay the same. Check scripts that use the returned objects or OfficeIMO types directly:

- `Import-MailData` returns an `EmailDataArtifact`. The message of an email file is in `Email` instead of `EmailDocument`, and its load report in `EmailReport` instead of `Email`. A script that still reads `$data.EmailDocument` gets nothing, without an error.
- `ConvertFrom-MsgToEml`, `Export-MailFile` and `Export-MailStore` convert ordinary Outlook messages without `-AllowLoss`. A message with something EML has no place for, such as a follow-up flag, a vote or the mark that you replied, is still refused without it.
- `Search-MailStore` skips a message it can't read, writes an error for it and returns the rest. A search without `-Term` stopped there before.
- Search checkpoints saved with an earlier version of `Search-MailStore -Term` or `Search-MailAddressBook` can't be continued. Start those searches again. Checkpoints of a mailbox export to PST still work.
- `Import-MailData`, `Search-MailStore`, `Export-MailStore`, `ConvertTo-MailPst` and `Copy-MailToMailbox` also read Zimbra TGZ exports and Notes NSF databases.
- `Copy-MailToMailbox` uploads the original bytes of messages from Outlook Express DBX files and Zimbra exports.
- Renamed types: `EmailStoreSession` is `EmailStore`, `EmailDataOpenResult` is `EmailDataArtifact`, `EmailStoreContentSearchFields` is `EmailStoreTextFields`, `EmailStoreContentSearchCheckpoint` is `EmailStoreSearchCheckpoint`, and `EmailStoreContentMatchMode` and `OfflineAddressBookSearchMatchMode` are both `OfficeIMO.Email.EmailSearchMatchMode`.
- Use `$mail.OfficeDocument.Reply($from, $text)`, `ReplyAll` or `Forward` instead of `[OfficeIMO.Email.EmailComposer]::Reply($mail.OfficeDocument, $from, $text)`.
- `Export-MailStore` returns the same report for every format, with the target in `DestinationPath`. It was `DestinationDirectory`, and Mbox had a report of its own. The report of `ConvertTo-MailPst` has `HasLoss` instead of `Disposition`, and diagnostics have `LossKind` instead of `DataLossRisk`.
- The reports of `ConvertTo-MailPst`, `Merge-MailStore`, `Export-MailStore` and `Test-MailStore` count with the same names. A script that still reads an old name gets nothing, without an error:
  - `ItemsWritten` was `ConvertedItems`, `WrittenItems` or `SucceededCount`, and `ItemCount` in `WriteReport`.
  - `ItemsScanned` was `InspectedItems` or `ItemsExamined`.
  - `ItemsSkipped` was `SkippedItems`, and `ItemsFailed` of an export was `FailedCount`.
- `Export-MailStore`, `Export-MailFile` and `ConvertFrom-MsgToEml` write received messages with a DKIM or ARC signature without `-AllowLoss`. They refused them before, because a message that is written again no longer matches its signature. That signature is left out, with a warning. `EmailMessage.ConvertMsgToEml` lists it in the new `Warnings` of its result.
- Reader options have shorter names, such as `MaxItems`, `MaxFolders` and `MaxAttachments`. The [OfficeIMO upgrade guide](https://github.com/EvotecIT/OfficeIMO/blob/master/MIGRATION.md) lists all of them.
- `Export-MailStore` copies the original messages, with their signatures, from mbox, Maildir, EMLX, DBX and Zimbra sources, for every format except MSG, OFT and TNEF. It broke the signature before, or refused the message.
- **Data loss in earlier versions:** a folder with Outlook files (`.msg`, `.oft`) gave an empty PST, export or search result without a warning. The folder reader only reads EML, MIME, EMLX and Maildir messages. `ConvertTo-MailPst`, `Export-MailStore`, `Merge-MailStore` and `Search-MailStore` now warn with the number of files they left out, also when other files in the folder were read, and when a folder has files but no messages. `Copy-MailToMailbox` counts it as failed. Check PST files that you made from such folders before you delete the originals.
- `Copy-MailToMailbox` also reports a failure when a damaged store can't list all of its messages, and `Search-MailStore` writes a warning. Both only used the messages they found before, without a word about the rest.
- In .NET, the split settings of a mailbox export to PST no longer have `PerItemOverheadBytes`.

[Changes since 3.1.6](https://github.com/EvotecIT/Mailozaurr/compare/Mailozaurr-v3.1.6...Mailozaurr-v4.0.0)

#### 3.1.0 - 2026.11.15

I've added a shared delivery engine so applications can configure mail routes once and apply the same provider selection, retry and failover policy across SMTP, Microsoft Graph, Gmail, SendGrid, Mailgun and Amazon SES.

- Added `MailDeliveryEngine`, typed delivery configuration and JSON loading, with ordered failover, round-robin or random profile selection and bounded retry delays.
- Added `IMailCredentialResolver` and a default resolver for environment variables and mounted secret files. Credentials are resolved before each attempt, so applications can rotate them without rebuilding the delivery engine.
- Added structured attempt results and validation before opening a connection. SMTP routes reuse connections and prepared messages while preserving multi-server selection and cooldowns.
- Updated MailKit and MimeKit to 5.0.0. SMTP results preserve recipient rejection details and distinguish accepted, rejected and uncertain submissions. Automatic retries and failover stop when acceptance is uncertain, including queued messages.
- Preserved provider errors and prevented redirect replay in HTTP send paths. Improved IMAP IDLE cancellation and protocol handling.
- Updated ModelContextProtocol to 2.4.0.
- Expanded the curated PowerShell type surface for IMAP/POP3 message wrappers, pending-message records and options, SMTP results, Graph helpers, and MIME constructors while preserving assembly isolation.

All seven NuGet packages and the PowerShell Gallery module share version 3.1.0. The libraries target .NET Framework 4.7.2, .NET 8 and .NET 10; the module supports Windows PowerShell 5.1 and PowerShell 7.

[Changes since 3.0.7](https://github.com/EvotecIT/Mailozaurr/compare/Mailozaurr-v3.0.7...Mailozaurr-v3.1.0)

#### 2.0.0 - Preview 6
##### What's Changed
* docs: fix permissions typo in README by @PrzemyslawKlys in https://github.com/EvotecIT/Mailozaurr/pull/66
* fix: correct verbose message for Get-IMAPFolder by @PrzemyslawKlys in https://github.com/EvotecIT/Mailozaurr/pull/67
* Update POP message retrieval by @PrzemyslawKlys in https://github.com/EvotecIT/Mailozaurr/pull/69
* test: define sample body content for Send-EmailMessage by @PrzemyslawKlys in https://github.com/EvotecIT/Mailozaurr/pull/68
* docs: fix spelling mistakes by @PrzemyslawKlys in https://github.com/EvotecIT/Mailozaurr/pull/72
* Add tests for ConvertFromGraphCredential by @PrzemyslawKlys in https://github.com/EvotecIT/Mailozaurr/pull/71
* Add GetEmailAddress unit tests by @PrzemyslawKlys in https://github.com/EvotecIT/Mailozaurr/pull/70
* Futher improvements by @PrzemyslawKlys in https://github.com/EvotecIT/Mailozaurr/pull/73
* Fix SMTP auth optional by @PrzemyslawKlys in https://github.com/EvotecIT/Mailozaurr/pull/76
* feat: add `RetryCount` parameter to `Send-EmailMessage` allowing optional retries
* feat: support configurable delay and exponential backoff via `RetryDelayMilliseconds` and `RetryDelayBackoff`

**Full Changelog**: https://github.com/EvotecIT/Mailozaurr/compare/v2.0.0-Preview5...v2.0.0-Preview6

#### 2.0.0 - Preview 5
- Removed `Resolve-DnsQuery` => moved to DnsClientX, which uses it's own library
- Removed `Resolve-DnsRequestRest` => moved to DnsClientX, which uses it's own library
- Removed all functions related to DNS (will be moved to DomainDetective module)
  - `Find-MXRecord`
  - `Find-SPFRecord`
  - `Find-DKIMRecord`
  - `Find-DMARCRecord`
  - `Find-DNSBL`
  - `Find-DNSSECRecord`
  - `Find-CAARecord`
  - `Find-BIMIRecord`
  - `Find-MTASTSRecord`
  - `Find-O365OpenIDRecord`
  - `Find-SecurityTxtRecord`
  - `Find-TLSRPTRecord`
  - `Find-IPGeolocation`
  - `Find-DANERecord`
  - `Find-CAARecord`
  - `Find-DNSSECRecord`
- Replaced `Test-EmailAddress` function with `Test-EmailAddress` binary cmdlet
- Improvements to  `Send-EmailMessage`
  - Removed `Email`/`EmailParameters` parameters as they are not needed, and legacy
  - Added `DeliveryNotificationOption` as an enum instead of strings
  - Internal improvements
    - Dispose() of SmtpClient in the end
    - Replaced PowerShell classes with C# version
    - Moved some PowerShell code to C# for better performance and simpler logic

#### 2.0.0 - Preview 4 - 2024.03.04
- Update to DLLs to latest versions
- Removes some unnecessary DLLs
- Different way to build module and load dependencies
- Removal of DLLs from source codes
- Small updates to DLLs
- Add new DLLs
- Added `ConvertFrom-EmlToMsg` to convert EML files to MSG files
- Added `Import-MailFile` to import MSG/EML files to PowerShell Object
- Added `Get-MailMessage`
- Added `Get-MailMessageAttachment`
- Added `Find-BIMIRecord`
- Added `Find-CAARecord`
- Added `Find-DANERecord`
- Added `Find-MTASTSRecord`
- Added `Find-O365OpenIDRecord`
- Added `Find-SecurityTxtRecord`
- Added `Find-TLSRPTRecord`
- Added `Find-DNSSECRecord`
- Improve `Find-DMARCRecord` to return more data
- Added `Get-DMARCData` to read DMARC data from XML files
- Added `Find-IPGeolocation` to get IP Geolocation data
- Small improvements to error handling

#### 1.0.2 - 2023.08.05
- Rename `SkipCertificateValidatation` to `SkipCertificateValidation` in `Send-EmailMessage` (typo fix)
- Added `SkipCertificateValidation` to `Connect-IMAP`
- Added `SkipCertificateValidation` to `Connect-POP3`
- Added `SkipCertificateRevocation` to `Connect-IMAP`
- Added `SkipCertificateRevocation` to `Connect-POP3`
- Use simpler certificate validation callback by @jborean93 in https://github.com/EvotecIT/Mailozaurr/pull/42

#### 1.0.1 - 2023.07.19
- Updated `Microsoft.Identity.Client.dll` to 4.44 to match `ExchangeOnlineManagement` module

#### 1.0.0 - 2022.12.20
- Add support for sending emails with graph using Delegated permissions. It uses Microsoft.Graph.Authentication module and `MgGraphRequest` switch on `Send-EmailMessage`.

```powershell
Import-Module Mailozaurr
Import-Module Microsoft.Graph.Authentication -Force

# this shows how to send email using combination of Mailozaurr and Microsoft.Graph to use Connect-MgGraph to authorize
$Body = EmailBody {
    New-HTMLText -Text "This is test of Connect-MGGraph functionality"
}

# authorize via Connect-MgGraph with delegated rights or any other supported method
Connect-MgGraph -Scopes Mail.Send

# sending email
$sendEmailMessageSplat = @{
    From           = 'przemyslaw.klys@test.pl'
    To             = 'przemyslaw.klys@test.pl'
    HTML           = $Body
    Subject        = 'This tests email as delegated'
    MgGraphRequest = $true
    Verbose        = $true
}
Send-EmailMessage @sendEmailMessageSplat
```

#### 0.9.0 - 2022.10.02
- Fix `Suppress` for sending emails via SendGrid
- Fix `Suppress` for sending emails via Microsoft Graph
- Add support to `Send-EmailMessage` for attachments **4MB** to **150MB** in size for Microsoft Graph. Before it would only send attachments up to **4MB** in size. Detects size automatically and uses the appropriate API endpoint.
- Add `RequestReadReceipt` support to `Send-EmailMessage` for Microsoft Graph to request a read receipt from the recipient.
- Add `RequestDeliveryReceipt` switch to `Send-EmailMessage` for Microsoft Graph to request a delivery receipt. SMTP uses `DeliveryNotificationOption` and `DeliveryStatusNotificationType`.
- Require `Send-EmailMessage` to have From field [#33](https://github.com/EvotecIT/Mailozaurr/issues/33)
- Warn if attachment in `Send-EmailMessage` doesn't exists, no error is thrown [#34](https://github.com/EvotecIT/Mailozaurr/issues/34)
- Fixes special chars issue in file names [#26](https://github.com/EvotecIT/Mailozaurr/issues/26)
-

#### 0.0.25 - 2022.06.07
- Updated `MailKit`
- Updated `MimeKit`
- Added missing libraries so that the project can work on more systems without installing higher version of .NET Framework
- Added tests for SMTP with Auth and Graph API

#### 0.0.24 - 2021.01.24
  - Improved logging logic for `Send-EmailMessage`
#### 0.0.23 - 2021.01.22
  - Added option to `Send-EmailMessage` to specify the `LocalDomain` to be able to troubleshoot issue [#1314](https://github.com/jstedfast/MailKit/issues/1314)
  - Added option to `Send-EmailMessage` - `LogConsole` and `LogObject` which joins `LogPath` in saving whole conversation to console, or to final object as Message property

#### 0.0.22 - 2021.01.21
  - Upgraded `MailKit\MimeKit` to 3.1.0
  - Added support to save MimeMessage in `Send-EmailMessage` using `MimeMessagePath`
  - Fixed `Cloudflare DNS calls` for `Find-DMARCRecord`,`Find-DKIMRecord`, `Find-MXRecord`, `Find-SPFRecord`, `Find-DNSBNL`
  - Updated docs
  - More output fields on `Send-EmailMessage`

#### 0.0.21 - 2022.01.07
  - Added support for logging in the `Send-EmailMessage` for SMTP to allow for debugging.
    - By adding `LogPath $PSScriptRoot\Output\Log1.txt` log file will be created with full information
    - Parameters such as `LogSecrets`, `LogTimeStamps`, `LogTimeStampsFormat` and `LogClientPrefix`,`LogServerPrefix` are available
#### 0.0.20 - 2022.01.02
  - Added support for using `Get-MsalToken` instead of built-in token creation for GraphApi

```powershell
# creating body for HTML using PSWriteHTML
$Body = EmailBody {
    New-HTMLText -Text "this is my test"
    New-HTMLText -Text "Łączy nas piłka"
}

# Generating token using Get-MsalToken
$getMsalTokenSplat = @{
    ClientId     = '0fb383f1'
    ClientSecret = 'VKDM_' | ConvertTo-SecureString -AsPlainText
    Authority    = 'https://login.microsoftonline.com/ceb371f6'
}
$MsalToken = Get-MsalToken @getMsalTokenSplat

# Converting it to Credentials object (so that Send-EmailMessage can use it)
$Credential = ConvertTo-GraphCredential -MsalToken $MsalToken.AccessToken

# sending email
Send-EmailMessage -From 'przemyslaw.klys@something.pl' -To 'przemyslaw.klys@something.else' -Credential $Credential -HTML $Body -Subject 'This is another test email 2' -Graph -Verbose -Priority Low -DoNotSaveToSentItems
```

#### 0.0.19 - 2021.12.25
  - Fixes encoding for Send-EmailMessage wen using GraphApi (forces UTF8)
#### 0.0.18 - 2021.09.23
  - Improved error handling of `Send-EmailMessage` when sending with GraphApi
#### 0.0.17 - 2021.09.19
  - Upgraded `MailKit/Mimekit` `2.15.0`
  - Upgraded `DNSClient` to `1.5.0`
  - Fixes `oAuth2` [#17](https://github.com/EvotecIT/Mailozaurr/issues/17)
  - Removed wrong parameterset from `Send-EmailMessage`
  - Improved `ConvertTo-GraphCredential` to support encrypted graph client secret.
#### 0.0.16 - 2021.07.23
  - Moved Class.MySmtpClient to be loaded from separate file via dot sourcing - hopefully fixes [#16](https://github.com/EvotecIT/Mailozaurr/issues/16)
#### 0.0.15 - 2021.07.18
  - Moved Class.MySmtpClient to be loaded as last in PSM1. This should make it load when loaded by other modules - hopefully!
#### 0.0.14 - 2021.06.28
  - Added missing library `System.Buffers`
#### 0.0.13 - 2021.06.27
  - Added `SkipCertificateValidatation` to `Send-EmailMessage`
  - Downgraded `MailKit/MimeKit 2.12.0`
#### 0.0.12 - 2021.06.20
  - Added `AsSecureString` to `Send-EmailMessage` which allows to provide `-AsSecureString -Username 'przemyslaw.klys@domain.pl' -Password $secStringPassword`
#### 0.0.11 - 2021.06.18
  - Added `SkipCertificateRevocation` to `Send-EmailMessage` [#13](https://github.com/EvotecIT/Mailozaurr/issues/13)
  - 🐛 Fixed PTR records in `Find-MXRecord` when using HTTPS
  - Small improvement to `Send-EmailMessage` returning object when using `WhatIf`
#### 0.0.10 - 2020.10.25
  - `Send-EmailMessage` - fix for Graph where attachments where not attached and nobody reported
  - `Send-EmailMessage` - updated error messages with tips what could be wrong
  - `Send-EmailMessage` - updated ErrorAction Stop in few places for those that prefer errors
  - `Send-EmailMessage` - added basic support for SendGrid with parameter `-SendGrid`
  - `Find-MXRecord` - updated with `DNSProvider` (`Cloudflare`/`Google`) for calls over HTTPS
  - `Find-SPFRecord` - updated with `DNSProvider` (`Cloudflare`/`Google`) for calls over HTTPS
  - `Find-DKIMRecord` - updated with `DNSProvider` (`Cloudflare`/`Google`) for calls over HTTPS
  - `Find-DMARCRecord` - updated with `DNSProvider` (`Cloudflare`/`Google`) for calls over HTTPS
  - `Find-DNSBL` - added, same options as above
  - `Resolve-DNSRequestRest` - Added just in case
#### 0.0.9 - 2020.08.11
  - DNS Records
    - Fixed `DNSServer` parameter usage [#5](https://github.com/EvotecIT/Mailozaurr/issues/5)
#### 0.0.8 - 2020.08.06
  - MS Graph API
    - Added `Get-MailFolder` - work in progress
    - Added `Get-MailMessage` - work in progress
    - Added `Save-MailMessage` - work in progress
    - Added check for attachments/message body less than 10 characters. - by andrew0wells [#3](https://github.com/EvotecIT/Mailozaurr/issues/3)
  - SMTP
    - Updated `Send-EmailMessage` error handling
#### 0.0.7 - 2020.08.04
  - More updates making it better toolkit
#### 0.0.6 - 2020.08.03
  - Public release
  - Added GraphAPI support for Send-EmailMessage
  - Added oAuth2 support for Send-EmailMessage
  - Added oAuth2 support for POP3
  - Added oAuth2 support for IMAP4
  - Fixed lots of stuff
#### 0.0.3 - 2020.07.26
  - Added `Test-EmailAddress`
  - Added `Connect-OAuthGoogle`
  - Added `Connect-OAuthO365`
  - Added `Resolve-DNSQuery`
#### 0.0.2 - 2020.07.25
  - Added `Find-MXRecord`
  - Added `Find-DMARCRecord`
  - Added `Find-DKIMRecord`
  - Added `Find-SPFRecord`
#### 0.0.1 - 2020.06.13
  - Initial release
