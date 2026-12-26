Describe 'Get-GraphEvent' {
    It 'Fails when Graph connection missing' {
        { Get-GraphEvent -UserPrincipalName 'u' } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }
}
