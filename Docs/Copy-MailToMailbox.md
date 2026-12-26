---
external help file: Mailozaurr-help.xml
Module Name: Mailozaurr
online version: https://github.com/EvotecIT/MailoZaurr
schema: 2.0.0
---
# Copy-MailToMailbox
## SYNOPSIS
Uploads saved mail into an IMAP or Gmail mailbox, for example to move old PST files to a new server.

## SYNTAX
### IMAP (Default)
```powershell
Copy-MailToMailbox [-Path] <string[]> [-Client <ImapConnectionInfo>] [-TargetFolder <string>] [-IncludeFolder <string[]>] [-ExcludeFolder <string[]>] [-StartDate <DateTime>] [-EndDate <DateTime>] [-SkipExisting] [-JournalPath <string>] [-StopOnItemError] [-WhatIf] [-Confirm] [<CommonParameters>]
```

### Gmail
```powershell
Copy-MailToMailbox [-Path] <string[]> -GmailAccount <string> -Credential <pscredential> [-TargetFolder <string>] [-IncludeFolder <string[]>] [-ExcludeFolder <string[]>] [-StartDate <DateTime>] [-EndDate <DateTime>] [-SkipExisting] [-JournalPath <string>] [-StopOnItemError] [-WhatIf] [-Confirm] [<CommonParameters>]
```

## DESCRIPTION
Reads EML, MSG, OFT, TNEF and EMLX files, mbox files, PST, OST, OLM and DBX stores, and mailbox directories such as Maildir. One message is read at a time, the source is not changed, and no mail is sent.

EML, EMLX, Maildir and mbox messages go up as they are stored, so their signatures stay valid. Only LF line ends become CRLF, as mail protocols require, and over IMAP a message without a line end at its end gets one. Outlook items are converted to MIME, and the report lists what the conversion did not keep. Contacts, appointments, tasks, notes and messages marked as deleted are skipped and counted.

Inbox, Sent, Drafts, Trash, Junk and Archive go to the folders the mailbox uses for them. Other folders are created. Single message files go to the Inbox. With TargetFolder, everything goes below that folder instead.

An IMAP server keeps the received date, the read, flagged, answered and draft state, and categories when the folder accepts keywords. Gmail keeps the read and flagged state, turns folders and categories into labels and dates a message by its Date header. A message without a read state is uploaded as read.

The journal file records every message, so the same command continues after an interruption without uploading a message twice. When the connection ends during an upload, the command looks for the message on the server before it tries again. The message counts as uploaded only when a new message in the target folder has the same content. If the command can't tell, for example because the server changes messages when it stores them, it reports the message as uncertain and does not upload it again. Keep the journal until the migration is finished, and run it with the same source paths, server and port. Do not change the sources between the runs: when messages are removed from an mbox file, the ones after them count as new.

Use WhatIf to see the folders and message counts first. It reads the sources and the folder list of the mailbox, and writes nothing.

## EXAMPLES

### EXAMPLE 1
```powershell
$imap = Connect-IMAP -Server 'imap.example.com' -Port 993 -Options SslOnConnect -Credential $credential
(Copy-MailToMailbox -Path 'C:\Mail\archive.pst' -Client $imap -WhatIf).Folders
```

Lists each folder of the PST with its target folder and the number of messages.

### EXAMPLE 2
```powershell
Copy-MailToMailbox -Path 'C:\Mail\archive.pst' -Client $imap -JournalPath 'C:\Mail\archive.journal'
```

Run the same command again to continue. It skips the messages the journal has.

### EXAMPLE 3
```powershell
Copy-MailToMailbox -Path './Archive.mbox' -GmailAccount 'user@example.com' -Credential $token -TargetFolder 'Old mail' -StartDate '2024-01-01' -EndDate '2025-01-01'
```

The credential has the account name and an access token with the scope gmail.modify.

### EXAMPLE 4
```powershell
Get-ChildItem 'C:\Mail' -Filter *.eml | Copy-MailToMailbox -Client $imap -TargetFolder 'Imported' -SkipExisting
```

Leaves out messages whose Message-ID is already in the folder Imported.

## PARAMETERS

### -Client
IMAP connection from Connect-IMAP. Defaults to the current session.

```yaml
Type: ImapConnectionInfo
Parameter Sets: IMAP
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Credential
Credential with the access token as the password, from Connect-OAuthGoogle. The token needs the scope gmail.modify or https://mail.google.com/.

```yaml
Type: PSCredential
Parameter Sets: Gmail
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -EndDate
Uploads messages received before this time.

```yaml
Type: DateTime
Parameter Sets: IMAP, Gmail
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ExcludeFolder
Folder path patterns of a store to leave out, such as 'Deleted Items'. A matching folder's subfolders are left out too.

```yaml
Type: String[]
Parameter Sets: IMAP, Gmail
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: True
```

### -GmailAccount
Gmail account that receives the messages.

```yaml
Type: String
Parameter Sets: Gmail
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -IncludeFolder
Folder path patterns of a store to upload, such as 'Inbox' or 'Inbox\Projects*'. A matching folder's subfolders are included. Messages outside any folder, such as those at the top of a Maildir, count as 'Inbox'.

```yaml
Type: String[]
Parameter Sets: IMAP, Gmail
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: True
```

### -JournalPath
File that records what was uploaded. Defaults to mailbox-upload.ACCOUNT.journal next to the first source.

```yaml
Type: String
Parameter Sets: IMAP, Gmail
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Path
Message files, mbox files, stores or mailbox directories. File names can have wildcards.

```yaml
Type: String[]
Parameter Sets: IMAP, Gmail
Aliases: FullName
Possible values:

Required: True
Position: 0
Default value: None
Accept pipeline input: True (ByValue, ByPropertyName)
Accept wildcard characters: True
```

### -SkipExisting
Leaves out messages whose Message-ID is already in the target folder. The server is asked about every message, so this is slower. WhatIf counts these messages too.

```yaml
Type: SwitchParameter
Parameter Sets: IMAP, Gmail
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -StartDate
Uploads messages received on or after this time. The sent date counts when a message has no received date.

```yaml
Type: DateTime
Parameter Sets: IMAP, Gmail
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -StopOnItemError
Stops at the first message that can't be read or uploaded instead of listing it in the report.

```yaml
Type: SwitchParameter
Parameter Sets: IMAP, Gmail
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -TargetFolder
Folder or label that receives everything, such as 'Old mail\2019'. The folders of the source are created below it.

```yaml
Type: String
Parameter Sets: IMAP, Gmail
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

- `System.String[]`

## OUTPUTS

- `Mailozaurr.MailboxUpload.MailboxUploadReport`

## RELATED LINKS

- None
