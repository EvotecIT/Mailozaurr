Describe 'Remove-GraphMessage' {
    It 'Fails when Graph connection missing' {
        { Remove-GraphMessage -UserPrincipalName 'u' -MessageId 'id' -WhatIf } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }
}
