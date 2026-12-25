---
external help file: Mailozaurr-help.xml
Module Name: Mailozaurr
online version: https://github.com/EvotecIT/MailoZaurr
schema: 2.0.0
---
# Get-MailChange
## SYNOPSIS
Reads new, changed and deleted messages since an earlier cursor.

## SYNTAX
### __AllParameterSets
```powershell
Get-MailChange [-ProfileId] <string> [[-Cursor] <string>] [-FolderId <string>] [-MailboxId <string>] [-MaxChanges <int>] [-ProfileDirectory <string>] [-SecretDirectory <string>] [<CommonParameters>]
```

## DESCRIPTION
Works with IMAP, Microsoft Graph and Gmail profiles. Store NextCursor after processing the changes and pass it to the next call.
While HasMore is true, another call returns the next page right away.

When ResetRequired is true, the cursor can't be used any more. Discard the local state for that folder and start without a cursor.
For Gmail, synchronize the mailbox in full and start from a new history identifier.

## EXAMPLES

### EXAMPLE 1
```powershell
$Page = Get-MailChange -ProfileId 'imap-work' -FolderId 'INBOX' -Cursor $SavedCursor
```


## PARAMETERS

### -Cursor
NextCursor value from the previous call. Leave it out to list an IMAP or Graph folder from the start. Gmail needs a history identifier.

```yaml
Type: String
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: 1
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -FolderId
Folder or label. The default is the inbox.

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

### -MailboxId
Another mailbox to read with a Graph or Gmail profile.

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

### -MaxChanges
Requested page size.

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

### -ProfileDirectory
Optional directory containing the profile store.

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

### -ProfileId
IMAP, Microsoft Graph or Gmail profile identifier.

```yaml
Type: String
Parameter Sets: __AllParameterSets
Aliases: Id
Possible values:

Required: True
Position: 0
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -SecretDirectory
Optional directory containing the protected secret store.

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

- `None`

## OUTPUTS

- `Mailozaurr.MailChangeFeedResult`

## RELATED LINKS

- None
