# Move old mail into a mailbox

`Copy-MailToMailbox` uploads PST and OST files, mbox files, Maildir folders and single EML or MSG files into an IMAP or
Gmail mailbox. It keeps the folders, only reads the source and never sends mail.

## 1. Connect

Any IMAP server:

```powershell
$imap = Connect-IMAP -Server 'imap.example.com' -Port 993 -Options SslOnConnect -Credential (Get-Credential)
```

Microsoft 365 works the same way, with a token:

```powershell
$token = Connect-OAuthO365 -Login 'user@contoso.com' -ClientID $clientId -TenantID $tenantId
$imap = Connect-IMAP -Server 'outlook.office365.com' -Port 993 -Options SslOnConnect -Credential $token -OAuth2
```

For Gmail, get a token and use `-GmailAccount 'user@example.com' -Credential $token` instead of `-Client $imap` below:

```powershell
$token = Connect-OAuthGoogle -GmailAccount 'user@example.com' -ClientID $clientId -ClientSecret $clientSecret
```

## 2. Look at the plan

```powershell
$plan = Copy-MailToMailbox -Path 'C:\Mail\archive.pst' -Client $imap -WhatIf
$plan.Folders | Format-Table FolderPath, TargetFolder, IsNew, Counts
$plan.SkippedByReason
```

Nothing is written. Inbox, Sent, Drafts, Trash, Junk and Archive go to the folders the mailbox uses for them, whatever
their names are. To keep old mail apart, add `-TargetFolder 'Old mail'`. `-IncludeFolder`, `-ExcludeFolder`, `-StartDate`
and `-EndDate` choose what to upload.

On Gmail, messages in Trash are deleted after 30 days. Leave them out with `-ExcludeFolder 'Deleted Items'` or use
`-TargetFolder`.

## 3. Upload

```powershell
$report = Copy-MailToMailbox -Path 'C:\Mail\archive.pst' -Client $imap -JournalPath 'C:\Mail\archive.journal'
$report
$report.Issues | Where-Object Kind -in 'Failed', 'Uncertain'
```

If it stops, connect again and run the same command. The journal has every uploaded message, so nothing is uploaded twice.
Sign-in tokens end after about an hour. When the server closes the connection after that, the upload stops and needs a new one.

Keep the journal and the source path until you are done. Another path or another `-TargetFolder` counts as a new upload.
If you no longer have the journal, `-SkipExisting` leaves out messages whose Message-ID is already in the target folder.

## Read the report

| Kind | Meaning |
| --- | --- |
| `Partial` | Uploaded, but the conversion from the Outlook format lost something. The message says what. |
| `Skipped` | A contact, appointment, task or note, or a message the source marks as deleted. |
| `Failed` | Not uploaded. The reason is in the issue, for example the size limit of the server. Run the command again to retry. |
| `Uncertain` | The connection ended during the upload, and the mailbox can't tell if the message arrived. Check the folder. It is not uploaded again. |

`Issues` has the first 1,000 entries. The counts are always complete. `StopReason` is set when the whole upload ended early,
for example because the mailbox is full.

## What is kept

| | IMAP | Gmail |
| --- | --- | --- |
| EML, EMLX, Maildir and mbox | Same bytes, so signatures stay valid. LF line ends become CRLF. | Same |
| MSG, PST, OST, OLM and DBX | Converted to MIME | Same |
| Folders | Folders | Labels |
| Received date | Yes | No. Gmail uses the `Date` header. |
| Read and flagged | Yes | Yes, flagged as starred |
| Answered | Yes | No |
| Drafts | Yes | In the Drafts folder |
| Categories | As keywords, when the folder accepts them | Labels |

Messages without a read state are uploaded as read. Empty folders are not created.

## From C#

```csharp
using Mailozaurr.MailboxUpload;

var options = new MailboxUploadOptions { JournalPath = @"C:\Mail\archive.journal", TargetFolder = "Old mail" };
options.SourcePaths.Add(@"C:\Mail\archive.pst");

var uploader = new MailboxUploader(new ImapMailboxUploadTarget(imapClient, "user@example.com"), options);
MailboxUploadReport plan = await uploader.PlanAsync();
MailboxUploadReport report = await uploader.UploadAsync();
```

`ImapMailboxUploadTarget` takes a function that opens a new connection, so the upload can continue on its own after a lost
connection. `GmailMailboxUploadTarget` takes a `GmailApiClient`.
