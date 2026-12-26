---
external help file: Mailozaurr-help.xml
Module Name: Mailozaurr
online version: https://github.com/EvotecIT/MailoZaurr
schema: 2.0.0
---
# Set-GraphAutomaticReply
## SYNOPSIS
Changes the automatic replies (out of office) of a mailbox via Microsoft Graph.

## SYNTAX
### __AllParameterSets
```powershell
Set-GraphAutomaticReply -UserPrincipalName <string> [-Status <GraphAutomaticReplyStatus>] [-Start <DateTime>] [-End <DateTime>] [-TimeZone <string>] [-InternalMessage <string>] [-ExternalMessage <string>] [-ExternalAudience <GraphAutomaticReplyAudience>] [-Connection <GraphConnectionInfo>] [-TimeoutSeconds <int>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

## DESCRIPTION
The Set-GraphAutomaticReply cmdlet turns automatic replies on or off, sets their schedule and replaces the replies, for example when somebody leaves or is ill. Only the settings you give are changed. It returns the settings the mailbox has afterwards.

The app registration needs the Microsoft Graph permission MailboxSettings.ReadWrite. Replies are shown as HTML, so use <br> for a new line.

## EXAMPLES

### EXAMPLE 1
```powershell
Set-GraphAutomaticReply -UserPrincipalName "anna@contoso.com" -Status AlwaysEnabled -ExternalAudience All -InternalMessage "Anna has left. Please write to sales@contoso.com." -ExternalMessage "Please write to sales@contoso.com."
```


### EXAMPLE 2
```powershell
Set-GraphAutomaticReply -UserPrincipalName "anna@contoso.com" -Status Scheduled -Start "2026-12-24 12:00" -End "2027-01-04 08:00" -TimeZone "Central European Standard Time" -InternalMessage "Back on 4 January."
```


### EXAMPLE 3
```powershell
Set-GraphAutomaticReply -UserPrincipalName "anna@contoso.com" -Status Disabled
```


## PARAMETERS

### -Connection
Graph connection from Connect-EmailGraph. Without it, the command uses the last one.

```yaml
Type: GraphConnectionInfo
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: True (ByValue)
Accept wildcard characters: False
```

### -End
End of the schedule. It is used while the status is Scheduled. A time without an offset is in -TimeZone, or in the time zone of this computer.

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

### -ExternalAudience
Senders outside the organization who get the external reply: None, ContactsOnly or All.

```yaml
Type: GraphAutomaticReplyAudience
Parameter Sets: __AllParameterSets
Aliases: None
Possible values: None, ContactsOnly, All

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ExternalMessage
Reply to senders outside the organization, as text or HTML. An empty string removes it.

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

### -InternalMessage
Reply to senders in the organization, as text or HTML. An empty string removes it.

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

### -RetryCount
Number of times to repeat the request after throttling, a server error (5xx) or a lost connection.

```yaml
Type: Int32
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RetryDelayMilliseconds
Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead.

```yaml
Type: Int32
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Start
Start of the schedule. It is used while the status is Scheduled. A time without an offset is in -TimeZone, or in the time zone of this computer.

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

### -Status
Disabled, AlwaysEnabled, or Scheduled to answer only between Start and End.

```yaml
Type: GraphAutomaticReplyStatus
Parameter Sets: __AllParameterSets
Aliases: None
Possible values: Disabled, AlwaysEnabled, Scheduled

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -TimeoutSeconds
Request timeout in seconds.

```yaml
Type: Int32
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -TimeZone
Time zone Start and End are in, such as "Central European Standard Time". PowerShell 7 also accepts names such as "Europe/Warsaw". Give plain times with it, not Get-Date, which already is in the time zone of this computer.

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

### -UserPrincipalName
User principal name of the mailbox.

```yaml
Type: String
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### CommonParameters
This cmdlet supports the common parameters: -Debug, -ErrorAction, -ErrorVariable, -InformationAction, -InformationVariable, -OutVariable, -OutBuffer, -PipelineVariable, -Verbose, -WarningAction, and -WarningVariable. For more information, see [about_CommonParameters](http://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

- `Mailozaurr.PowerShell.GraphConnectionInfo`: Represents an authenticated Microsoft Graph connection.

## OUTPUTS

- `Mailozaurr.GraphAutomaticReplies`

## RELATED LINKS

- None
