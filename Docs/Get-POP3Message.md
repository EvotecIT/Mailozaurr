---
external help file: Mailozaurr-help.xml
Module Name: Mailozaurr
online version: https://github.com/EvotecIT/MailoZaurr
schema: 2.0.0
---
# Get-POP3Message
## SYNOPSIS
Retrieves messages from a POP3 mailbox with optional filters.

The Get-POP3Message cmdlet fetches messages from a POP3 mailbox using the provided PopConnectionInfo object. It supports filtering by subject, sender, recipients, priority, date range and attachment presence, and can be limited to a range of messages. Only messages that are in the range and match every filter are returned. With -All, the subject, sender, recipient, priority and date filters are ignored with a warning, or refused together with -Delete. Messages can be removed after retrieval using -Delete.

## SYNTAX
### __AllParameterSets
```powershell
Get-POP3Message [[-Client] <PopConnectionInfo>] [[-Index] <int>] [[-Count] <int>] [-All] [-Subject <string>] [-FromContains <string>] [-ToContains <string>] [-Priority <MessagePriority>] [-Since <DateTime>] [-Before <DateTime>] [-HasAttachment] [-Delete] [-WhatIf] [-Confirm] [<CommonParameters>]
```

## DESCRIPTION
Retrieves messages from a POP3 mailbox with optional filters.

The Get-POP3Message cmdlet fetches messages from a POP3 mailbox using the provided PopConnectionInfo object. It supports filtering by subject, sender, recipients, priority, date range and attachment presence. Messages can be removed after retrieval using -Delete.

## EXAMPLES

### EXAMPLE 1
```powershell
Get-POP3Message -Client $client -Subject 'Report'
```


### EXAMPLE 2
```powershell
Get-POP3Message -Client $client -All -Delete
```


### EXAMPLE 3
```powershell
Get-POP3Message -Client $client -Index 0 -Count 5
```


## PARAMETERS

### -All
If set, ignores -Subject, -FromContains, -ToContains, -Priority, -Since and -Before. Giving one of them writes a warning, and together with -Delete it is refused. -HasAttachment, -Index and -Count still apply.

```yaml
Type: SwitchParameter
Parameter Sets: __AllParameterSets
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
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Client
The PopConnectionInfo object representing the active POP3 connection. This is the object returned by Connect-POP3.

```yaml
Type: PopConnectionInfo
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: 0
Default value: None
Accept pipeline input: True (ByValue)
Accept wildcard characters: False
```

### -Count
Number of messages to look at, starting from Index. It is 1 when only -Index is given. The filters apply to these messages, so fewer can be returned.

```yaml
Type: Int32
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: 2
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Delete
If set, deletes the retrieved messages. The command stops before deleting anything when a filter has no value or would be ignored.

```yaml
Type: SwitchParameter
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -FromContains
Only return messages sent from addresses matching this value.

```yaml
Type: String
Parameter Sets: __AllParameterSets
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
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Index
Index of the first message. The first message in the mailbox is 0, which is also the start when only -Count is given. Without -Count only this message is selected. Without -Index and -Count every message is. The numbers stay the same until you disconnect, also after deleting messages.

```yaml
Type: Int32
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: 1
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Priority
Only return messages with the specified priority.

```yaml
Type: MessagePriority
Parameter Sets: __AllParameterSets
Aliases: None
Possible values: High, Low, Normal

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Since
Return messages delivered on or after this date.

```yaml
Type: DateTime
Parameter Sets: __AllParameterSets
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
Parameter Sets: __AllParameterSets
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
Parameter Sets: __AllParameterSets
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

- `Mailozaurr.PowerShell.PopConnectionInfo`: Represents the result of a successful POP3 connection, including the client and connection details.

## OUTPUTS

- `Mailozaurr.Pop3MessageInfo`

## RELATED LINKS

- CmdletConnectPOP3
- [Mailozaurr Documentation](https://github.com/EvotecIT/Mailozaurr)
