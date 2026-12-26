Describe 'Remove-GraphEvent' {
    It 'Fails when Graph connection missing' {
        { Remove-GraphEvent -UserPrincipalName 'u' -EventId 'id' } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }
}
