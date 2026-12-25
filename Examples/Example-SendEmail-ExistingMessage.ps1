Import-Module $PSScriptRoot\..\Mailozaurr.psd1 -Force

$smtp = @{ Server = 'smtp.example.com'; Port = 587; SecureSocketOptions = 'StartTls'; Credential = Get-Credential }

# Show who would get the message, then send it to the recipients in the file
Send-EmailMessage @smtp -Message "$PSScriptRoot\Input\invoice.eml" -WhatIf
Send-EmailMessage @smtp -Message "$PSScriptRoot\Input\invoice.eml"

# Send every Outlook message in a folder to somebody else, as yourself
Get-ChildItem "$PSScriptRoot\Input" -Filter *.msg |
    Send-EmailMessage @smtp -From 'support@example.com' -To 'archive@example.com'

# Reply to a message on disk
$mail = Import-MailFile "$PSScriptRoot\Input\question.eml"
try {
    $from = [OfficeIMO.Email.EmailAddress]::new('support@example.com', 'Support')
    [OfficeIMO.Email.EmailComposer]::Reply($mail.OfficeDocument, $from, 'It is fixed now.') | Send-EmailMessage @smtp
} finally {
    $mail.Dispose()
}
