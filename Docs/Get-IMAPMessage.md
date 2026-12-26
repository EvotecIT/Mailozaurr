---
external help file: Mailozaurr-help.xml
Module Name: Mailozaurr
online version: https://github.com/EvotecIT/MailoZaurr
schema: 2.0.0
---
# Get-IMAPMessage
## SYNOPSIS
Retrieves messages from an IMAP folder using optional filters.

The Get-IMAPMessage cmdlet fetches messages from the folder opened with Get-IMAPFolder or Set-IMAPFolder, or from the inbox when none was opened. A folder given to another command does not change that. You can filter by subject, sender, recipients, priority, date range and attachment presence, and limit the messages to a range of UIDs or positions. Only messages that are in the range and match every filter are returned. With -All, the subject, sender, recipient and date filters are ignored with a warning, or refused together with -Delete. Messages can also be deleted after retrieval.

## SYNTAX
### Sequence (Default)
```powershell
Get-IMAPMessage [[-Client] <ImapConnectionInfo>] [[-FolderAccess] <FolderAccess>] [[-SequenceStart] <Int32>] [[-SequenceEnd] <Int32>] [-SearchQuery <SearchQuery[]>] [-Subject <string>] [-FromContains <string>] [-ToContains <string>] [-Priority <MessagePriority>] [-HasAttachment] [-All] [-Delete] [-Since <DateTime>] [-Before <DateTime>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

### Uid
```powershell
Get-IMAPMessage [[-Client] <ImapConnectionInfo>] [[-FolderAccess] <FolderAccess>] [[-UidStart] <UInt32>] [[-UidEnd] <UInt32>] [-SearchQuery <SearchQuery[]>] [-Subject <string>] [-FromContains <string>] [-ToContains <string>] [-Priority <MessagePriority>] [-HasAttachment] [-All] [-Delete] [-Since <DateTime>] [-Before <DateTime>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

## DESCRIPTION
Retrieves messages from an IMAP folder using optional filters.

The Get-IMAPMessage cmdlet fetches messages from the current IMAP folder associated with the provided ImapConnectionInfo object. You can filter by subject, sender, recipients, priority, date range and attachment presence. Messages can also be deleted after retrieval.

## EXAMPLES

### EXAMPLE 1
```powershell
Get-IMAPMessage -Client $client -All
```


### EXAMPLE 2
```powershell
Get-IMAPMessage -Client $client -Subject 'Report'
```


### EXAMPLE 3
```powershell
Get-IMAPMessage -Client $client -UidStart 100 -UidEnd 120
```


### EXAMPLE 4
```powershell
Get-IMAPMessage -Client $client -SequenceStart 0 -SequenceEnd 4
```


## PARAMETERS

### -All
If set, ignores -Subject, -FromContains, -ToContains, -Since and -Before. Giving one of them writes a warning, and together with -Delete it is refused. -Priority, -HasAttachment, -SearchQuery and a range still apply.

```yaml
Type: SwitchParameter
Parameter Sets: Sequence, Uid
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Before
Return messages delivered on or before this date.

```yaml
Type: DateTime
Parameter Sets: Sequence, Uid
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Client
The ImapConnectionInfo object representing the active IMAP connection. This is the object returned by Connect-IMAP.

```yaml
Type: ImapConnectionInfo
Parameter Sets: Sequence, Uid
Aliases: None
Possible values:

Required: False
Position: 0
Default value: None
Accept pipeline input: True (ByValue)
Accept wildcard characters: False
```

### -Delete
If set, deletes the retrieved messages. Use -WhatIf to see the folder first. The command stops before deleting anything when a filter has no value or would be ignored.

```yaml
Type: SwitchParameter
Parameter Sets: Sequence, Uid
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -FolderAccess
Specifies the folder access mode (ReadOnly or ReadWrite). Default is ReadOnly.

```yaml
Type: FolderAccess
Parameter Sets: Sequence, Uid
Aliases: None
Possible values: None, ReadOnly, ReadWrite

Required: False
Position: 1
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -FromContains
Only return messages sent from addresses matching this value.

```yaml
Type: String
Parameter Sets: Sequence, Uid
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -HasAttachment
Only return messages that contain attachments.

```yaml
Type: SwitchParameter
Parameter Sets: Sequence, Uid
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Priority
Only return messages with the specified priority.

```yaml
Type: MessagePriority
Parameter Sets: Sequence, Uid
Aliases: None
Possible values: High, Low, Normal

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -SearchQuery
Search queries used to match messages to retrieve.

```yaml
Type: SearchQuery[]
Parameter Sets: Sequence, Uid
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -SequenceEnd
Position of the last message, which is included. It needs -SequenceStart and can be higher than the last position in the folder.

```yaml
Type: Int32
Parameter Sets: Sequence
Aliases: None
Possible values:

Required: False
Position: 3
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -SequenceStart
Position of the first message to return. The first message in the folder is 0, which is not always the oldest one. Without -SequenceEnd only this message is selected. Positions move up when earlier messages are deleted, so prefer -UidStart when you work in several steps.

```yaml
Type: Int32
Parameter Sets: Sequence
Aliases: None
Possible values:

Required: False
Position: 2
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Since
Return messages delivered on or after this date.

```yaml
Type: DateTime
Parameter Sets: Sequence, Uid
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Subject
Only return messages containing this text in the subject.

```yaml
Type: String
Parameter Sets: Sequence, Uid
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ToContains
Only return messages sent to addresses matching this value.

```yaml
Type: String
Parameter Sets: Sequence, Uid
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -UidEnd
UID of the last message, which is included. It needs -UidStart and can be higher than the last UID in the folder. UIDs without a message are skipped.

```yaml
Type: UInt32
Parameter Sets: Uid
Aliases: None
Possible values:

Required: False
Position: 3
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -UidStart
UID of the first message. Without -UidEnd only this message is selected.

```yaml
Type: UInt32
Parameter Sets: Uid
Aliases: None
Possible values:

Required: False
Position: 2
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### CommonParameters
This cmdlet supports the common parameters: -Debug, -ErrorAction, -ErrorVariable, -InformationAction, -InformationVariable, -OutVariable, -OutBuffer, -PipelineVariable, -Verbose, -WarningAction, and -WarningVariable. For more information, see [about_CommonParameters](http://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

- `Mailozaurr.PowerShell.ImapConnectionInfo`: Represents the result of a successful IMAP connection, including the client and connection details.

## OUTPUTS

- `Mailozaurr.ImapMessageInfo`

## RELATED LINKS

- CmdletConnectIMAP
- [Mailozaurr Documentation](https://github.com/EvotecIT/Mailozaurr)
