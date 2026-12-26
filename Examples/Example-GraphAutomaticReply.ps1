Import-Module .\Mailozaurr.psd1 -Force

# The app registration needs the Microsoft Graph permission MailboxSettings.ReadWrite.
# Add -Cloud USGov, USGovDoD or China for a tenant in one of those clouds.
$connection = Connect-EmailGraph -ClientId '<app id>' -DirectoryId '<tenant id>' -ClientSecretSecretName 'graph-client-secret'

# Somebody is away for the holidays. The times are in the time zone of that person.
$absence = @{
    UserPrincipalName = 'anna@contoso.com'
    Status            = 'Scheduled'
    Start             = '2026-12-24 12:00'
    End               = '2027-01-04 08:00'
    TimeZone          = 'Central European Standard Time'
    InternalMessage   = 'Back on 4 January. Please ask Joe.'
    ExternalMessage   = 'I am away until 4 January.'
    ExternalAudience  = 'All'
}
$connection | Set-GraphAutomaticReply @absence -WhatIf

# Start and End are returned in UTC.
Get-GraphAutomaticReply -UserPrincipalName 'anna@contoso.com' | Select-Object Status, @{ Name = 'Start'; Expression = { $_.Start.LocalDateTime } }, InternalMessage
