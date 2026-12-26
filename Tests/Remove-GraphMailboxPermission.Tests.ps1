Describe 'Remove-GraphMailboxPermission' {
    It 'Fails when Graph connection missing' {
        { Remove-GraphMailboxPermission -UserPrincipalName 'u' -PermissionId 'id' -WhatIf } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }

    It 'Fails when using role filter without connection' {
        { Remove-GraphMailboxPermission -UserPrincipalName 'u' -Role Owner -WhatIf } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }
}
