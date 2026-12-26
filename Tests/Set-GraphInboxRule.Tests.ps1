Describe 'Set-GraphInboxRule' {
    It 'Fails when Graph connection missing' {
        { Set-GraphInboxRule -UserPrincipalName 'u' -RuleId 'id' -Rule @{displayName='x'} -WhatIf } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }
}
