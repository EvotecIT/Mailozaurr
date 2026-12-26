Describe 'Set-GraphEvent' {
    It 'Fails when Graph connection missing' {
        $ev = [Mailozaurr.GraphEvent]::new()
        { Set-GraphEvent -UserPrincipalName 'u' -EventId 'id' -Event $ev } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }
}
