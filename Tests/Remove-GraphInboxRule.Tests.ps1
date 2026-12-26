Describe 'Remove-GraphInboxRule' {
    It 'Fails when Graph connection missing' {
        { Remove-GraphInboxRule -UserPrincipalName 'u' -RuleId 'id' -WhatIf } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }
}
