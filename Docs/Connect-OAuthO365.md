---
external help file: Mailozaurr-help.xml
Module Name: Mailozaurr
online version: https://github.com/EvotecIT/MailoZaurr
schema: 2.0.0
---
# Connect-OAuthO365
## SYNOPSIS
Obtains an OAuth2 access token for a Microsoft 365 mailbox for use with IMAP, POP3 or SMTP.

## SYNTAX
### Interactive (Default)
```powershell
Connect-OAuthO365 -ClientID <string> -TenantID <string> [-Login <string>] [-RedirectUri <string>] [-Scopes <string[]>] [-Cloud <MicrosoftCloud>] [<CommonParameters>]
```

### ClientSecret
```powershell
Connect-OAuthO365 -Login <string> -ClientID <string> -TenantID <string> -ClientSecretSecureString <securestring> [-Cloud <MicrosoftCloud>] [<CommonParameters>]
```

### ClientSecretSecretManagement
```powershell
Connect-OAuthO365 -Login <string> -ClientID <string> -TenantID <string> -ClientSecretSecretName <string> [-ClientSecretVaultName <string>] [-Cloud <MicrosoftCloud>] [<CommonParameters>]
```

### Certificate
```powershell
Connect-OAuthO365 -Login <string> -ClientID <string> -TenantID <string> -CertificatePath <string> [-CertificatePasswordSecureString <securestring>] [-Cloud <MicrosoftCloud>] [<CommonParameters>]
```

### CertificateSecretManagement
```powershell
Connect-OAuthO365 -Login <string> -ClientID <string> -TenantID <string> -CertificatePath <string> -CertificatePasswordSecretName <string> [-CertificatePasswordVaultName <string>] [-Cloud <MicrosoftCloud>] [<CommonParameters>]
```

### CertificatePem
```powershell
Connect-OAuthO365 -Login <string> -ClientID <string> -TenantID <string> -CertificatePemPath <string> [-Cloud <MicrosoftCloud>] [<CommonParameters>]
```

## DESCRIPTION
The Connect-OAuthO365 cmdlet returns a PSCredential object that holds the access token. Use it with Connect-IMAP -OAuth2, Connect-POP3 -OAuth2 or Send-EmailMessage -OAuth2.

Without a client secret or certificate, a user signs in through the browser. With one, the app registration signs in on its own, which suits scheduled scripts and services.

The token lasts about an hour. Run the cmdlet again before each connection in long-running scripts; a token that is still valid is reused. App sign-in needs the application permission SMTP.SendAsApp, IMAP.AccessAsApp or POP.AccessAsApp, and the app's service principal registered in Exchange Online with access to the mailbox.

## EXAMPLES

### EXAMPLE 1
```powershell
Connect-OAuthO365 -Login "user@tenant.onmicrosoft.com" -ClientID "id" -TenantID "tenant"
```


### EXAMPLE 2
```powershell
$credential = Connect-OAuthO365 -Login "alerts@contoso.com" -ClientID "id" -TenantID "tenant" -CertificatePath "C:\Certificates\mail.pfx" -CertificatePasswordSecretName "mail-certificate"
Send-EmailMessage -Server "smtp.office365.com" -Port 587 -SecureSocketOptions StartTls -OAuth2 -Credential $credential -From "alerts@contoso.com" -To "ops@contoso.com" -Subject "Backup" -Text "Done"
```


### EXAMPLE 3
```powershell
$credential = Connect-OAuthO365 -Login "invoices@contoso.com" -ClientID "id" -TenantID "tenant" -ClientSecretSecretName "mail-app"
Connect-IMAP -Server "outlook.office365.com" -OAuth2 -Credential $credential
```


### EXAMPLE 4
```powershell
$credential = Connect-OAuthO365 -Login "invoices@contoso.us" -ClientID "id" -TenantID "tenant" -ClientSecretSecretName "mail-app" -Cloud USGov
Connect-IMAP -Server "outlook.office365.us" -OAuth2 -Credential $credential
```


## PARAMETERS

### -CertificatePasswordSecretName
Name of the PFX password to read with Get-Secret.

```yaml
Type: String
Parameter Sets: CertificateSecretManagement
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificatePasswordSecureString
Password of the PFX file, when it has one.

```yaml
Type: SecureString
Parameter Sets: Certificate
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificatePasswordVaultName
Optional vault name used with Get-Secret for the PFX password.

```yaml
Type: String
Parameter Sets: CertificateSecretManagement
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificatePath
Signs in as the app with this PFX certificate instead of a user.

```yaml
Type: String
Parameter Sets: Certificate, CertificateSecretManagement
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -CertificatePemPath
Signs in as the app with a PEM file that holds the certificate and its private key. Needs PowerShell 7.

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

### -ClientID
Specifies the OAuth2 client ID from the Microsoft Entra app registration.

```yaml
Type: String
Parameter Sets: Interactive, ClientSecret, ClientSecretSecretManagement, Certificate, CertificateSecretManagement, CertificatePem
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ClientSecretSecretName
Signs in as the app with a client secret that Get-Secret returns for this name.

```yaml
Type: String
Parameter Sets: ClientSecretSecretManagement
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ClientSecretSecureString
Signs in as the app with this client secret instead of a user.

```yaml
Type: SecureString
Parameter Sets: ClientSecret
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ClientSecretVaultName
Optional vault name used with Get-Secret for the client secret.

```yaml
Type: String
Parameter Sets: ClientSecretSecretManagement
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Cloud
Microsoft 365 cloud of the tenant: Global, USGov (GCC High), USGovDoD or China (21Vianet). The names are the ones Connect-MgGraph uses. GCC tenants use Global. It decides where to sign in. Connect to the mail server of the same cloud: outlook.office365.us, outlook-dod.office365.us, or partner.outlook.cn and smtp.partner.outlook.cn.

```yaml
Type: MicrosoftCloud
Parameter Sets: Interactive, ClientSecret, ClientSecretSecretManagement, Certificate, CertificateSecretManagement, CertificatePem
Aliases: Environment
Possible values: Global, USGov, USGovDoD, China

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Login
Specifies the login (user principal name) for the Office 365 account. Optional for a user: without it, the first account that already signed in on this computer is used, or the browser asks for one. Name the account to be sure which mailbox you connect to. Required for an app: the mailbox to open or send from.

```yaml
Type: String
Parameter Sets: Interactive, ClientSecret, ClientSecretSecretManagement, Certificate, CertificateSecretManagement, CertificatePem
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -RedirectUri
Specifies the redirect URI for the OAuth2 flow. Default is the recommended Microsoft URI of the cloud.

```yaml
Type: String
Parameter Sets: Interactive
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Scopes
Specifies the OAuth2 scopes to request. Default includes the IMAP, POP, and SMTP permissions of the cloud.

```yaml
Type: String[]
Parameter Sets: Interactive
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -TenantID
Specifies the Microsoft Entra tenant ID (Directory ID).

```yaml
Type: String
Parameter Sets: Interactive, ClientSecret, ClientSecretSecretManagement, Certificate, CertificateSecretManagement, CertificatePem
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

- `None`

## OUTPUTS

- `System.Management.Automation.PSCredential`

## RELATED LINKS

- CmdletConnectIMAP
- [Mailozaurr Documentation](https://github.com/EvotecIT/Mailozaurr)
