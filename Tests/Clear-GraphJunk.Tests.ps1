Describe 'Clear-GraphJunk' {
    It 'Fails when Graph connection missing with -WhatIf and SkipId' {
        { Clear-GraphJunk -UserPrincipalName 'u' -WhatIf -SkipId '1' } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }

    It 'Fails when Graph connection missing with -Preview and SkipFrom' {
        { Clear-GraphJunk -UserPrincipalName 'u' -Preview -SkipFrom 'a' } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }

    It 'Fails when Graph connection missing with -WhatIf and SkipHasAttachment' {
        { Clear-GraphJunk -UserPrincipalName 'u' -WhatIf -SkipHasAttachment } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }

    It 'Fails when Graph connection missing with -Preview and SkipAttachmentExtension' {
        { Clear-GraphJunk -UserPrincipalName 'u' -Preview -SkipAttachmentExtension 'pdf' } | Should -Throw -ErrorId 'ClientNotConnected,*'
    }
}
