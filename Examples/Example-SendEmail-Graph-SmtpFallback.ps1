<#
Configures a global SMTP fallback factory and sends via Graph with fallback enabled.
#>

# The factory runs only after a confirmed rejection or a failure before submission.
$smtpCredential = Get-Credential -Message 'Enter the SMTP fallback credential'
$previousFactory = [Mailozaurr.MailozaurrOptions]::SmtpFallbackFactory
[Mailozaurr.MailozaurrOptions]::SmtpFallbackFactory = {
    param($graph)
    $smtp = [Mailozaurr.Smtp]::new()
    $smtp.ErrorAction = 'Stop'
    try {
        $null = $smtp.Connect('smtp.office365.com', 587, 'StartTls')
        $null = $smtp.Authenticate($smtpCredential.GetNetworkCredential())
        $smtp
    } catch {
        $smtp.Dispose()
        throw
    }
}.GetNewClosure()

$ClientId = 'your-app-id'
$TenantId = 'your-tenant-id'
try {
    $cred = ConvertTo-GraphCredential -ClientId $ClientId -SecretName 'graph-client-secret' -VaultName 'MailSecrets' -DirectoryId $TenantId
    Send-EmailMessage -Graph -EnableSmtpFallback -From 'sender@example.com' -To 'recipient@example.com' `
        -Credential $cred -HTML '<b>Hello via fallback</b>' -Subject 'Graph+SMTP fallback' `
        -RetryCount 4 -RetryDelayMilliseconds 1000 -JitterMilliseconds 500 -MaxDelayMilliseconds 30000
} finally {
    [Mailozaurr.MailozaurrOptions]::SmtpFallbackFactory = $previousFactory
}
