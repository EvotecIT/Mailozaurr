Describe 'Add-GraphMailboxPermission' {
    It 'Fails when Graph connection missing' {
        { Add-GraphMailboxPermission -UserPrincipalName 'u' -Permission @{ Role = 'read' } -WhatIf } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }

    It 'Accepts multiple permission objects' {
        $p1 = [Mailozaurr.GraphMailboxPermission]::new()
        $p2 = [Mailozaurr.GraphMailboxPermission]::new()
        { Add-GraphMailboxPermission -UserPrincipalName 'u' -MailboxPermission @($p1,$p2) -WhatIf } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }
}
