Describe 'New-GraphEvent' {
    It 'Fails when Graph connection missing' {
        $ev = [Mailozaurr.GraphEvent]::new()
        { New-GraphEvent -UserPrincipalName 'u' -Event $ev } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }

    It 'Fails when connection missing with builder' {
        $b = New-GraphEventBuilder -Subject 't' -Start (Get-Date) -End (Get-Date)
        { New-GraphEvent -UserPrincipalName 'u' -EventBuilder $b } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }
}
