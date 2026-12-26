---
external help file: Mailozaurr-help.xml
Module Name: Mailozaurr
online version: https://github.com/EvotecIT/MailoZaurr
schema: 2.0.0
---
# Add-GraphMailboxPermission
## SYNOPSIS
Adds mailbox permissions via Microsoft Graph.

## SYNTAX
### Graph
```powershell
Add-GraphMailboxPermission -UserPrincipalName <string> -Permission <hashtable[]> [-Connection <GraphConnectionInfo>] [-MgGraphRequest] [-TimeoutSeconds <int>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

### Object
```powershell
Add-GraphMailboxPermission -UserPrincipalName <string> -MailboxPermission <GraphMailboxPermission[]> [-Connection <GraphConnectionInfo>] [-MgGraphRequest] [-TimeoutSeconds <int>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

### Csv
```powershell
Add-GraphMailboxPermission -UserPrincipalName <string> -CsvPath <string> [-Connection <GraphConnectionInfo>] [-MgGraphRequest] [-TimeoutSeconds <int>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

## DESCRIPTION
Adds mailbox permissions via Microsoft Graph.

## EXAMPLES

### EXAMPLE 1
```powershell
Add-GraphMailboxPermission -UserPrincipalName 'Name' -CsvPath 'C:\Path'
```


### EXAMPLE 2
```powershell
Add-GraphMailboxPermission -UserPrincipalName 'Name' -Permission @{ roles = @('read'); grantedTo = @{ user = 'Value' } }
```


### EXAMPLE 3
```powershell
Add-GraphMailboxPermission -UserPrincipalName 'Name' -CsvPath 'C:\Path' -MgGraphRequest
```


## PARAMETERS

### -Connection
Graph connection information.

```yaml
Type: GraphConnectionInfo
Parameter Sets: Graph, Object, Csv
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: True (ByValue)
Accept wildcard characters: False
```

### -CsvPath
Path to a CSV file containing permission definitions.

```yaml
Type: String
Parameter Sets: Csv
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -MailboxPermission
Mailbox permission objects provided via the pipeline.

```yaml
Type: GraphMailboxPermission[]
Parameter Sets: Object
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: True (ByValue)
Accept wildcard characters: False
```

### -MgGraphRequest
Uses Invoke-MgGraphRequest with the sign-in of Connect-MgGraph. Use either this or -Connection, not both.

```yaml
Type: SwitchParameter
Parameter Sets: Graph, Object, Csv
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Permission
Permission definitions when using the Graph parameter set.

```yaml
Type: Hashtable[]
Parameter Sets: Graph
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RetryCount
Number of times to repeat the request when Microsoft Graph throttled it or could not be reached. After a server error (5xx) or a lost connection it is not repeated, because the permission could be added twice. Check the mailbox then. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.

```yaml
Type: Int32
Parameter Sets: Graph, Object, Csv
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RetryDelayMilliseconds
Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead. With -MgGraphRequest, Invoke-MgGraphRequest decides about retries.

```yaml
Type: Int32
Parameter Sets: Graph, Object, Csv
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -TimeoutSeconds
Timeout for Graph requests in seconds.

```yaml
Type: Int32
Parameter Sets: Graph, Object, Csv
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -UserPrincipalName
User principal name of the mailbox owner.

```yaml
Type: String
Parameter Sets: Graph, Object, Csv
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

- `Mailozaurr.GraphMailboxPermission[]`
- `Mailozaurr.PowerShell.GraphConnectionInfo`: Represents an authenticated Microsoft Graph connection.

## OUTPUTS

- `None`

## RELATED LINKS

- None
