---
external help file: Mailozaurr-help.xml
Module Name: Mailozaurr
online version: https://github.com/EvotecIT/MailoZaurr
schema: 2.0.0
---
# ConvertTo-GraphCredential
## SYNOPSIS
Creates a PSCredential object for Microsoft Graph authentication from client ID, secret, and directory ID.

## SYNTAX
### ClearText (Default)
```powershell
ConvertTo-GraphCredential -ClientId <string> -ClientSecret <string> -DirectoryId <string> [-Cloud <MicrosoftCloud>] [<CommonParameters>]
```

### ManagedIdentity
```powershell
ConvertTo-GraphCredential -ManagedIdentity [-ClientId <string>] [-Cloud <MicrosoftCloud>] [<CommonParameters>]
```

### Encrypted
```powershell
ConvertTo-GraphCredential -ClientId <string> -ClientSecretEncrypted <string> -DirectoryId <string> [-Cloud <MicrosoftCloud>] [<CommonParameters>]
```

### SecureString
```powershell
ConvertTo-GraphCredential -ClientId <string> -ClientSecretSecureString <securestring> -DirectoryId <string> [-Cloud <MicrosoftCloud>] [<CommonParameters>]
```

### SecretManagement
```powershell
ConvertTo-GraphCredential -ClientId <string> -SecretName <string> -DirectoryId <string> [-VaultName <string>] [-Cloud <MicrosoftCloud>] [<CommonParameters>]
```

## DESCRIPTION
The ConvertTo-GraphCredential cmdlet creates a PSCredential object suitable for Microsoft Graph authentication, using the provided client ID, client secret, and directory (tenant) ID. The resulting credential can be used with cmdlets that require Graph authentication.

For new scripts, prefer -ClientSecretSecureString or -SecretName instead of passing the client secret in plain text.

Use this cmdlet to prepare credentials for use with Microsoft Graph cmdlets in automation scenarios. The vault example requires a Get-Secret implementation such as Microsoft.PowerShell.SecretManagement.

## EXAMPLES

### EXAMPLE 1
```powershell
$secret = Read-Host "Graph client secret" -AsSecureString
ConvertTo-GraphCredential -ClientId "id" -ClientSecretSecureString $secret -DirectoryId "tenant"
```


### EXAMPLE 2
```powershell
ConvertTo-GraphCredential -ClientId "id" -SecretName "graph-client-secret" -VaultName "MailSecrets" -DirectoryId "tenant"
```


### EXAMPLE 3
```powershell
$credential = ConvertTo-GraphCredential -ManagedIdentity
Send-EmailMessage -Graph -Credential $credential -From "alerts@contoso.com" -To "ops@contoso.com" -Subject "Backup" -Text "Done"
```


### EXAMPLE 4
```powershell
$credential = ConvertTo-GraphCredential -ClientId "id" -SecretName "graph-client-secret" -DirectoryId "tenant" -Cloud USGov
Send-EmailMessage -Graph -Credential $credential -From "alerts@contoso.us" -To "ops@contoso.us" -Subject "Backup" -Text "Done"
```


## PARAMETERS

### -ClientId
Specifies the client ID for Microsoft Graph authentication. With -ManagedIdentity, the client ID of a user-assigned identity.

```yaml
Type: String
Parameter Sets: ClearText, ManagedIdentity, Encrypted, SecureString, SecretManagement
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ClientSecret
Specifies the client secret in clear text. Use only with the ClearText parameter set.

```yaml
Type: String
Parameter Sets: ClearText
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ClientSecretEncrypted
Specifies the client secret in encrypted form. Use only with the Encrypted parameter set.

```yaml
Type: String
Parameter Sets: Encrypted
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ClientSecretSecureString
Specifies the client secret as a SecureString. Use only with the SecureString parameter set.

```yaml
Type: SecureString
Parameter Sets: SecureString
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Cloud
Microsoft 365 cloud of the tenant: Global, USGov (GCC High), USGovDoD or China (21Vianet). The names are the ones Connect-MgGraph uses. GCC tenants use Global. The credential carries it, so Send-EmailMessage and Connect-EmailGraph need nothing else.

```yaml
Type: MicrosoftCloud
Parameter Sets: ClearText, ManagedIdentity, Encrypted, SecureString, SecretManagement
Aliases: Environment
Possible values: Global, USGov, USGovDoD, China

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -DirectoryId
Specifies the directory (tenant) ID for Microsoft Graph authentication.

```yaml
Type: String
Parameter Sets: ClearText, Encrypted, SecureString, SecretManagement
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ManagedIdentity
Creates a credential for the managed identity of the Azure resource the script runs on. It holds no secret; the token is requested when the credential is used.

```yaml
Type: SwitchParameter
Parameter Sets: ManagedIdentity
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -SecretName
Specifies the name of a secret to resolve using Get-Secret. Use only with the SecretManagement parameter set.

```yaml
Type: String
Parameter Sets: SecretManagement
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -VaultName
Optional vault name used with Get-Secret. Use only with the SecretManagement parameter set.

```yaml
Type: String
Parameter Sets: SecretManagement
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

- `System.Management.Automation.PSCredential`

## RELATED LINKS

- [Mailozaurr Documentation](https://github.com/EvotecIT/Mailozaurr)
