---
external help file: Mailozaurr-help.xml
Module Name: Mailozaurr
online version: https://github.com/EvotecIT/MailoZaurr
schema: 2.0.0
---
# Send-JMAPEmail
## SYNOPSIS
Sends an email through a JMAP profile.

## SYNTAX
### __AllParameterSets
```powershell
Send-JMAPEmail [-ProfileId] <string> [-Message <Object>] [-To <string[]>] [-Cc <string[]>] [-Bcc <string[]>] [-From <string>] [-ReplyTo <string[]>] [-Subject <string>] [-Text <string>] [-HTML <string>] [-Attachment <string[]>] [-Headers <IDictionary>] [-IdentityId <string>] [-ProfileDirectory <string>] [-SecretDirectory <string>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

## DESCRIPTION
The server has to advertise JMAP submission. Run Test-MailProfile with -Connection -Scope Send to check it.

Recipients refused on an accepted message are listed in RejectedRecipients and written as a warning.
The error id delivery_unconfirmed means the message may have been sent, so confirm the delivery before trying again.
The error's TargetObject has the ProviderMessageId of the created message. A copy that is missing from Sent, or still marked as a draft, doesn't prove it wasn't sent.

## EXAMPLES

### EXAMPLE 1
```powershell
Send-JMAPEmail -ProfileId 'jmap-work' -To 'ops@example.com' -Subject 'Report' -Text 'Attached.' -Attachment '.\report.pdf'
```


### EXAMPLE 2
```powershell
Send-JMAPEmail -ProfileId 'jmap-work' -Message '.\approved.eml'
```


## PARAMETERS

### -Attachment
Files to attach. Wildcards are supported.

```yaml
Type: String[]
Parameter Sets: __AllParameterSets
Aliases: Attachments
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Bcc
Blind-copy recipients.

```yaml
Type: String[]
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Cc
Carbon-copy recipients.

```yaml
Type: String[]
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -From
Sender. The default is the profile's sender or the identity's address.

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

### -Headers
Additional headers.

```yaml
Type: IDictionary
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -HTML
HTML body.

```yaml
Type: String
Parameter Sets: __AllParameterSets
Aliases: Body
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -IdentityId
Sending identity from Get-JMAPIdentity. The default is the profile's jmapIdentityId, then the identity that matches the sender.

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

### -Message
Complete message to send as it is: an EML, MSG, OFT or TNEF file path, the output of Import-MailFile, an OfficeIMO EmailDocument or composed reply, or a MimeKit MimeMessage.

From, To, Cc, Bcc, ReplyTo, Subject and Headers override it, and -To replaces every recipient of the message. On a signed or encrypted message only the recipients can be overridden.

```yaml
Type: Object
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: True (ByValue)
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
JMAP profile identifier.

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

### -ReplyTo
Reply addresses.

```yaml
Type: String[]
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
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

### -Subject
Subject.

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

### -Text
Plain-text body.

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

### -To
Recipients, as an address or "Name <address>".

```yaml
Type: String[]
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

- `Mailozaurr.SendResult`

## RELATED LINKS

- None
