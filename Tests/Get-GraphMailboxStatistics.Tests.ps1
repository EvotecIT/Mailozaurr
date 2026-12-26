Describe 'Get-GraphMailboxStatistics' {
    It 'Fails when Graph connection missing' {
        { Get-GraphMailboxStatistics -UserPrincipalName 'u' } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }

    It 'Exposes folder statistics type' {
        [Mailozaurr.GraphMailboxFolderStatistics] | Should -Not -BeNullOrEmpty
    }
}
