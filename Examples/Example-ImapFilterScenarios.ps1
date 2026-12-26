Import-Module $PSScriptRoot\..\Mailozaurr.psd1 -Force

$cred = Get-Credential
$client = Connect-IMAP -Server 'imap.example.com' -Credential $cred -Port 993 -Options Auto

# 1. Find messages with a specific subject
Get-IMAPMessage -Client $client -Subject 'Invoice'

# 2. Messages from a sender in the last 7 days
Get-IMAPMessage -Client $client -FromContains 'alerts@example.com' -Since (Get-Date).AddDays(-7)

# 3. Messages sent to a department mailbox
Get-IMAPMessage -Client $client -ToContains 'sales@example.com'

# 4. High priority messages only
Get-IMAPMessage -Client $client -Priority High

# 5. Messages that have attachments
Get-IMAPMessage -Client $client -HasAttachment

# 6. Delete old reports older than 30 days
Get-IMAPMessage -Client $client -Subject 'Report' -Before (Get-Date).AddDays(-30) -Delete

# 7. Messages with the UIDs 1 to 20. A single -UidStart returns one message
Get-IMAPMessage -Client $client -UidStart 1 -UidEnd 20

# 8. The first five messages in the folder. Positions start at 0
Get-IMAPMessage -Client $client -SequenceStart 0 -SequenceEnd 4

# 9. Messages from the last 24 hours that include attachments
Get-IMAPMessage -Client $client -Since (Get-Date).AddDays(-1) -HasAttachment

# 10. Delete high priority messages from a specific sender
Get-IMAPMessage -Client $client -FromContains 'alerts@example.com' -Priority High -Delete

Disconnect-IMAP -Client $client
