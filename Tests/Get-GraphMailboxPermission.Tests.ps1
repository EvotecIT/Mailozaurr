Describe 'Get-GraphMailboxPermission' {
    It 'Fails when Graph connection missing' {
        { Get-GraphMailboxPermission -UserPrincipalName 'u' } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }
}
