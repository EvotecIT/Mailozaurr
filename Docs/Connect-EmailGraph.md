---
external help file: Mailozaurr-help.xml
Module Name: Mailozaurr
online version: https://github.com/EvotecIT/MailoZaurr
schema: 2.0.0
---
# Connect-EmailGraph
## SYNOPSIS
Connects to Microsoft Graph using a managed identity, application credentials, certificates, device code, or on-behalf-of authentication.

## SYNTAX
### Credential
```powershell
Connect-EmailGraph -Credential <pscredential> [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### ManagedIdentity
```powershell
Connect-EmailGraph -ManagedIdentity [-ClientId <string>] [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### Plain
```powershell
Connect-EmailGraph -ClientId <string> -ClientSecret <string> -DirectoryId <string> [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### Certificate
```powershell
Connect-EmailGraph -ClientId <string> -DirectoryId <string> -CertificatePath <string> -CertificatePassword <string> [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### CertificateBytes
```powershell
Connect-EmailGraph -ClientId <string> -DirectoryId <string> -CertificateBytes <byte[]> -CertificatePassword <string> [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### CertificatePem
```powershell
Connect-EmailGraph -ClientId <string> -DirectoryId <string> -CertificatePemPath <string> [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### DeviceCode
```powershell
Connect-EmailGraph -ClientId <string> -DirectoryId <string> -DeviceCode [-Scopes <string[]>] [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### OnBehalfOf
```powershell
Connect-EmailGraph -ClientId <string> -ClientSecret <string> -DirectoryId <string> -OnBehalfOfToken <string> [-Scopes <string[]>] [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### PlainSecureString
```powershell
Connect-EmailGraph -ClientId <string> -ClientSecretSecureString <securestring> -DirectoryId <string> [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### CertificateSecureString
```powershell
Connect-EmailGraph -ClientId <string> -DirectoryId <string> -CertificatePath <string> -CertificatePasswordSecureString <securestring> [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### CertificateBytesSecureString
```powershell
Connect-EmailGraph -ClientId <string> -DirectoryId <string> -CertificateBytes <byte[]> -CertificatePasswordSecureString <securestring> [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### OnBehalfOfSecureString
```powershell
Connect-EmailGraph -ClientId <string> -ClientSecretSecureString <securestring> -DirectoryId <string> -OnBehalfOfTokenSecureString <securestring> [-Scopes <string[]>] [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### PlainSecretManagement
```powershell
Connect-EmailGraph -ClientId <string> -ClientSecretSecretName <string> -DirectoryId <string> [-ClientSecretVaultName <string>] [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### CertificateSecretManagement
```powershell
Connect-EmailGraph -ClientId <string> -DirectoryId <string> -CertificatePath <string> -CertificatePasswordSecretName <string> [-CertificatePasswordVaultName <string>] [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### CertificateBytesSecretManagement
```powershell
Connect-EmailGraph -ClientId <string> -DirectoryId <string> -CertificateBytes <byte[]> -CertificatePasswordSecretName <string> [-CertificatePasswordVaultName <string>] [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

### OnBehalfOfSecretManagement
```powershell
Connect-EmailGraph -ClientId <string> -ClientSecretSecretName <string> -DirectoryId <string> -OnBehalfOfTokenSecretName <string> [-ClientSecretVaultName <string>] [-OnBehalfOfTokenVaultName <string>] [-Scopes <string[]>] [-Cloud <MicrosoftCloud>] [-RetryCount <int>] [-RetryDelayMilliseconds <int>] [-RetryDelayBackoff <double>] [-TimeoutSeconds <int>] [-MaxConcurrentRequests <int>] [<CommonParameters>]
```

## DESCRIPTION
The Connect-EmailGraph cmdlet creates a Microsoft Graph connection for Mailozaurr cmdlets. It supports managed identity, client secret, certificate, device code, and on-behalf-of flows, and can authenticate directly or from a prebuilt PSCredential.

For new scripts, prefer the SecureString or SecretManagement parameter sets instead of passing secrets and tokens in plain text.

A tenant in the GCC High, DoD or China cloud needs -Cloud, because its app registrations, tokens and Graph server are separate from the worldwide ones. GCC tenants use the worldwide cloud. A managed identity needs no secret. It works on Azure virtual machines, App Service, Functions, Container Apps, Automation accounts and Azure Arc-enabled servers, and the identity needs Microsoft Graph application permissions such as Mail.Send. The vault example requires a Get-Secret implementation such as Microsoft.PowerShell.SecretManagement.

## EXAMPLES

### EXAMPLE 1
```powershell
Connect-EmailGraph -ClientId "id" -DirectoryId "tenant" -ClientSecretSecretName "graph-client-secret" -ClientSecretVaultName "MailSecrets"
```


### EXAMPLE 2
```powershell
$certificatePassword = Read-Host "Certificate password" -AsSecureString
Connect-EmailGraph -ClientId "id" -DirectoryId "tenant" -CertificatePath "cert.pfx" -CertificatePasswordSecureString $certificatePassword
```


### EXAMPLE 3
```powershell
Connect-EmailGraph -ManagedIdentity
```


### EXAMPLE 4
```powershell
$connection = Connect-EmailGraph -ClientId "id" -DirectoryId "tenant" -ClientSecretSecretName "graph-client-secret" -Cloud USGov
Get-EmailGraphFolder -Connection $connection -UserPrincipalName "user@contoso.us"
```


## PARAMETERS

### -CertificateBytes
Raw bytes of a PFX certificate used for authentication.

```yaml
Type: Byte[]
Parameter Sets: CertificateBytes, CertificateBytesSecureString, CertificateBytesSecretManagement
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificatePassword
Password used to decrypt the certificate file.

```yaml
Type: String
Parameter Sets: Certificate, CertificateBytes
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificatePasswordSecretName
Secret name used with Get-Secret for the certificate password.

```yaml
Type: String
Parameter Sets: CertificateSecretManagement, CertificateBytesSecretManagement
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificatePasswordSecureString
Password used to decrypt the certificate file as a SecureString.

```yaml
Type: SecureString
Parameter Sets: CertificateSecureString, CertificateBytesSecureString
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificatePasswordVaultName
Optional vault name used with Get-Secret for the certificate password.

```yaml
Type: String
Parameter Sets: CertificateSecretManagement, CertificateBytesSecretManagement
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificatePath
Path to a PFX certificate used for authentication.

```yaml
Type: String
Parameter Sets: Certificate, CertificateSecureString, CertificateSecretManagement
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificatePemPath
Path to a PEM encoded certificate used for authentication.

```yaml
Type: String
Parameter Sets: CertificatePem
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ClientId
Client (application) identifier. With ManagedIdentity, the client ID of a user-assigned identity.

```yaml
Type: String
Parameter Sets: ManagedIdentity, Plain, Certificate, CertificateBytes, CertificatePem, DeviceCode, OnBehalfOf, PlainSecureString, CertificateSecureString, CertificateBytesSecureString, OnBehalfOfSecureString, PlainSecretManagement, CertificateSecretManagement, CertificateBytesSecretManagement, OnBehalfOfSecretManagement
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ClientSecret
Secret associated with the application (for app-only auth).

```yaml
Type: String
Parameter Sets: Plain, OnBehalfOf
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ClientSecretSecretName
Secret name used with Get-Secret for the application client secret.

```yaml
Type: String
Parameter Sets: PlainSecretManagement, OnBehalfOfSecretManagement
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ClientSecretSecureString
Secret associated with the application (for app-only auth) as a SecureString.

```yaml
Type: SecureString
Parameter Sets: PlainSecureString, OnBehalfOfSecureString
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ClientSecretVaultName
Optional vault name used with Get-Secret for the application client secret.

```yaml
Type: String
Parameter Sets: PlainSecretManagement, OnBehalfOfSecretManagement
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Cloud
Microsoft 365 cloud of the tenant: Global, USGov (GCC High), USGovDoD or China (21Vianet). The names are the ones Connect-MgGraph uses. GCC tenants use Global. The connection carries it, so later commands need nothing.

```yaml
Type: MicrosoftCloud
Parameter Sets: Credential, ManagedIdentity, Plain, Certificate, CertificateBytes, CertificatePem, DeviceCode, OnBehalfOf, PlainSecureString, CertificateSecureString, CertificateBytesSecureString, OnBehalfOfSecureString, PlainSecretManagement, CertificateSecretManagement, CertificateBytesSecretManagement, OnBehalfOfSecretManagement
Aliases: Environment
Possible values: Global, USGov, USGovDoD, China

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Credential
Credential object containing client ID and secret.

```yaml
Type: PSCredential
Parameter Sets: Credential
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -DeviceCode
Use the device code flow for authentication.

```yaml
Type: SwitchParameter
Parameter Sets: DeviceCode
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -DirectoryId
Directory (tenant) identifier.

```yaml
Type: String
Parameter Sets: Plain, Certificate, CertificateBytes, CertificatePem, DeviceCode, OnBehalfOf, PlainSecureString, CertificateSecureString, CertificateBytesSecureString, OnBehalfOfSecureString, PlainSecretManagement, CertificateSecretManagement, CertificateBytesSecretManagement, OnBehalfOfSecretManagement
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ManagedIdentity
Signs in with the managed identity of the Azure resource the script runs on. Add ClientId to use a user-assigned identity.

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

### -MaxConcurrentRequests
Maximum number of concurrent Microsoft Graph requests.

```yaml
Type: Int32
Parameter Sets: Credential, ManagedIdentity, Plain, Certificate, CertificateBytes, CertificatePem, DeviceCode, OnBehalfOf, PlainSecureString, CertificateSecureString, CertificateBytesSecureString, OnBehalfOfSecureString, PlainSecretManagement, CertificateSecretManagement, CertificateBytesSecretManagement, OnBehalfOfSecretManagement
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -OnBehalfOfToken
Access token to use for on-behalf-of authentication.

```yaml
Type: String
Parameter Sets: OnBehalfOf
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -OnBehalfOfTokenSecretName
Secret name used with Get-Secret for the on-behalf-of token.

```yaml
Type: String
Parameter Sets: OnBehalfOfSecretManagement
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -OnBehalfOfTokenSecureString
Access token to use for on-behalf-of authentication as a SecureString.

```yaml
Type: SecureString
Parameter Sets: OnBehalfOfSecureString
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -OnBehalfOfTokenVaultName
Optional vault name used with Get-Secret for the on-behalf-of token.

```yaml
Type: String
Parameter Sets: OnBehalfOfSecretManagement
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RetryCount
Number of times to repeat the sign-in after throttling, a server error (5xx) or a lost connection. It is not used with -DeviceCode and on-behalf-of sign-ins.

```yaml
Type: Int32
Parameter Sets: Credential, ManagedIdentity, Plain, Certificate, CertificateBytes, CertificatePem, DeviceCode, OnBehalfOf, PlainSecureString, CertificateSecureString, CertificateBytesSecureString, OnBehalfOfSecureString, PlainSecretManagement, CertificateSecretManagement, CertificateBytesSecretManagement, OnBehalfOfSecretManagement
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RetryDelayBackoff
Multiplier for increasing retry delay.

```yaml
Type: Double
Parameter Sets: Credential, ManagedIdentity, Plain, Certificate, CertificateBytes, CertificatePem, DeviceCode, OnBehalfOf, PlainSecureString, CertificateSecureString, CertificateBytesSecureString, OnBehalfOfSecureString, PlainSecretManagement, CertificateSecretManagement, CertificateBytesSecretManagement, OnBehalfOfSecretManagement
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RetryDelayMilliseconds
Delay between retries in milliseconds. A longer wait that the server asks for is kept, up to five minutes. When it asks for more, the command reports the error instead. It is not used with -DeviceCode and on-behalf-of sign-ins.

```yaml
Type: Int32
Parameter Sets: Credential, ManagedIdentity, Plain, Certificate, CertificateBytes, CertificatePem, DeviceCode, OnBehalfOf, PlainSecureString, CertificateSecureString, CertificateBytesSecureString, OnBehalfOfSecureString, PlainSecretManagement, CertificateSecretManagement, CertificateBytesSecretManagement, OnBehalfOfSecretManagement
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Scopes
Microsoft Graph permission scopes to request. Without it, the connection gets every permission the app registration has.

```yaml
Type: String[]
Parameter Sets: DeviceCode, OnBehalfOf, OnBehalfOfSecureString, OnBehalfOfSecretManagement
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -TimeoutSeconds
Request timeout for Microsoft Graph operations in seconds.

```yaml
Type: Int32
Parameter Sets: Credential, ManagedIdentity, Plain, Certificate, CertificateBytes, CertificatePem, DeviceCode, OnBehalfOf, PlainSecureString, CertificateSecureString, CertificateBytesSecureString, OnBehalfOfSecureString, PlainSecretManagement, CertificateSecretManagement, CertificateBytesSecretManagement, OnBehalfOfSecretManagement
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

- `Mailozaurr.PowerShell.GraphConnectionInfo`: Represents an authenticated Microsoft Graph connection.

## RELATED LINKS

- None
