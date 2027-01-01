# Mailozaurr - Modern Email Toolkit for .NET and PowerShell

Mailozaurr is available as a NuGet package and as a PowerShell module from PSGallery.

NuGet Package

[![nuget downloads](https://img.shields.io/nuget/dt/Mailozaurr?label=nuget%20downloads)](https://www.nuget.org/packages/Mailozaurr)
[![nuget version](https://img.shields.io/nuget/v/Mailozaurr)](https://www.nuget.org/packages/Mailozaurr)

PowerShell Module

[![powershell gallery version](https://img.shields.io/powershellgallery/v/Mailozaurr.svg)](https://www.powershellgallery.com/packages/Mailozaurr)
[![powershell gallery preview](https://img.shields.io/powershellgallery/v/Mailozaurr.svg?label=powershell%20gallery%20preview&colorB=yellow&include_prereleases)](https://www.powershellgallery.com/packages/Mailozaurr)
[![powershell gallery platforms](https://img.shields.io/powershellgallery/p/Mailozaurr.svg)](https://www.powershellgallery.com/packages/Mailozaurr)
[![powershell gallery downloads](https://img.shields.io/powershellgallery/dt/Mailozaurr.svg)](https://www.powershellgallery.com/packages/Mailozaurr)

Project Information

[![build status](https://dev.azure.com/evotecpl/Mailozaurr/_apis/build/status/EvotecIT.Mailozaurr)](https://dev.azure.com/evotecpl/Mailozaurr/_build/results?buildId=latest)
[![top language](https://img.shields.io/github/languages/top/evotecit/Mailozaurr.svg)](https://github.com/EvotecIT/Mailozaurr)
[![license](https://img.shields.io/github/license/EvotecIT/Mailozaurr.svg)](https://github.com/EvotecIT/Mailozaurr)
[![code size](https://img.shields.io/github/languages/code-size/evotecit/Mailozaurr.svg)](https://github.com/EvotecIT/Mailozaurr)

Author and Social

[![Twitter follow](https://img.shields.io/twitter/follow/PrzemyslawKlys.svg?label=Twitter%20%40PrzemyslawKlys&style=social)](https://twitter.com/PrzemyslawKlys)
[![Blog](https://img.shields.io/badge/Blog-evotec.xyz-2A6496.svg)](https://evotec.xyz/hub)
[![LinkedIn](https://img.shields.io/badge/LinkedIn-pklys-0077B5.svg?logo=LinkedIn)](https://www.linkedin.com/in/pklys)
[![Discord](https://img.shields.io/discord/508328927853281280?style=flat-square&label=discord%20chat)](https://evo.yt/discord)

## What it's all about

Mailozaurr provides SMTP, POP3, IMAP, Microsoft Graph mail support, and mail-format tooling for PowerShell and .NET. Underneath it uses MimeKit and MailKit libraries written by Jeffrey Stedfast.

This repository has two branches:
- `v1-legacy`: old module generation, written in PowerShell and still maintained until V2 is finalized.
- `v2-speedygonzales`: current rewrite in C# with newer functionality and better performance.

In V2, some functionality was moved to dedicated projects:
- DNS features moved to [DnsClientX](https://github.com/EvotecIT/DnsClientX).
- SPF, DKIM, DMARC, and MX validation (except download-focused functionality) moved to [DomainDetective](https://github.com/EvotecIT/DomainDetective).

## SMTP failover and batch delivery

`Send-EmailMessage` accepts several SMTP hosts. `Failover` tries them in order;
`RoundRobin` advances the starting host for each message and `Random` chooses a
starting host at random. Transient connection, TLS, timeout and SMTP 4xx failures
can advance to another eligible host. Permanent SMTP rejections stop the message.

Reuse a delivery session across a batch to retain healthy connections and host
cooldowns, and dispose it when the batch finishes:

```powershell
$delivery = [Mailozaurr.SmtpDeliverySession]::new()
try {
    $mail = @{
        From = 'notifications@example.com'
        Server = 'relay-a.example.com', 'relay-b.example.com'
        Port = 587
        SecureSocketOptions = 'StartTls'
        Strategy = 'Failover'
        DeliverySession = $delivery
        RetryCount = 3
        CircuitBreakMinutes = 2
    }
    foreach ($recipient in 'first@example.com', 'second@example.com') {
        Send-EmailMessage @mail -To $recipient -Subject 'Notification' -Body 'Your notification'
    }
} finally {
    $delivery.Dispose()
}
```

Bare hosts inherit `Port` and `SecureSocketOptions`. Use endpoint URIs to override
them: `smtp+starttls://relay-a.example.com:587`, `smtps://relay-b.example.com:465`,
or `smtp://relay-c.example.com:25` for an explicitly unencrypted connection.
Existing single-host calls retain their behavior.

PowerShell's total attempt budget is the greater of the server count and
`RetryCount + 1`. The existing retry delay, exponential backoff, delay cap and
jitter settings apply across hosts. The default cooldown is two minutes;
`CircuitBreakMinutes = 0` disables it. When all hosts are cooling down, delivery
returns an explicit failure. Permanent rejections are never retried by this route,
including when `RetryAlways` is set. Invocation-specific protocol logging retains
host cooldowns but closes that invocation's logged connections after sending.

.NET callers use the same policy through `MailProfile.SmtpDelivery` and a
caller-owned session:

```csharp
using var delivery = new SmtpDeliverySession();
var handler = new SmtpMailSendHandler(new SmtpSessionFactory(), delivery);
var profile = new MailProfile {
    Id = "notifications",
    DisplayName = "Notifications",
    Kind = MailProfileKind.Smtp,
    DefaultSender = "notifications@example.com",
    Settings = new() { [MailProfileSettingsKeys.AuthenticationEnabled] = "false" },
    SmtpDelivery = new SmtpDeliveryOptions {
        Strategy = SmtpServerStrategy.Failover,
        MaxAttempts = 4,
        Servers = {
            new SmtpEndpoint { Server = "relay-a.example.com", Port = 587,
                SecureSocketOptions = MailKit.Security.SecureSocketOptions.StartTls },
            new SmtpEndpoint { Server = "relay-b.example.com", Port = 465,
                SecureSocketOptions = MailKit.Security.SecureSocketOptions.SslOnConnect }
        }
    }
};
var result = await handler.SendAsync(profile, new SendMessageRequest {
    Message = new DraftMessage {
        Subject = "Notification", TextBody = "Your notification",
        To = { new MessageRecipient { Address = "recipient@example.com" } }
    }
});
```

For authenticated profiles, use the existing username settings and protected
profile secret store with `SmtpSessionFactory(secretStore)`. Changing transport
or authentication settings closes previously cached connections before reuse.
The profile policy persists through the normal profile store. Multi-server
delivery returns failed attempts directly; it does not implicitly queue them.

Results include the final `Server` and `Port`, ordered `Attempts`, the final
failure reason and transient classification. A transport loss while sending can
leave acceptance unknown. That result has `DeliveryUnknown = true` and stops
automatic retries to avoid a duplicate; reconcile delivery before manually
resending. Successful acceptance is separate from arrival in the recipient's inbox.

## DKIM signing, unsubscribe headers and proxies

### DKIM

SMTP messages can be DKIM signed with an RSA key (1024 bits or more) or an Ed25519 key in PEM form. The signature is added after S/MIME or PGP processing and after the headers are set, using relaxed canonicalization. `From`, `To`, `Cc`, `Subject`, `Date`, `Message-Id`, `MIME-Version`, the content headers and the `List-Unsubscribe` headers are signed when present; `-DkimHeader` changes that list.

```powershell
Send-EmailMessage -Server 'smtp.example.com' -Port 587 -SecureSocketOptions StartTls -Credential $credential `
    -From 'news@example.com' -To 'reader@example.org' -Subject 'News' -Text 'Hello' `
    -DkimDomain 'example.com' -DkimSelector 'mail' -DkimPrivateKeyPath './dkim.private.pem' `
    -ListUnsubscribe 'mailto:unsubscribe@example.com', 'https://example.com/unsubscribe?id=123' `
    -ListUnsubscribeOneClick
```

`-DkimPrivateKey` accepts the PEM text itself, for keys that come from a secret store. A queued message is stored already signed, so the key is never written to the queue. In .NET, set `Smtp.Dkim` to a `DkimSigningOptions`.

DKIM signing applies to SMTP only. Graph, Gmail, SendGrid, Mailgun and Amazon SES sign with their own settings.

### List-Unsubscribe

`-ListUnsubscribe` takes `mailto:` and `https:` addresses. `-ListUnsubscribeOneClick` adds `List-Unsubscribe-Post` ([RFC 8058](https://www.rfc-editor.org/rfc/rfc8058)) and needs an `https:` address. The headers are also sent through Gmail, SendGrid, Mailgun and Amazon SES. Microsoft Graph accepts only `x-` custom headers, so `Send-EmailMessage` reports an error for Graph. In .NET, set `Smtp.ListUnsubscribe` to a `ListUnsubscribeOptions`.

### Proxies

SMTP, IMAP and POP3 connections can go through a SOCKS4, SOCKS4a, SOCKS5, HTTP or HTTPS proxy:

```powershell
Test-SmtpConnection -Server 'smtp.example.com' -Port 587 -Proxy 'socks5://proxy.example.com:1080'

Connect-IMAP -Server 'imap.example.com' -Credential $credential `
    -Proxy 'https://proxy.example.com:3128' -ProxyCredential $proxyCredential
```

`Connect-POP3` and `Send-EmailMessage` take the same two parameters. An `http://` proxy receives its password unencrypted, so use `https://` when the proxy needs one. Queued messages keep their proxy, with the password protected the same way as the queue's other secrets. In .NET, pass `MailProxyOptions.Parse(...)` to `Smtp.Proxy` or to a connection request.

## Core dependencies (V2)

- [MailKit](https://github.com/jstedfast/MailKit) - licensed MIT
- [MimeKit](https://github.com/jstedfast/MimeKit) - licensed MIT
- [OfficeIMO.Email](https://github.com/EvotecIT/OfficeIMO) - licensed MIT
- [OfficeIMO.Email.Html](https://github.com/EvotecIT/OfficeIMO) - licensed MIT; safe body projection and local HTML copies

For OAuth2 support, Mailozaurr also bundles:

- [Microsoft.Identity.Client](https://www.nuget.org/packages/Microsoft.Identity.Client/)
- [Google.Apis](https://www.nuget.org/packages/Google.Apis)
- [Google.Apis.Core](https://www.nuget.org/packages/Google.Apis.Core)
- [Google.Apis.Auth](https://www.nuget.org/packages/Google.Apis.Auth)

## Choosing a .NET package (3.0 and later)

Install `Mailozaurr` when the application needs the complete Mailozaurr library surface. It contains the reusable profile, routing, draft, queue, and message-action workflows and brings the four implementation packages together without adding CLI, MCP, PowerShell, or OfficeIMO.Security hosting dependencies:

```shell
dotnet add package Mailozaurr
```

Applications with a narrower job can avoid unrelated provider stacks:

| Use case | Package | What it avoids |
| --- | --- | --- |
| SMTP, IMAP, POP3, MIME, SendGrid, Mailgun, or SES | `Mailozaurr.Internet` | Microsoft and Google auth; OfficeIMO |
| Microsoft Graph mail | `Mailozaurr.MicrosoftGraph` | Google auth; OfficeIMO |
| Gmail API mail | `Mailozaurr.Gmail` | Microsoft auth; OfficeIMO |
| Local messages, archives, attachments, HTML copies, and `MimeMessage` interoperability | `Mailozaurr.Artifacts` | Internet protocols and provider auth |
| Local email and Outlook artifacts without MimeKit | `OfficeIMO.Email` | Every Mailozaurr package |

Graph and Gmail depend on `Mailozaurr.Internet`, so those packages also include the common MIME and protocol foundation. `Mailozaurr.Artifacts` is independent of Internet and depends on MimeKit, OfficeIMO.Email, and OfficeIMO.Email.Html. The HTML bridge brings OfficeIMO.Html and OfficeIMO.Html.Rtf for body parsing, safe projection, and embedded resource handling. Add `OfficeIMO.Security` explicitly in C# when artifact verification or decryption needs its concrete provider.

The PowerShell module remains one batteries-included installation. It consumes the complete `Mailozaurr` package and includes OfficeIMO.Security; PowerShell users do not select NuGet leaves.

## Read messages, save attachments, and export copies

Use the same message flow for local email files and supported offline archives:

```powershell
$mail = Get-MailMessage './Archive.pst' -SubjectContains 'invoice' -First 1
$mail.TextBody
$mail | Get-MailAttachment -FileName '*.pdf', '*.xlsx'
$mail | Save-MailAttachment './Extracted' -FileName '*.pdf' -PassThru
$mail | Get-MailAttachment -InlineOnly -ContentType 'image/*' |
    Save-MailAttachment './Images' -PassThru
$mail | Export-MailFile './Invoice.html' -IncludeAttachments -PassThru
$mail | Export-MailFile './Invoice.eml' -AllowLoss
```

`Get-MailMessage` closes its reader before returning bodies and attachment metadata. Saving or exporting reopens the unchanged source for the operation; the view remains usable afterward. `Path` accepts files and wildcard patterns. `Folder` accepts an exact store folder path or unique name; `Recurse` includes descendants. `Since` is inclusive and `Before` exclusive, using received date with sent-date fallback. `First` defaults to 1,000 and limits matches across all paths in source order. `MaxItemsScanned` bounds summaries examined per source and warns when the search stops at its limit.

Attachment saving creates one folder per message. `Flatten` puts source-specific filenames into one directory. Filenames are portable and existing files are never overwritten; `PassThru` returns the saved path, original filename, SHA-256, byte count, and message provenance. Ordinary and inline attachments are both included unless filtered. Extraction defaults allow 1,000 attachments, 64 MiB per file, and 256 MiB per operation; unavailable content and failures are reported.

HTML export uses the safe OfficeIMO.Email.Html projection, saves embedded resources, and rewrites supported image and CSS references without downloading remote resources. `IncludeAttachments` adds saved regular files and links. Keep the generated `.assets-<id>` directory alongside the HTML; `Force` creates a fresh resource directory when replacing HTML, retaining earlier resources. Native conversions block unrepresentable metadata by default; `AllowLoss` reports permitted losses as warnings without bypassing integrity restrictions.

For batches or several queries over the same archive:

```powershell
Invoke-MailStore './Archive.pst' {
    param($store)
    $invoices = $store | Get-MailMessage -SubjectContains 'invoice' -First 25
    $contracts = $store | Get-MailMessage -SubjectContains 'contract' -First 25
    $invoices | Save-MailAttachment './Invoices' -FileName '*.pdf'
    $contracts | Export-MailFile -OutputDirectory './Contracts' -Format Html
}
```

The scope reuses a reader for queries and closes it even when the block throws. Payload operations still reopen the source independently, and returned message views remain usable after the scope closes. An OST is an offline cache: inspect `ContentAvailability`, and expect errors if payloads are missing. The reader supports PST-compatible OST data and cannot fetch uncached content. Work from an offline source copy.

## Sending an existing message

`Send-EmailMessage` sends a message that already exists over any of its transports. Pipe it in, or pass it to `-Message` (an alias of `-Content`):

```powershell
$smtp = @{ Server = 'smtp.example.com'; Port = 587; SecureSocketOptions = 'StartTls'; Credential = $credential }

# EML, MSG, OFT and TNEF files go to the recipients they contain
Send-EmailMessage @smtp -Message '.\invoice.eml'

# Every message in a folder, to somebody else
Get-ChildItem '.\Outbox' -Filter *.msg | Send-EmailMessage @smtp -To 'archive@example.com'

# A reply to a message on disk
$mail = Import-MailFile '.\question.eml'
$me = [OfficeIMO.Email.EmailAddress]::new('support@example.com', 'Support')
try {
    $mail.OfficeDocument.Reply($me, 'It is fixed now.') | Send-EmailMessage @smtp
} finally {
    $mail.Dispose()
}
```

OfficeIMO `EmailDocument` objects, MimeKit `MimeMessage` objects and messages returned by the mailbox cmdlets work the same way.

- **What is kept:** bodies, attachments, inline images, calendar parts, signed and encrypted content, Date and Message-ID. A message without a Message-ID or Date gets one.
- **What is removed:** headers of an earlier delivery or draft, such as `Received`, `Return-Path`, `Resent-*` and `X-Unsent`. Bcc recipients get the message, but the others don't see them.
- **What can be changed:** `-From`, `-To`, `-Cc`, `-Bcc`, `-ReplyTo`, `-Subject`, `-Priority`, `-Headers` and `-ListUnsubscribe`. `-To` replaces every recipient of the message; `-Cc` and `-Bcc` alone replace only their own field. Body, attachment and encryption parameters are refused.
- **Signed or encrypted messages** accept other recipients only, so nothing changes them without notice.
- **A received message** keeps its author in From. Many servers accept only your own address there; use `-From` to send it as yourself.

| Transport | Complete message |
| --- | --- |
| SMTP, Gmail API, Amazon SES, Mailgun | Sent as MIME |
| Microsoft Graph (`-Graph`, `-MgGraphRequest`) | Sent as MIME up to about 3 MB, always saved to Sent Items. Larger messages are refused |
| JMAP (`Send-JMAPEmail -Message`) | Imported and submitted as MIME |
| SendGrid | Converted to its JSON format. Signed, encrypted, calendar and other parts it can't express are refused with their names, and so are text attachments that need their charset |

A message that can't be sent complete writes an error and isn't sent; the rest of the pipeline continues. `-WhatIf`, the retry queue, failover and logging work as for other messages. The CLI has `mailozaurr send --message-file`, the MCP server `mail_send_file`, and .NET code sets `SendMessageRequest.PreparedMessage`:

```csharp
await application.Send.SendAsync(new SendMessageRequest {
    ProfileId = "work-smtp",
    PreparedMessage = PreparedMailFile.Load("invoice.eml")
});
```

## Lower-level EML, MSG, OFT, and TNEF files

Mailozaurr keeps transport, mailbox access, MimeKit message composition, PGP, DKIM signing, and outbound S/MIME workflows. OfficeIMO.Email owns local EML, MSG, OFT, and TNEF artifact reading, writing, and projection, including typed Outlook items, RTF-backed bodies, embedded items, retained MAPI properties, and bounded S/MIME verification through OfficeIMO.Security.

PowerShell callers can import EML, MSG, OFT, and TNEF files through the same command. The returned message owns its OfficeIMO document, so dispose it when the projection is no longer needed:

```powershell
$mail = Import-MailFile './message.msg'
try {
    $mail.Subject
    $mail.OutlookItemKind
    $mail.OfficeDocument.Contact
    $mail.Diagnostics
} finally {
    $mail.Dispose()
}
```

Exporting uses the destination extension, so the same pipeline converts in either direction:

```powershell
Import-MailFile './message.msg' | Export-MailFile './message.eml'
Import-MailFile './message.eml' | Export-MailFile './message.msg'
```

Ordinary Outlook messages convert to EML as they are. EML has no place for some Outlook data, such as follow-up flags, votes or the mark that you replied, and converting stops with an error when a message has any. Add `-AllowLoss` to write the message without it.

`Export-MailFile` consumes and disposes each input message after an attempted export, including when conversion reports an error. Previewed or rejected operations such as `-WhatIf` or an existing destination without `-Force` leave the message open. Add `-KeepInputOpen` when a retained `$mail` variable must remain usable after export. Add `-Force` to replace an existing destination or `-PassThru` to return its `FileInfo`. Use `-IncludeHeaders` when merged headers are needed, `-ExcludeAttachments` for message metadata only, or `-ExcludeAttachmentContent` to retain attachment names and sizes without loading decoded bytes. EML input also exposes its native `MimeMessage`; MSG input can produce one with `$mail.ToMimeMessage()` when it needs to enter a Mailozaurr cryptography workflow. To send a file, see [Sending an existing message](#sending-an-existing-message).

The direction-specific conversion commands remain available for scripts that write batches to an output folder:

```powershell
ConvertFrom-EmlToMsg -InputPath './message.eml' -OutputFolder './converted'
ConvertFrom-MsgToEml -InputPath './message.msg' -OutputFolder './converted' -AllowLoss
```

Both return one result per file. A file that could not be converted has `Status` set to `False` and also writes an error, so `-ErrorAction Stop` stops the script.

The .NET API follows the same load/save shape:

```csharp
using Mailozaurr;

using MailFileMessage mail = MailFileMessage.Load("message.msg");
Console.WriteLine(mail.Subject);

await mail.SaveAsync("message.eml");
```

`MailFileMessage.Load` and `Import-MailFile` fail clearly on error diagnostics. Use `MailFileReader` when custom projection options or recovery from a partially readable artifact are needed; check `message.HasErrors` and `message.Diagnostics` before accepting it. A file that exceeds a reader limit or holds no message throws `InvalidDataException` with the diagnostic code. Disposing the message releases any temporary file-backed attachment content retained by OfficeIMO. The older `EmailMessage` conversion methods remain available for compatibility and batch conversion. A separate `Mailozaurr.Msg` package is no longer required.

## PST, OST, OLM, Mbox, EMLX, and mailbox directories

Mailozaurr exposes OfficeIMO.Email's offline store workflows without maintaining a second archive engine. `Import-MailData` detects PST, supported PST-compatible OST data, Outlook for Mac OLM, Mbox, EMLX, Maildir, Apple Mail trees, and directories containing EML files. The returned object owns the open store session, so close it when the workflow is complete:

```powershell
$data = Import-MailData './offline.ost'
try {
    $data.Kind
    $data.Store.Format

    $folders = $data | Get-MailStoreFolder
    $messages = $data | Search-MailStore -SubjectContains 'invoice' -MaxResults 50
    $content = $data | Search-MailStore -Term 'renewal','contract' -ResultsOnly

    $batch = $data | Search-MailStore -Term 'project' -MaxItemsScanned 100
    if (-not $batch.IsComplete) {
        $nextBatch = $data | Search-MailStore -Term 'project' -MaxItemsScanned 100 -ResumeFrom $batch.NextCheckpoint
    }

    $data | Test-MailStore -VerifyStructuralIntegrity
    Export-MailStore -InputObject $data -OutputPath './exported-mail' -Format Eml
} finally {
    $data | Close-MailData
}
```

`Get-MailStoreItem` returns lightweight references by default. Add `-Read` to project selected content while the store remains open, and use `-Parts` when only metadata, bodies, recipients, or attachment metadata is needed.

.NET consumers use the same native OfficeIMO owner directly; installing Mailozaurr brings the matching OfficeIMO.Email dependency:

```csharp
using OfficeIMO.Email.Data;
using OfficeIMO.Email.Store;

using EmailDataArtifact data = EmailDataArtifact.Open("offline.ost");
EmailStore store = data.Store ?? throw new InvalidDataException("Not a mail store.");
foreach (EmailStoreFolderInfo folder in store.Folders) {
    Console.WriteLine($"{folder.Name}: {folder.ItemCount}");
}
```

Store exports support EML, MSG, OFT, TNEF, Mbox, Maildir, and EMLX. Without `-AllowLoss`, directory exports skip messages whose metadata the format cannot hold, and an Mbox file is written only when every selected message can be kept complete. Conversion and merge commands create new Unicode PST files, leave every source read-only, and retain OfficeIMO's verification and diagnostic reports:

```powershell
ConvertTo-MailPst './offline.ost' './portable.pst'
Merge-MailStore './old.pst','./portable.pst' './combined.pst'
```

Add `-SplitSizeMB` to write numbered parts (`portable.part001.pst`, `portable.part002.pst`, ...) instead of one large file. Each part is verified against the source before it is committed:

```powershell
ConvertTo-MailPst './archive.pst' './portable.pst' -SplitSizeMB 2048
```

### Export an Exchange Online mailbox to PST

`Export-GraphMailboxToPst` reads a mailbox through Microsoft Graph and streams each message straight into a new Unicode PST, keeping the folder hierarchy. Nothing is staged on disk, and the mailbox is only read:

```powershell
Connect-EmailGraph -ClientId $clientId -CertificatePath './app.pfx' -CertificatePassword $pfxPassword -DirectoryId $tenantId
Export-GraphMailboxToPst -Identity 'user@contoso.com' -OutputPath 'C:\Export' -SplitSizeMB 5120 -IncludeContacts -IncludeCalendar -IncludeTasks
```

The report lists items written, skipped and failed, and the size and SHA-256 hash of every part. `-IncludeFolder`, `-ExcludeFolder`, `-StartDate` and `-EndDate` narrow the export. An interrupted export continues from its checkpoint when you run the same command with `-Resume`. Mail is always exported; contacts, calendar events and Microsoft To Do tasks are written as typed Outlook items when you ask for them. Recurring events keep their pattern, but modified or cancelled occurrences of a series are not carried and are listed in the report. `Get-Help Export-GraphMailboxToPst -Full` lists the Graph permissions each option needs.

Both write commands accept `-StoreReaderOptions` for custom safety bounds and password-protected PST input. `Merge-MailStore` accepts one shared options object or one object per input path, so archives with different passwords or limits remain explicit.

### Move old mail into a mailbox

`Copy-MailToMailbox` uploads PST, OST, mbox, Maildir, EML and MSG files into an IMAP or Gmail mailbox with their folders, dates and read state. EML and mbox messages keep their bytes, so signatures stay valid. A journal lets an interrupted upload continue without duplicates:

```powershell
$imap = Connect-IMAP -Server 'imap.example.com' -Port 993 -Options SslOnConnect -Credential $credential
Copy-MailToMailbox -Path 'C:\Mail\archive.pst' -Client $imap -WhatIf    # shows folders and counts
Copy-MailToMailbox -Path 'C:\Mail\archive.pst' -Client $imap -TargetFolder 'Old mail'
```

See [Move old mail into a mailbox](Docs/Move-Old-Mail.md) for Microsoft 365, Gmail and what each server keeps.

Use `-Flatten` for directory exports when preserving a deep archive hierarchy would exceed the host's path limit, especially under Windows PowerShell 5.1.

OST input is read-only: Mailozaurr does not pretend to reconstruct server-only content or write an OST. OfficeIMO.Email also provides Unicode PST mutation, recovery export, compaction, splitting, associated Outlook data, reminder queues, and category/view/rule inspection. PowerShell callers can use those specialized APIs through the native `$data.Store` session; Mailozaurr does not duplicate their implementation.

`Import-MailData` is also the discovery entry point for standalone ICS and VCF files and Outlook Offline Address Book data. It returns the native OfficeIMO owner through `Calendar`, `Contact`, or `AddressBook`, preserving the complete API instead of projecting a smaller Mailozaurr copy.

The PowerShell module also offers direct read-only entry points for OfficeIMO.Email analysis:

| Command | Result |
| --- | --- |
| `Get-MailSemanticFingerprint` | Versioned semantic digest for grouping likely duplicates |
| `Compare-MailDataSemantic` | Native difference report for two imported emails |
| `Get-MailStoreConversation` | Bounded conversation graph with link confidence |
| `Get-MailStoreMaintenancePlan` | Source-bound validation and recovery recommendations |
| `Search-MailAddressBook` | Bounded OAB search report with a resume checkpoint |

```powershell
$source = Import-MailData './source.eml' -UseStreamingEmailReader
$copy = Import-MailData './copy.eml' -UseStreamingEmailReader
try {
    $source | Get-MailSemanticFingerprint
    $source | Compare-MailDataSemantic -ReferenceObject $copy
} finally {
    $source, $copy | Close-MailData
}
```

For duplicate grouping, compare fingerprints produced with the same schema version, algorithm, profile, and options. Use keyed `EmailSemanticComparisonOptions` before persisting fingerprints of private mail. Keep imported results open until comparison completes.

```powershell
$store = Import-MailData './archive.pst'
try {
    $store | Get-MailStoreConversation
    $store | Get-MailStoreMaintenancePlan -MaxItems 50000
} finally {
    $store | Close-MailData
}

$directory = Import-MailData './directory.oab'
try {
    $batch = $directory | Search-MailAddressBook -Term 'Ada' -MaxEntriesScanned 1000
    if ($batch.NextCheckpoint) {
        $directory | Search-MailAddressBook -Term 'Ada' -MaxEntriesScanned 1000 -ResumeFrom $batch.NextCheckpoint
    }
} finally {
    $directory | Close-MailData
}
```

## Architecture notes

- [Platform Architecture](Docs/Platform-Architecture.md) - layering and reuse rules for future library, PowerShell, CLI, MCP, and GUI work
- [Configuration and Usage](Docs/Configuration-and-Usage.md) - profile model, PowerShell setup, provider guidance, CLI recipes, and MCP usage
- [Library roadmap](ROADMAP.md) - prioritized improvements and the evidence required before adding them

## Additional surfaces

Mailozaurr is no longer only a library and PowerShell module. The repository now also contains shared application-layer work and headless surfaces for broader automation scenarios:

- `.NET library` for direct application and service integration
- `PowerShell module` for administrators and automation users
- `mailozaurr` executable for cross-platform CLI workflows
- `mailozaurr mcp serve` for MCP-based integrations

CLI and MCP are intended to sit on top of shared Mailozaurr services instead of duplicating mailbox, draft, queue, send, and message-action behavior independently.

Windows PowerShell 5.1 and PowerShell 7.6 or later can use that same profile layer through `Get/New/Set/Remove/Test-MailProfile`, protected `Set/Remove-MailProfileSecret`, and native JMAP discovery, mailbox, email, change, thread, identity, and sending cmdlets. See [Configuration and Usage](Docs/Configuration-and-Usage.md#powershell-profile-and-jmap-usage) for a secure setup example.

If you want the placement rules and longer-term cross-surface direction, see [Platform Architecture](Docs/Platform-Architecture.md).
If you want practical profile setup and usage guidance for CLI and MCP, see [Configuration and Usage](Docs/Configuration-and-Usage.md).

## CLI and MCP usage

The repository now includes a cross-platform `mailozaurr` executable and an MCP server hosted by that same executable.

The CLI is published on NuGet as [`Mailozaurr.Cli`](https://www.nuget.org/packages/Mailozaurr.Cli).

To run it from a checkout and see the current command surface:

```powershell
dotnet run --project Sources/Mailozaurr.Cli -- --help
```

After building, the executable is available at:

- `Sources/Mailozaurr.Cli/bin/Debug/net10.0/mailozaurr.exe` on Windows
- `Sources/Mailozaurr.Cli/bin/Debug/net10.0/mailozaurr` on macOS/Linux

### CLI command groups

The executable currently supports:

- `profile ...` for profile creation, bootstrap, login, auth refresh, readiness checks, summaries, validation, and secret management
- `draft ...` for saving, listing, exporting, importing, and deleting reusable drafts
- `send ...` for sending from a stored draft, a draft file, a complete message file, or direct command-line fields
- `queue ...` for viewing and processing queued outbound messages
- `mail ...` for folders, folder aliases, search, message retrieval, attachment export, mailbox actions, previews, and reusable action-plan batches
- `provider ...` for Graph, Gmail, and JMAP provider-native operations
- `mcp serve` for exposing the same shared services as MCP tools over stdio

Most list and inspection commands support `--json`, which makes the executable useful in scripts, CI, and other automation surfaces.

### CLI examples

Create a profile and inspect it:

```powershell
mailozaurr profile create --profile work-imap --kind imap --name "Work IMAP" `
  --setting server=imap.example.com --setting port=993 --json

$env:MAILOZAURR_IMAP_PASSWORD = '<password>'
mailozaurr profile set-secret --profile work-imap --name password `
  --value-env MAILOZAURR_IMAP_PASSWORD --json
Remove-Item Env:MAILOZAURR_IMAP_PASSWORD

mailozaurr profile summary --profile work-imap --json
mailozaurr profile test --profile work-imap --scope mailbox --json
```

Connection-test JSON includes ordered, timed stages for profile resolution, session acquisition, and the requested provider probe. Typed `Evidence` reports non-secret protocol capabilities, authenticated identity, permission provenance, mailbox counts/cursors, and non-destructive send readiness when those facts are actually observable. Graph identity is verified with a live users-endpoint request; Gmail identity and mailbox totals come from `users.getProfile`; opaque permissions remain explicitly unavailable instead of being guessed. POP3 profiles participate in the same application surface with a virtual `INBOX` and normalized `uid:` message identifiers (falling back to a content-verified `hash:<sha256>:<occurrence>` identity when UIDL is unavailable).

Search and inspect mail:

```powershell
mailozaurr mail folders --profile work-imap --compact --json
mailozaurr mail search --profile work-imap --folder Inbox --query Invoice --compact --json
mailozaurr mail get --profile work-imap --folder Inbox --message-id 123 --compact --json
mailozaurr mail attachments --profile work-imap --folder Inbox --message-id 123 --json
mailozaurr mail save-attachments --profile work-imap --folder Inbox --message-id 123 --path C:\Temp\Attachments --json
```

When `--path` names a directory, saved files keep a readable prefix and add a deterministic SHA-256 identity suffix from the exact provider filename plus the profile, mailbox, folder, message, and provider/per-part identity. This prevents distinct remote names, repeated same-name parts, and cross-message batch saves from overwriting one another after path removal, character replacement, or case folding. An explicit file path is used unchanged.

Archive a selected inventory of provider messages as exact EML bytes:

```powershell
# One provider message ID per line; retain this file to resume the same snapshot.
mailozaurr mail archive-eml --profile work-imap --folder Inbox `
  --ids-file ./inbox-ids.txt --path ./inbox-archive --json
```

The archive records the selected IDs, profile identity, and verified provider mailbox scope, writes EML files in `eml/`, and keeps per-message SHA-256 records in `.mailozaurr-archive/`. Repeating the command with the same inventory verifies each retained file before skipping it, retries missing or altered files, and reports failed IDs. IMAP resumes bind to the authenticated server account, resolved folder, and folder UIDVALIDITY. POP3 resumes bind to the authenticated server account. Password and OAuth token rotation therefore preserve a valid resume when the authenticated account remains the same, while a server, user, folder epoch, or provider identity change stops the archive. Graph and Gmail verify the selected mailbox through their identity endpoints; if that lookup is denied or the identity changes, the archive stops. Equivalent mailbox and folder aliases do not invalidate the archive. The command accepts more than 1,000 IDs by processing bounded export batches while reusing the verified remote identity for the retained session. The ID file is the caller's selected inventory; this command does not discover every message in a mailbox. IMAP retrieves messages in bounded partial fetches. MailKit buffers each POP3 message before returning its stream, with transfer progress enforcing the configured size limit. Graph and Gmail provider APIs currently return buffered MIME payloads.

Draft, send, and queue mail:

```powershell
mailozaurr draft save --draft weekly-update --name "Weekly update" --profile work-smtp `
  --to team@example.com --subject "Weekly update" --text "Status attached." --json

mailozaurr send --draft weekly-update --json
mailozaurr send --profile work-smtp --message-file ./invoice.eml --json
mailozaurr queue list --compact --json
mailozaurr queue process --json
```

Send commands attempt immediate delivery by default. Add `--queue-on-failure` when a failed immediate attempt should be persisted for later processing.

Queue processing records provider acceptance before removing the pending item. If removal fails, the next run retries local cleanup without sending the message again. `Send-EmailPendingMessage -ProcessAll` and a selected `-MessageId` can bypass the retry schedule, but they respect an active processing lease. If the provider accepts a message and both recording that acceptance and removing the item fail, delivery is indeterminate; inspect the provider before retrying it manually.

The .NET `Smtp.SendAsync` result reports SMTP acceptance through `Status` and `DeliveryAccepted`, the confirmed envelope recipients through `AcceptedRecipients`, explicit rejections through `RejectedRecipients`, and the final server response through `ResponseText`. Profile delivery results retain the same evidence. Acceptance confirms that the SMTP server accepted the message; it does not confirm arrival in the recipient's inbox. Recipient rejection keeps the default fail-fast policy; it does not silently enable partial delivery.

An interrupted submission can leave acceptance unknown, over SMTP and with Microsoft Graph, Gmail, SendGrid, Mailgun and Amazon SES. `DeliveryUnknown` stops direct retries and queue-on-failure even when `RetryAlways` is enabled. Queued attempts persist a hold before submission; `DeliveryUnknownAt` retains that hold if confirmation is lost. Later workers, selected-message processing, and `ProcessAll` leave held records untouched until delivery has been reconciled. Cancellation during submission propagates as cancellation and retains the queue hold. Cancellation before submission does not consume a delivery attempt. Inspect the server's delivery evidence before explicitly clearing a hold or submitting a replacement.

Queue list/get results expose `DeliveryUnknownAt`; compact results mark held messages as not due and describe the reconciliation requirement.

Custom SMTP queue senders signal an uncertain submission by throwing `SmtpDeliveryUnknownException`, including when cancellation interrupts confirmation. Use the original exception for failures known to occur before submission so those failures can retain the normal retry behavior.

A failed sent-log write, queue acknowledgement, or webhook notification appears in `PostSendErrors` and does not trigger another SMTP send. `Smtp.ProcessPendingMessagesAsync` uses the shared queue processor's leases and acceptance markers and processes SMTP records only. S/MIME signing uses SHA-256. MailKit/MimeKit 5 expose new request, capability, and assembly contracts; C# consumers using their types should follow the upstream [MailKit](https://github.com/jstedfast/MailKit/blob/master/PortingGuide.md) and [MimeKit](https://github.com/jstedfast/MimeKit/blob/master/PortingGuide.md) porting guides when rebuilding.

SMTP acceptance is captured before `MessageSent` notifications run. A failing completion handler preserves acceptance and reports its failure through `SmtpResult.PostSendErrors` and normalized `SendResult.PostSendErrors`. Queue observers can inspect the pending record's `PostSendErrors` in `IPendingMessageProcessorObserver.MessageSent`.

When upgrading workers that share a pending-message log, let in-flight sends finish, then stop every queue processor, including scheduled and forced PowerShell runs, before updating them. Restart processing after all workers use the new version; existing queued records remain readable. Forced retries can process pre-upgrade scheduled records immediately after restart. Do not run an older worker against a log written by the new version: older compaction can discard acceptance and lease markers, and older forced retries can ignore active leases. An older worker can't read the password of a newly queued SMTP message. It sends nothing, but can remove the message from the queue after its retry limit.

The password in a queued SMTP message only works with the server, port, user name, TLS, certificate and proxy settings it was queued with. When somebody changes them in the queue, nothing connects, and the message stays in the queue with a warning until the settings are restored. This helps when other people or programs can write to the queue folder. It does not help against a program that runs as the same user, which can read the password anyway, and it does not protect the message or its recipients. SMTP messages queued by an earlier version are still sent, with a warning, because their passwords don't have this protection. Senders of your own read the password with `PendingMessageRecord.UnprotectPassword`.

Preview and execute mailbox actions:

```powershell
mailozaurr mail preview-delete --profile work-imap --folder Inbox --message-id 123 --json
mailozaurr mail delete --profile work-imap --folder Inbox --message-id 123 --confirm-token <token> --json

mailozaurr mail preview-move --profile work-imap --folder Inbox --message-id 123 --target-folder Archive --json
mailozaurr mail move --profile work-imap --folder Inbox --message-id 123 --target-folder Archive --confirm-token <token> --json
```

### MCP server usage

Mailozaurr can also run as an MCP server over stdio:

```powershell
mailozaurr mcp serve
```

The MCP surface is built on top of the same shared services as the CLI. Current tool areas include:

- profile and auth management
- folder and folder-alias discovery
- mail search, get, batch get, and attachment save
- draft, send, and queue operations
- mailbox action preview and execution
- action-plan import/export, execution, and stored batch management

A minimal MCP client entry typically points to the executable and passes `mcp serve` as arguments:

```json
{
  "command": "mailozaurr",
  "args": ["mcp", "serve"]
}
```

If your client prefers an absolute path, point it to the built executable instead.

### Skills and MCP

Skills are a good fit on top of the MCP server, but they are not a replacement for the server itself.

- `mailozaurr mcp serve` provides the actual mailbox and send tools
- skills provide workflow guidance, safety rules, and task-specific behavior for an MCP client or agent

In practice, that means Mailozaurr should own the reusable mailbox, queue, send, and action logic, while skills can teach an agent how to use those tools safely and consistently.

This started with a single goal to replace `Send-MailMessage` which is deprecated/obsolete with something more modern, but since MailKit and MimeKit have lots of options why not build on that? To move existing scripts, see [Moving from Send-MailMessage](Docs/Send-MailMessage-Migration.md).

## Support This Project

If you find this project helpful, please consider supporting its development.
Your sponsorship will help the maintainers dedicate more time to maintenance and new feature development for everyone.

It takes a lot of time and effort to create and maintain this project.
By becoming a sponsor, you can help ensure that it stays free and accessible to everyone who needs it.

To become a sponsor, you can choose from the following options:

 - [Become a sponsor via GitHub Sponsors :heart:](https://github.com/sponsors/PrzemyslawKlys)
 - [Become a sponsor via PayPal :heart:](https://paypal.me/PrzemyslawKlys)

Your sponsorship is completely optional and not required for using this project.
We want this project to remain open-source and available for anyone to use for free,
regardless of whether they choose to sponsor it or not.

If you work for a company that uses our .NET libraries or PowerShell Modules,
please consider asking your manager or marketing team if your company would be interested in supporting this project.
Your company's support can help us continue to maintain and improve this project for the benefit of everyone.

Thank you for considering supporting this project!

## Building project for local use
To build a project and play with the sources you need to:

```powershell
Install-Module PSPublishModule -Force -Verbose
```

Once the module is installed - go to Build folder and run: `Manage-Mailozaurr.ps1`.
This will make sure the project has required libraries.

## Features

- Send Email (`Send-EmailMessage`) using:
  - [x] SMTP with standard password
  - [x] SMTP with oAuth2 Office 365
  - [x] SMTP with oAuth2 Google Mail
  - [x] SMTP with SendGrid
  - [x] SendGrid API
  - [x] Amazon SES API
  - [x] Office 365 Graph API
  - [x] Existing EML, MSG, OFT and TNEF messages ([details](#sending-an-existing-message))
  - [x] PGP/MIME encryption and signature verification
  - [x] DKIM signing for SMTP, `List-Unsubscribe` headers, and SOCKS or HTTP(S) proxies ([details](#dkim-signing-unsubscribe-headers-and-proxies))
  - Optional retry logic for `Send-EmailMessage` via `-RetryCount`, `-RetryDelayMilliseconds`, `-RetryDelayBackoff` and `-RetryAlways`. Sending stops when delivery is uncertain, even with `-RetryAlways`.
  - Optional SMTP connection pooling via `-UseConnectionPool` and `-ConnectionPoolSize` for faster repeated sends. Use `Clear-SmtpConnectionPool` to reset the pool and `Test-SmtpConnection` to check if your server keeps connections open.
  - Pooled connections are partitioned by account, credential fingerprint, authentication mode, TLS mode, certificate callback, revocation policy, and local domain. Message content belongs to the current caller. Connections with a caller-owned protocol logger are kept outside the pool. .NET callers use `ConnectAndAuthenticateAsync`, or call `ConfigureAuthentication` before a separate `Connect` and `Authenticate`, to reuse authenticated connections. PowerShell supplies that context automatically.
- POP3
  - [x] Connect to POP3
  - [x] Get POP3 Emails
  - [x] Save POP3 Emails
  - [x] Delete POP3 Messages with `Get-POP3Message -Delete`
  - [x] Wait for new POP3 messages with the `Wait-POP3Message` cmdlet supporting `-Until`, `-StopOnMatch` and `-TimeoutSeconds`
  - [x] Search POP3 mailboxes with `Search-POP3Mailbox` returning messages (use `-Count` to limit results)
- IMAP
  - [x] Connect to IMAP
  - [x] Get IMAP Folder
  - [x] List IMAP root folders with `Get-IMAPFolder -Root`
  - [x] Get IMAP Messages
  - [x] Delete IMAP Messages with `Get-IMAPMessage -Delete`
  - [x] Listen for new IMAP messages via `ImapIdleListener`
  - [x] Wait for new IMAP messages with the `Wait-IMAPMessage` cmdlet supporting `-Until`, `-StopOnMatch` and `-TimeoutSeconds`
  - [x] Search IMAP mailboxes with `Search-IMAPMailbox` returning messages (use `-Count` to limit results)
  - Targeted delete and fallback move operations expunge only the selected UIDs. Servers without UID-scoped expunge leave those messages marked `Deleted`; unrelated deleted messages are preserved. Custom .NET folder adapters can implement `IImapUidExpungeFolder` to support scoped expunge. `ImapDeleteResult.Expunged` reports whether expunge completed.
- Office 365 Graph API
  - [x] Get Mail Folders via `Get-EmailGraphFolder` with `-Connection` or `-MgGraphRequest`
  - [x] Get Mail Messages
  - [x] Save Mail Messages
  - [x] Mark messages read or unread with `Set-GraphMessage`
  - [x] Wait for new Graph messages with the `Wait-GraphMessage` cmdlet
  - [x] Read and set automatic replies (out of office) with `Get-GraphAutomaticReply` and `Set-GraphAutomaticReply`
  - [x] US Government (GCC High, DoD) and China clouds with [`-Cloud`](Docs/OAuthFlows.md#us-government-and-china-clouds)
  - [x] Search Graph mailboxes with `Search-GraphMailbox` returning message info (use `-Count` to limit results)
  - [x] Message cmdlets output friendly wrappers exposing From, To, Subject, Date and body text
- Pipeline input is supported for Graph connection objects when retrieving
  folders or messages:

```powershell
$graph = Connect-EmailGraph -Credential $cred
$graph | Get-EmailGraphFolder -UserPrincipalName 'user@example.com'
$graph | Get-EmailGraphMessage -UserPrincipalName 'user@example.com' -Limit 10 |
    Save-GraphMessage -Path 'C:\Archive'
```
- DNS and email validation functionality is now provided by [DomainDetective](https://github.com/EvotecIT/DomainDetective)
- [x] Convert between EML and MSG message formats

### Authenticating to IMAP and POP3

Both `Connect-IMAP` and `Connect-POP3` support a variety of sign-in methods. You can use plain credentials, pass a `PSCredential` object, or supply an OAuth token.

```powershell
# Username and password
$imap = Connect-IMAP -Server 'imap.example.com' -UserName 'user@example.com' -Password 'p@ssword'

# Credential object
$cred = Get-Credential
$pop3 = Connect-POP3 -Server 'pop.example.com' -Credential $cred

# OAuth2 token with a SecureString client secret
$googleClientSecret = Read-Host 'Google client secret' -AsSecureString
$oauth = Connect-OAuthGoogle -ClientId 'id' -ClientSecretSecureString $googleClientSecret -GmailAccount 'user@example.com' -Scope https://mail.google.com/
$imapOAuth = Connect-IMAP -Server 'imap.gmail.com' -Credential $oauth -OAuth2
```

### Microsoft 365 without a user password

Exchange Online is turning off password sign-in for SMTP. Scripts and services can sign in on their own instead: with the managed identity of an Azure resource for Microsoft Graph, or with an app registration for SMTP, IMAP and POP3.

```powershell
# On an Azure VM, App Service, Functions, Container Apps, Automation or Azure Arc: no secret at all
Send-EmailMessage -Graph -Credential (ConvertTo-GraphCredential -ManagedIdentity) -From 'alerts@contoso.com' -To 'ops@contoso.com' -Subject 'Backup' -Text 'Done'

# Anywhere: an app registration for SMTP, IMAP or POP3
$app = Connect-OAuthO365 -Login 'alerts@contoso.com' -ClientID $ClientId -TenantID $TenantId -ClientSecretSecretName 'mail-app'
Send-EmailMessage -Server 'smtp.office365.com' -Port 587 -SecureSocketOptions StartTls -OAuth2 -Credential $app -From 'alerts@contoso.com' -To 'ops@contoso.com' -Subject 'Backup' -Text 'Done'
```

An administrator has to grant the permissions once. The [setup guide](Docs/OAuthFlows.md#microsoft-365-without-a-user-password) has the steps for Microsoft Entra and Exchange Online.

### Enumerating IMAP folders

After connecting you can list the top-level folders:

```powershell
$client = Connect-IMAP -Server 'imap.example.com' -Credential $cred
Get-IMAPFolder -Client $client -Root
```

Using OAuth tokens works the same:

```powershell
$token = Connect-OAuthGoogle -ClientId 'id' -ClientSecretSecretName 'gmail-client-secret' -ClientSecretVaultName 'MailSecrets' -GmailAccount 'user@example.com' -Scope https://mail.google.com/
$client = Connect-IMAP -Server 'imap.gmail.com' -Credential $token -OAuth2
Get-IMAPFolder -Client $client -Root
```

You can also open a specific folder by path:

```powershell
$client = Connect-IMAP -Server 'imap.example.com' -Credential $cred
Get-IMAPFolder -Client $client -Path 'Inbox/Reports'
```

### Listing folder contents

Once a folder is opened you can retrieve its messages using `Get-IMAPMessage`.

```powershell
# Inbox messages
$client = Connect-IMAP -Server 'imap.example.com' -Credential $cred
Get-IMAPFolder -Client $client
Get-IMAPMessage -Client $client

# Nested folder
Get-IMAPFolder -Client $client -Path 'Inbox/Reports/2024'
Get-IMAPMessage -Client $client

# Sent and deleted items
Get-IMAPFolder -Client $client -Path 'Sent'
Get-IMAPMessage -Client $client
Get-IMAPFolder -Client $client -Path 'Deleted Items'
Get-IMAPMessage -Client $client
```

`Get-IMAPFolder -Path` and `Set-IMAPFolder` choose the folder for the commands that follow. Until then it is the inbox. A folder given to a single command, such as `Set-IMAPMessage -Folder 'Archive'`, counts only for that command: a `Remove-IMAPMessage` without `-Folder` still uses the folder chosen before. The same UID can be a different message there, so name the folder or check with `-WhatIf`, which shows it:

```powershell
Remove-IMAPMessage -Client $client -Uid 10 -Folder 'Archive' -WhatIf
```

### Listening for new IMAP mail

The `ImapIdleListener` class uses the IMAP IDLE command to raise events whenever
new mail arrives. Create an instance with your connected `ImapClient`, subscribe
to `MessageArrived`, and call `StartAsync`:

```csharp
using var client = new ImapClient();
await client.ConnectAsync("imap.example.com", 993, SecureSocketOptions.SslOnConnect);
await client.AuthenticateAsync("user@example.com", "password");

var listener = new Mailozaurr.ImapIdleListener(client);
listener.MessageArrived += (s, msg) =>
    Console.WriteLine($"New message: {msg.Message.Subject}");
await listener.StartAsync();
```

Call `Stop()` to request shutdown or await `StopAsync()` to finish it. The listener uses `ImapIdleSession` for IDLE renewal and NOOP fallback. Unfiltered listeners ignore flag-only batches; filtered listeners recheck the query when flags can affect membership. An unresponsive wait gets a two-second graceful shutdown window before its connection is disconnected. If the transport wait remains pending after disconnect, the client is disposed and must be replaced. See
`Sources/Mailozaurr.Examples/ImapIdleListenerExample.cs` for a full example.

Alternatively, use the PowerShell cmdlet `Wait-IMAPMessage` to output new
messages directly to the pipeline:

```powershell
$cred = Get-Credential
$client = Connect-IMAP -Server 'imap.example.com' -Credential $cred
Wait-IMAPMessage -Client $client -Until { $_.Message.From.Mailboxes.Address -contains 'alice@example.com' } -StopOnMatch -TimeoutSeconds 600 -Action { param($m) "New IMAP from Alice: $($m.Message.Subject)" }
```

Press <kbd>Ctrl+C</kbd> to stop waiting for messages.

The same concept applies to POP3, IMAP and Microsoft Graph mailboxes. `Wait-POP3Message`, `Wait-IMAPMessage` and `Wait-GraphMessage` all support `-Until`, `-StopOnMatch` and `-TimeoutSeconds` parameters so you can wait for specific senders or stop after a period of time:

```powershell
$cred = Get-Credential
$graph = Connect-EmailGraph -Credential $cred
Wait-GraphMessage -Connection $graph -UserPrincipalName 'user@example.com' -Until { $_.from.emailAddress.address -eq 'alice@example.com' } -StopOnMatch -TimeoutSeconds 600 -Action {
    param($m)
    "Graph from Alice: $($m.subject)"
}
```

### Synchronizing a mailbox from a cursor

`Get-MailChange` returns new, changed and deleted messages one page at a time, together with a cursor for the next call. A script can stop and continue later without reading the whole folder again. This works with saved IMAP and Graph profiles:

```powershell
$cursorFile = '.\inbox.cursor'
$cursor = if (Test-Path $cursorFile) { Get-Content $cursorFile -Raw }
do {
    $page = Get-MailChange -ProfileId 'work-imap' -FolderId 'INBOX' -Cursor $cursor
    if ($page.ResetRequired) {
        # Forget what is stored locally for this folder and list it again.
        Write-Warning "Starting over: $($page.ResetReason)"
        $cursor = $null
        continue
    }
    $page.Changes | Format-Table Kind, MessageId, Subject, Flags
    $cursor = $page.NextCursor
    Set-Content -Path $cursorFile -Value $cursor -NoNewline
} while ($page.HasMore -or $page.ResetRequired)
```

IMAP uses QRESYNC or CONDSTORE when the server has them and compares message UIDs and flags otherwise. Gmail profiles work too, but start from a history identifier instead of an empty cursor. See [Resumable mailbox synchronization](Docs/Configuration-and-Usage.md#resumable-mailbox-synchronization) for the .NET API and the reset rules.

### Sending through JMAP

When the server offers JMAP submission, a saved JMAP profile can send as well. The identity is picked from the sender address unless you or the profile name one:

```powershell
Test-MailProfile -ProfileId 'work-jmap' -Connection -Scope Send
Send-JMAPEmail -ProfileId 'work-jmap' -To 'ops@example.com' -Subject 'Weekly report' -Text 'The report is attached.' -Attachment '.\report.pdf'
Send-JMAPEmail -ProfileId 'work-jmap' -Message '.\invoice.eml'
```

### Testing mail code without a server

`InMemoryMailInbox` takes the place of the providers in tests. It works with any test framework, never opens a connection and never reads credentials:

```csharp
var inbox = new InMemoryMailInbox().Enqueue(InMemoryMailResponse.Throttle());
using var engine = inbox.CreateDeliveryEngine(configuration);

var result = await engine.SendAsync("reports", message);

// The first attempt was throttled and the retry was delivered.
Assert.True(result.Accepted);
Assert.Equal(2, inbox.Submissions.Count);
Assert.Equal("Weekly report", inbox.Messages.Single().Subject);
```

See [Testing mail code](Docs/Configuration-and-Usage.md#testing-mail-code) for rejected recipients, timeouts and lost confirmations.

### Throttling‑safe sending (Graph) and retry/backoff knobs

Mailozaurr v2 includes a built‑in policy for Microsoft Graph sends that handles throttling and transient errors:

- Concurrency limiting to avoid request bursts
- Exponential backoff with jitter and a max cap
- Honors Retry-After header on 429. When the server asks to wait more than five minutes, the send stops and reports that time, unless `SuppressSensitiveDiagnostics` hides the error details
- Optional SMTP fallback when Graph rejects the request or the message was never submitted

PowerShell

```powershell
# Graph send with conservative retry/backoff and concurrency
$cred = ConvertTo-GraphCredential -ClientId $ClientId -SecretName 'graph-client-secret' -VaultName 'MailSecrets' -DirectoryId $TenantId

Send-EmailMessage -Graph -From 'sender@example.com' -To 'user@example.com' `
  -Credential $cred -HTML '<b>Hello</b>' -Subject 'Graph policy demo' `
  -RetryCount 4 -RetryDelayMilliseconds 1000 `
  -JitterMilliseconds 500 -MaxDelayMilliseconds 30000 `
  -GraphMaxConcurrency 2 -Verbose

# The factory runs only when fallback is needed. Return one connected SMTP sender.
$smtpCredential = Get-Credential
[Mailozaurr.MailozaurrOptions]::SmtpFallbackFactory = {
  param($graph)
  $smtp = [Mailozaurr.Smtp]::new()
  $smtp.ErrorAction = 'Stop'
  try {
    $null = $smtp.Connect('smtp.office365.com', 587, 'StartTls')
    $null = $smtp.Authenticate($smtpCredential.GetNetworkCredential())
    $smtp
  } catch {
    $smtp.Dispose()
    throw
  }
}.GetNewClosure()
Send-EmailMessage -Graph -EnableSmtpFallback -From 'sender@example.com' -To 'user@example.com' `
  -Credential $cred -HTML '<b>Hello via fallback</b>' -Subject 'Graph+SMTP fallback'

# Same jitter/max-delay knobs also apply to SMTP/SendGrid/Mailgun/SES
Send-EmailMessage -Server 'smtp.office365.com' -Port 587 -UseSsl `
  -From 'sender@example.com' -To 'user@example.com' -Credential (Get-Credential) `
  -RetryCount 4 -RetryDelayMilliseconds 2000 -JitterMilliseconds 400 -MaxDelayMilliseconds 30000
```

C# (Graph)

```csharp
using Mailozaurr;
var policy = new GraphSendPolicy {
    MaxConcurrency = 2,
    MaxRetries = 4,
    BaseDelayMs = 1000,
    MaxDelayMs = 30000,
    JitterMs = 500,
    RetryOnTransient = true,
    EnableSmtpFallback = true
};

var graph = new Graph()
    .WithSendPolicy(policy)
    .WithSmtpFallback(() => {
        var s = new Smtp();
        s.Connect("smtp.office365.com", 587);
        s.Authenticate("user@example.com", "password");
        return s;
    });

graph.From = "sender@example.com";
graph.To = new object[] { "user@example.com" };
graph.Subject = "Graph policy demo";
graph.HTML = "<b>Hello</b>";
graph.Authenticate(new System.Net.NetworkCredential("clientid@tenant.onmicrosoft.com", "client-secret"));
await graph.ConnectO365GraphAsync();
await graph.SendMessageAsync();
```

Notes

- The default Graph policy allows four retries for throttling (HTTP 429) and connection failures that prove submission never started. Use `-RetryCount 0` to disable those retries for an invocation.
- If Graph may have accepted the message, such as after a timeout, a connection drop during submission, or an HTTP 5xx response, the result sets `DeliveryUnknown`. Graph retries and SMTP fallback stop even with `-RetryAlways`. Check message trace before sending a replacement.
- Profile sends return an unknown delivery result even with queue-on-failure enabled. The queue retains an existing item's `DeliveryUnknownAt` hold for reconciliation when a worker loses submission confirmation.
- `Send-EmailMessage -Graph` invokes a PowerShell scriptblock factory on its runspace. Use a compiled delegate when configuring fallback from the asynchronous .NET API.
- With `-MgGraphRequest`, the Microsoft Graph PowerShell SDK controls HTTP retries. If its final send fails without confirmation, Mailozaurr reports `DeliveryUnknown`.

```powershell
$cred = Get-Credential
$client = Connect-POP3 -Server 'pop.example.com' -Credential $cred
Wait-POP3Message -Client $client -Until { $_.Message.From.Mailboxes.Address -contains 'alice@example.com' } -StopOnMatch -TimeoutSeconds 600 -Action {
    param($m)
    "POP3 from Alice: $($m.Message.Subject)"
}
```

### Using OpenPGP

PGP/MIME encryption allows securing messages using public and private keys. To sign and encrypt a message provide paths to the public and secret key files:

```powershell
$pub = 'Examples/PGPKeys/mimekit.gpg.pub'
$sec = 'Examples/PGPKeys/mimekit.gpg.sec'
Send-EmailMessage -From 'mimekit@example.com' -To 'mimekit@example.com' \ 
    -Server 'smtp.example.com' -Port 25 -Body 'Test' -Subject 'Test' \ 
    -SignOrEncrypt PgpSignAndEncrypt -PublicKeyPath $pub -PrivateKeyPath $sec \ 
    -PrivateKeyPassword 'no.secret'
```

## Documentation

While I didn't spent much time creating WIKI, working on Get-Help documentation, I did write blog articles that should help you get started.

- [x] [Mailozaurr - New mail toolkit (SMTP, IMAP, POP3) with support for oAuth 2.0 and GraphApi for PowerShell](https://evotec.xyz/mailozaurr-new-mail-toolkit-smtp-imap-pop3-with-support-for-oauth-2-0-and-graphapi-for-powershell/)
- [x] [Easy way to send emails using Microsoft Graph API (Office 365) with PowerShell](https://evotec.xyz/easy-way-to-send-emails-using-microsoft-graph-api-office-365-with-powershell/)

You can also utilize Examples which should help to understand use cases. Of course it would be great having pretty help so if you can help me out feel free to submit PR's.
- [Example-SendEmail-SignEncrypt.ps1](Examples/Example-SendEmail-SignEncrypt.ps1) - sign and encrypt an email using SMTP.
- [Example-SendEmail-ExistingMessage.ps1](Examples/Example-SendEmail-ExistingMessage.ps1) - send EML and MSG files, and reply to a message.
- [Example-SendEmail-Pgp.ps1](Examples/Example-SendEmail-Pgp.ps1) - send a PGP encrypted email.
- [Example-SendEmail-OAuthGmail.ps1](Examples/Example-SendEmail-OAuthGmail.ps1) - send mail through Gmail using OAuth2.
- [Example-SendEmail-OAuthO365.ps1](Examples/Example-SendEmail-OAuthO365.ps1) - send mail through Office 365 using OAuth2.
- [Example-GraphManageMessages.ps1](Examples/Example-GraphManageMessages.ps1) - download attachments, set read state and move messages using Microsoft Graph.
- [Example-SetGraphMessage.ps1](Examples/Example-SetGraphMessage.ps1) - mark Graph messages read or unread and move them.
- [Example-SavePop3MessageAttachment.ps1](Examples/Example-SavePop3MessageAttachment.ps1) - download attachments from a POP3 mailbox.
- [Example-SaveImapMessageAttachment.ps1](Examples/Example-SaveImapMessageAttachment.ps1) - download attachments from an IMAP mailbox.
- [Example-SavePop3MessageAttachmentFiltered.ps1](Examples/Example-SavePop3MessageAttachmentFiltered.ps1) - search POP3 messages and save matching attachments.
- [Example-SaveImapMessageAttachmentFiltered.ps1](Examples/Example-SaveImapMessageAttachmentFiltered.ps1) - search IMAP messages and save matching attachments.
- [Example-ListImapRootFolders.ps1](Examples/Example-ListImapRootFolders.ps1) - list root folders using credentials.
- [Example-ListImapRootFoldersOAuth.ps1](Examples/Example-ListImapRootFoldersOAuth.ps1) - list root folders using OAuth.
- [Example-ListImapFolderContents.ps1](Examples/Example-ListImapFolderContents.ps1) - open folders by path and list messages.
- [Example-GetMailFolder.ps1](Examples/Example-GetMailFolder.ps1) - list folders using either `-Connection` or `-MgGraphRequest`.
- [Example-ConnectEmailGraph-DeviceCode.ps1](Examples/Example-ConnectEmailGraph-DeviceCode.ps1) - authenticate with device code.
- [Example-ConnectEmailGraph-OnBehalfOf.ps1](Examples/Example-ConnectEmailGraph-OnBehalfOf.ps1) - exchange a user token for Graph access.
- [Example-SendEmail-GraphDeviceCode.ps1](Examples/Example-SendEmail-GraphDeviceCode.ps1) - interactive device code sign-in and send an email.
- [Example-SendEmail-GraphWithMgRequest.ps1](Examples/Example-SendEmail-GraphWithMgRequest.ps1) - send mail using Connect-MgGraph and the `-MgGraphRequest` switch.
- Use `Connect-EmailGraph` and `Disconnect-EmailGraph` to authenticate and release application credentials for Microsoft Graph. The connection cmdlet supports both client secret and certificate authentication modes.
- `Connect-EmailGraph`, `Connect-IMAP` and `Connect-POP3` store the last successful connection in module variables. Subsequent cmdlets use these defaults when `-Connection` or `-Client` is omitted.
- [Example-SendEmail-Attachments.ps1](Examples/Example-SendEmail-Attachments.ps1) - demonstrate file and in-memory attachments.
- [Example-SendEmail-ConnectionPool.ps1](Examples/Example-SendEmail-ConnectionPool.ps1) - basic connection pool usage.
- [Example-SendEmail-ConnectionPool-Advanced.ps1](Examples/Example-SendEmail-ConnectionPool-Advanced.ps1) - reuse the connection while sending multiple different messages.
- [Example-TestSmtpConnection.ps1](Examples/Example-TestSmtpConnection.ps1) - verify if the server keeps connections alive before enabling pooling.
- [Example-WaitImapMessage.ps1](Examples/Example-WaitImapMessage.ps1) - wait for new mail from PowerShell.
- [Example-DeleteImapMessages.ps1](Examples/Example-DeleteImapMessages.ps1) - delete messages from an IMAP mailbox.
- [Example-DeletePop3Messages.ps1](Examples/Example-DeletePop3Messages.ps1) - delete messages from a POP3 mailbox.
- [Example-ImapFilterScenarios.ps1](Examples/Example-ImapFilterScenarios.ps1) - ten filtering techniques for IMAP.
- [Example-Pop3FilterScenarios.ps1](Examples/Example-Pop3FilterScenarios.ps1) - ten filtering techniques for POP3.
- [ImapIdleListenerExample.cs](Sources/Mailozaurr.Examples/ImapIdleListenerExample.cs) - C# sample listening for new mail.
- [Moving from Send-MailMessage](Docs/Send-MailMessage-Migration.md) - what to change in existing scripts, with a parameter table.
- [Move old mail into a mailbox](Docs/Move-Old-Mail.md) - upload PST, mbox and EML files to IMAP, Microsoft 365 or Gmail.
- [PGP documentation](Docs/PGP.md) - overview of OpenPGP support.
- [OAuth flow documentation](Docs/OAuthFlows.md) - Microsoft 365 without a user password, device code and on-behalf-of usage.
- [Graph credential rotation](Docs/GraphCredentialRotation.md) - renewing an application's certificate or client secret.
- [Configuration and Usage](Docs/Configuration-and-Usage.md) - profile configuration, provider recipes, CLI usage, and MCP usage.

-Some useful examples:
- `Examples/Example-AcquireO365TokenInteractive.ps1` – demonstrates `Connect-OAuthO365`, `ConvertFrom-OAuth2Credential`, and using the token with `Send-EmailMessage`, IMAP, and POP3.
- `Examples/Example-AcquireGoogleTokenInteractive.ps1` – demonstrates `Connect-OAuthGoogle`, `ConvertFrom-OAuth2Credential`, and using the token with `Send-EmailMessage`, IMAP, and POP3.
- `Sources/Mailozaurr.Examples/AcquireO365TokenInteractive.cs` – C# sample for `OAuthHelpers.AcquireO365TokenInteractiveAsync`.
- `Sources/Mailozaurr.Examples/AcquireGoogleTokenInteractive.cs` – C# sample for `GmailOAuthHelpers.AcquireTokenInteractiveAsync`.
- `Sources/Mailozaurr.Examples/SendEmailAttachments.cs` – C# sample demonstrating attachments and inline resources.

### Choosing between `-Graph` and `-MgGraphRequest`

Pass an application credential directly to `Send-EmailMessage -Graph`. To send using an existing Microsoft Graph PowerShell SDK session, use `-MgGraphRequest`.

| Parameter | Authentication | When to use |
|-----------|----------------|-------------|
| `-Graph -Credential` | `ConvertTo-GraphCredential` or `ConvertTo-GraphCertificateCredential` | App-only sending with a managed identity, client secret or certificate. |
| `-MgGraphRequest` | `Connect-MgGraph` | Already authenticated via the Microsoft Graph PowerShell SDK. |

**Example using `-Graph`**

```powershell
$cred = ConvertTo-GraphCredential -ClientId $ClientId -SecretName 'graph-client-secret' -VaultName 'MailSecrets' -DirectoryId $TenantId
Send-EmailMessage -From 'user@example.com' -To 'user@example.com' -Subject 'Graph Test' -Text 'Sent with Graph.' -Graph -Credential $cred
```

For certificate-based sending, see [the certificate example](Examples/Example-SendEmail-GraphCertificate.ps1). Run the converter again after upgrading if you hold a previously created certificate credential, and whenever its access token expires.

**Example using `-MgGraphRequest`**

```powershell
Import-Module Microsoft.Graph.Authentication
Connect-MgGraph -Scopes Mail.Send -NoWelcome
Send-EmailMessage -From 'user@example.com' -To 'user@example.com' -Subject 'Graph Test' -MgGraphRequest
```

### Filtering Graph messages

`Get-EmailGraphMessage` supports the `-Filter` parameter for raw OData queries. This value is passed directly to Microsoft Graph's `$filter` option.

```powershell
Get-EmailGraphMessage -UserPrincipalName 'user@example.com' -Filter "receivedDateTime ge 2024-01-01T00:00:00Z and contains(subject,'Invoice')"
```

See the [Microsoft Graph query parameters documentation](https://learn.microsoft.com/en-us/graph/query-parameters#filter-parameter) for details.

Keep in mind PSSharedGoods is only required for development. When you use this module from PowerShellGallery it's not installed as everything is merged.

### SMTP connection pooling

You can reuse SMTP connections by enabling the connection pool with the `-UseConnectionPool` switch of `Send-EmailMessage`. The `-ConnectionPoolSize` parameter controls how many connections are kept alive. Use `Test-SmtpConnection` to examine the banner and capabilities and to check whether the connection remains open after a `NOOP` command. If the returned object has `Persistent` set to `True`, you can safely enable pooling. Call `Clear-SmtpConnectionPool` whenever you need to discard existing pooled clients.

### Limiting access to mailboxes (Microsoft Graph API)

Microsoft Graph API requires `Send.Mail` permission to send emails. In some cases `Mail.ReadWrite` permission is also required when the size of email is above 4MB.
If the application is registered in Azure AD (Entra ID) without any additional configuration, it will have access to all mailboxes in the organization.
To limit access to specific mailboxes, you need to use Application Access Policy.
This is a feature that allows you to limit access to specific mailboxes. You can read more about it [here](https://learn.microsoft.com/en-us/graph/auth-limit-mailbox-access).

Following permissions (as shown on the screenshot) are required to send emails using Microsoft Graph API.

![Microsoft Graph Permissions](https://raw.githubusercontent.com/EvotecIT/Mailozaurr/refs/heads/v2-speedygonzales/Docs/Images/MicrosoftGraphPermissions.png)

The rest of the permissions is not required and is there for other features that Microsoft Graph provides.

## To install

```powershell
Install-Module -Name Mailozaurr -AllowClobber -Force
```

Force and AllowClobber aren't necessary, but they do skip errors in case some appear.

## And to update

```powershell
Update-Module -Name Mailozaurr
```

That's it. Whenever there's a new version, you run the command, and you can enjoy it. Remember that you may need to close, reopen PowerShell session if you have already used module before updating it.

**The essential thing** is if something works for you on production, keep using it till you test the new version on a test computer. I do changes that may not be big, but big enough that auto-update may break your code. For example, a small rename to a parameter, and your code stops working! Be responsible!
