Describe 'New-GraphInboxRule' {
    It 'Fails when Graph connection missing' {
        { New-GraphInboxRule -UserPrincipalName 'u' -Rule @{displayName='x'} } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }

    It 'Fails when connection missing with builder' {
        $b = New-GraphInboxRuleBuilder -DisplayName 'Test' -Sequence 1 -SenderContains 'a@example.com'
        { New-GraphInboxRule -UserPrincipalName 'u' -RuleBuilder $b } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }
}
