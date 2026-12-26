Describe 'Get-GraphInboxRule' {
    It 'Fails when Graph connection missing' {
        { Get-GraphInboxRule -UserPrincipalName 'u' } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }
}
