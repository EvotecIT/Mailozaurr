if ($env:MAILOZAURR_TEST_MODULE_PATH) {
    Remove-Item Env:MAILOZAURR_DEVELOPMENT -ErrorAction SilentlyContinue
    Import-Module $env:MAILOZAURR_TEST_MODULE_PATH -Force
} else {
    $env:MAILOZAURR_DEVELOPMENT = '1'
    Import-Module (Resolve-Path "$PSScriptRoot/../Mailozaurr.psd1") -Force
}

Describe 'Send-EmailMessage - MgGraphRequest attachments' {
    It 'releases staged streams only after an actual MgGraphRequest send attempt' {
        function global:Invoke-MgGraphRequest {
            param(
                [string] $Method,
                [string] $Uri,
                [string] $ContentType,
                [object] $Body,
                [hashtable] $Headers
            )
            return @{}
        }

        $directory = Join-Path $TestDrive 'staged-send'
        [System.IO.Directory]::CreateDirectory($directory) | Out-Null
        $options = [Mailozaurr.Definitions.AttachmentStreamStagingOptions]::new()
        $options.MemoryThresholdBytes = 2
        $options.MaxBytes = 10
        $options.TempDirectory = $directory
        $descriptor = [Mailozaurr.Definitions.StreamAttachmentDescriptor]::new(
            [System.IO.MemoryStream]::new([byte[]] (1, 2, 3, 4, 5)),
            'staged.bin',
            $false,
            $options)
        $descriptor.OpenContentStream().Dispose()
        (Get-ChildItem -LiteralPath $directory -File).Count | Should -Be 1

        try {
            Send-EmailMessage -From 'from@example.com' -To 'to@example.com' -Subject 's' -Body 'b' -MgGraphRequest -Attachment $descriptor -Confirm:$false | Out-Null
        } finally {
            Remove-Item -Path function:global:Invoke-MgGraphRequest -ErrorAction SilentlyContinue
        }

        (Get-ChildItem -LiteralPath $directory -File).Count | Should -Be 0
        { $descriptor.OpenContentStream() } | Should -Throw
    }

    It 'preserves staged streams when MgGraphRequest is skipped by WhatIf' {
        $directory = Join-Path $TestDrive 'staged-whatif'
        [System.IO.Directory]::CreateDirectory($directory) | Out-Null
        $options = [Mailozaurr.Definitions.AttachmentStreamStagingOptions]::new()
        $options.MemoryThresholdBytes = 2
        $options.MaxBytes = 10
        $options.TempDirectory = $directory
        $descriptor = [Mailozaurr.Definitions.StreamAttachmentDescriptor]::new(
            [System.IO.MemoryStream]::new([byte[]] (1, 2, 3, 4, 5)),
            'staged.bin',
            $false,
            $options)
        $descriptor.OpenContentStream().Dispose()

        try {
            Send-EmailMessage -From 'from@example.com' -To 'to@example.com' -Subject 's' -Body 'b' -MgGraphRequest -Attachment $descriptor -WhatIf | Out-Null

            (Get-ChildItem -LiteralPath $directory -File).Count | Should -Be 1
            $stream = $descriptor.OpenContentStream()
            try {
                $stream.Length | Should -Be 5
            } finally {
                $stream.Dispose()
            }
        } finally {
            $descriptor.Dispose()
        }

        (Get-ChildItem -LiteralPath $directory -File).Count | Should -Be 0
    }

    It 'Uploads large attachments to the draft before sending' {
        $script:mgGraphRequestCalls = [System.Collections.Generic.List[object]]::new()

        function global:Invoke-MgGraphRequest {
            param(
                [string] $Method,
                [string] $Uri,
                [string] $ContentType,
                [object] $Body,
                [hashtable] $Headers
            )

            $script:mgGraphRequestCalls.Add([pscustomobject] @{
                    Method      = $Method
                    Uri         = $Uri
                    ContentType = $ContentType
                    Body        = $Body
                    Headers     = $Headers
                })

            if ($Method -eq 'POST' -and $Uri -like '*/mailfolders/drafts/messages') {
                return @{ id = 'draft-id' }
            }
            if ($Method -eq 'POST' -and $Uri -like '*/attachments/createUploadSession') {
                return @{ uploadUrl = 'https://outlook.office.com/session' }
            }
            if ($Method -eq 'POST' -and $Uri -like '*/messages/draft-id/send') {
                return @{}
            }
        }

        $file = Join-Path $TestDrive 'large.bin'
        [System.IO.File]::WriteAllBytes($file, (New-Object byte[] 4000001))

        try {
            Send-EmailMessage -From 'from@example.com' -To 'to@example.com' -Subject 's' -Body 'b' -MgGraphRequest -Attachment $file -Confirm:$false | Out-Null
        } finally {
            Remove-Item -Path function:global:Invoke-MgGraphRequest -ErrorAction SilentlyContinue
        }

        $script:mgGraphRequestCalls.Count | Should -Be 4
        $script:mgGraphRequestCalls[0].Uri | Should -Be 'v1.0/users/from@example.com/mailfolders/drafts/messages'
        $script:mgGraphRequestCalls[1].Uri | Should -Be 'v1.0/users/from%40example.com/messages/draft-id/attachments/createUploadSession'
        $script:mgGraphRequestCalls[2].Method | Should -Be 'PUT'
        $script:mgGraphRequestCalls[2].Uri | Should -Be 'https://outlook.office.com/session'
        $script:mgGraphRequestCalls[2].Headers['Content-Range'].ToString() | Should -Match '^bytes 0-'
        $script:mgGraphRequestCalls[3].Uri | Should -Be 'v1.0/users/from%40example.com/messages/draft-id/send'
    }

    It 'does not send the draft when <Name> says that the upload is incomplete' -ForEach @(
        @{ Name = 'a hashtable'; Answer = @{ nextExpectedRanges = @('0-') } }
        @{ Name = 'an object'; Answer = [pscustomobject] @{ nextExpectedRanges = @('0-') } }
    ) {
        $script:mgGraphRequestCalls = [System.Collections.Generic.List[object]]::new()
        $script:uploadAnswer = $Answer
        function global:Invoke-MgGraphRequest {
            param([string] $Method, [string] $Uri, [string] $ContentType, [object] $Body, [hashtable] $Headers)
            $script:mgGraphRequestCalls.Add("$Method $Uri")
            if ($Uri -like '*/mailfolders/drafts/messages') { return @{ id = 'draft-id' } }
            if ($Uri -like '*/attachments/createUploadSession') { return @{ uploadUrl = 'https://outlook.office.com/session' } }
            if ($Method -eq 'PUT') { return $script:uploadAnswer }
        }
        $file = Join-Path $TestDrive 'incomplete.bin'
        [System.IO.File]::WriteAllBytes($file, (New-Object byte[] 4000001))

        try {
            $result = Send-EmailMessage -From 'from@example.com' -To 'to@example.com' -Subject 's' -Body 'b' -MgGraphRequest -Attachment $file -Confirm:$false -ErrorAction SilentlyContinue
        } finally {
            Remove-Item -Path function:global:Invoke-MgGraphRequest -ErrorAction SilentlyContinue
        }

        $result.Status | Should -BeFalse
        $result.Error | Should -Match 'incomplete'
        $script:mgGraphRequestCalls | Where-Object { $_ -like '*/send' } | Should -BeNullOrEmpty
    }

    It 'uploads nothing to <Address>, outside the cloud of the draft' -ForEach @(
        @{ Address = 'https://upload.example/session' }
        @{ Address = 'https://outlook.office.com/session' }
    ) {
        $script:uploadSession = @{ uploadUrl = $Address; '@odata.context' = 'https://graph.microsoft.us/v1.0/$metadata#microsoft.graph.uploadSession' }
        $script:mgGraphRequestCalls = [System.Collections.Generic.List[string]]::new()

        function global:Invoke-MgGraphRequest {
            param($Method, $Uri, $ContentType, $Body, $Headers)

            $script:mgGraphRequestCalls.Add("$Method $Uri")
            if ($Uri -like '*/createUploadSession') { return $script:uploadSession }
            @{ id = 'draft-id' }
        }

        $file = Join-Path $TestDrive 'elsewhere.bin'
        [System.IO.File]::WriteAllBytes($file, (New-Object byte[] 4000001))

        try {
            $result = Send-EmailMessage -From 'from@example.com' -To 'to@example.com' -Subject 's' -Body 'b' -MgGraphRequest -Attachment $file -Confirm:$false -ErrorAction SilentlyContinue -WarningAction SilentlyContinue
        } finally {
            Remove-Item -Path function:global:Invoke-MgGraphRequest -ErrorAction SilentlyContinue
        }

        $result.Status | Should -BeFalse
        $script:mgGraphRequestCalls | Where-Object { $_ -like 'PUT *' -or $_ -like '*/send' } | Should -BeNullOrEmpty
    }

    It 'adds a sub-3MB file directly when the complete request requires a draft' {
        $script:mgGraphRequestCalls = [System.Collections.Generic.List[object]]::new()

        function global:Invoke-MgGraphRequest {
            param(
                [string] $Method,
                [string] $Uri,
                [string] $ContentType,
                [object] $Body,
                [hashtable] $Headers
            )

            $script:mgGraphRequestCalls.Add([pscustomobject] @{
                    Method = $Method
                    Uri    = $Uri
                    Body   = $Body
                })

            if ($Uri -like '*/mailfolders/drafts/messages') {
                return @{ id = 'draft-id' }
            }
            return @{}
        }

        $file = Join-Path $TestDrive 'small.bin'
        [System.IO.File]::WriteAllBytes($file, (New-Object byte[] 2300000))

        try {
            Send-EmailMessage -From 'from@example.com' -To 'to@example.com' -Subject 's' -Body ('x' * 1000000) -MgGraphRequest -Attachment $file -Confirm:$false | Out-Null
        } finally {
            Remove-Item -Path function:global:Invoke-MgGraphRequest -ErrorAction SilentlyContinue
        }

        $script:mgGraphRequestCalls.Count | Should -Be 3
        $script:mgGraphRequestCalls.Uri | Should -Not -Contain 'v1.0/users/from%40example.com/messages/draft-id/attachments/createUploadSession'
        $script:mgGraphRequestCalls[0].Body | Should -Not -Match '"attachments"'
        $script:mgGraphRequestCalls[1].Uri | Should -Be 'v1.0/users/from%40example.com/messages/draft-id/attachments'
        $script:mgGraphRequestCalls[1].Body | Should -Match '"contentBytes"'
        $script:mgGraphRequestCalls[2].Uri | Should -Be 'v1.0/users/from%40example.com/messages/draft-id/send'
    }

    It 'maps PSCustomObject text-only content to a Graph text body' {
        $script:mgGraphRequestCalls = [System.Collections.Generic.List[object]]::new()

        function global:Invoke-MgGraphRequest {
            param(
                [string] $Method,
                [string] $Uri,
                [string] $ContentType,
                [object] $Body,
                [hashtable] $Headers
            )

            $script:mgGraphRequestCalls.Add([pscustomobject] @{
                    Method = $Method
                    Uri    = $Uri
                    Body   = $Body
                })
            return @{}
        }

        try {
            $content = [pscustomobject] @{
                Subject   = 'Text report'
                PlainText = 'Only the plain-text alternative'
                Headers   = [pscustomobject] @{ 'X-Workflow' = 'text-report' }
            }
            Send-EmailMessage -From 'from@example.com' -To 'to@example.com' -MgGraphRequest -Content $content -Confirm:$false | Out-Null
        } finally {
            Remove-Item -Path function:global:Invoke-MgGraphRequest -ErrorAction SilentlyContinue
        }

        $script:mgGraphRequestCalls.Count | Should -Be 1
        $message = $script:mgGraphRequestCalls[0].Body | ConvertFrom-Json
        $message.message.subject | Should -Be 'Text report'
        $message.message.body.contentType | Should -Be 'Text'
        $message.message.body.content | Should -Be 'Only the plain-text alternative'
        $message.message.internetMessageHeaders.name | Should -Contain 'X-Workflow'
    }

    It 'sends a complete message as MIME to its own recipients' {
        $script:mgGraphRequestCalls = [System.Collections.Generic.List[object]]::new()

        function global:Invoke-MgGraphRequest {
            param(
                [string] $Method,
                [string] $Uri,
                [string] $ContentType,
                [object] $Body,
                [hashtable] $Headers
            )

            $script:mgGraphRequestCalls.Add([pscustomobject] @{ Uri = $Uri; ContentType = $ContentType; Body = $Body })
            return @{}
        }

        $path = Join-Path $TestDrive 'invitation.eml'
        [System.IO.File]::WriteAllText($path, "From: from@example.com`r`nTo: to@example.com`r`nSubject: Invitation`r`nMIME-Version: 1.0`r`n" +
            "Content-Type: text/calendar; method=REQUEST`r`n`r`nBEGIN:VCALENDAR`r`nEND:VCALENDAR`r`n")
        try {
            $result = Get-Item $path | Send-EmailMessage -MgGraphRequest -Confirm:$false
        } finally {
            Remove-Item -Path function:global:Invoke-MgGraphRequest -ErrorAction SilentlyContinue
        }

        $script:mgGraphRequestCalls.Count | Should -Be 1
        $script:mgGraphRequestCalls[0].Uri | Should -BeLike '*/users/from@example.com/sendMail'
        $script:mgGraphRequestCalls[0].ContentType | Should -Be 'text/plain'
        $mime = [System.Text.Encoding]::ASCII.GetString([System.Convert]::FromBase64String($script:mgGraphRequestCalls[0].Body))
        $mime | Should -BeLike "*Content-Type: text/calendar; method=REQUEST`r`n*`r`n`r`nBEGIN:VCALENDAR`r`nEND:VCALENDAR`r`n"
        $result.SentTo | Should -Be 'to@example.com'
    }

    It 'maps generic key-value header collections without exposing collection properties' {
        $script:mgGraphRequestCalls = [System.Collections.Generic.List[object]]::new()

        function global:Invoke-MgGraphRequest {
            param(
                [string] $Method,
                [string] $Uri,
                [string] $ContentType,
                [object] $Body,
                [hashtable] $Headers
            )

            $script:mgGraphRequestCalls.Add([pscustomobject] @{
                    Method = $Method
                    Uri    = $Uri
                    Body   = $Body
                })
            return @{}
        }

        try {
            $headers = [System.Collections.Generic.List[System.Collections.Generic.KeyValuePair[string, string]]]::new()
            $headers.Add([System.Collections.Generic.KeyValuePair[string, string]]::new('X-Workflow', 'generic-list'))
            $content = [pscustomobject] @{
                Subject   = 'Generic headers'
                PlainText = 'body'
                Headers   = [System.Management.Automation.PSObject]::AsPSObject($headers)
            }
            Send-EmailMessage -From 'from@example.com' -To 'to@example.com' -MgGraphRequest -Content $content -Confirm:$false | Out-Null
        } finally {
            Remove-Item -Path function:global:Invoke-MgGraphRequest -ErrorAction SilentlyContinue
        }

        $message = $script:mgGraphRequestCalls[0].Body | ConvertFrom-Json
        $header = $message.message.internetMessageHeaders | Where-Object name -eq 'X-Workflow'
        $header.value | Should -Be 'generic-list'
        $message.message.internetMessageHeaders.name | Should -Not -Contain 'Count'
    }

    It 'keeps explicitly bound headers ahead of generic content headers' {
        $script:mgGraphRequestCalls = [System.Collections.Generic.List[object]]::new()

        function global:Invoke-MgGraphRequest {
            param(
                [string] $Method,
                [string] $Uri,
                [string] $ContentType,
                [object] $Body,
                [hashtable] $Headers
            )

            $script:mgGraphRequestCalls.Add([pscustomobject] @{
                    Method = $Method
                    Uri    = $Uri
                    Body   = $Body
                })
            return @{}
        }

        try {
            $headers = [System.Collections.Generic.List[System.Collections.Generic.KeyValuePair[string, string]]]::new()
            $headers.Add([System.Collections.Generic.KeyValuePair[string, string]]::new('X-Workflow', 'content'))
            $content = [pscustomobject] @{
                Subject   = 'Header override'
                PlainText = 'body'
                Headers   = $headers
            }
            Send-EmailMessage -From 'from@example.com' -To 'to@example.com' -MgGraphRequest -Content $content -Headers @{ 'X-Workflow' = 'explicit' } -Confirm:$false | Out-Null
        } finally {
            Remove-Item -Path function:global:Invoke-MgGraphRequest -ErrorAction SilentlyContinue
        }

        $message = $script:mgGraphRequestCalls[0].Body | ConvertFrom-Json
        $header = $message.message.internetMessageHeaders | Where-Object name -eq 'X-Workflow'
        $header.value | Should -Be 'explicit'
    }

    It 'maps a singleton PSCustomObject attachment from transport-neutral content' {
        $script:mgGraphRequestCalls = [System.Collections.Generic.List[object]]::new()

        function global:Invoke-MgGraphRequest {
            param(
                [string] $Method,
                [string] $Uri,
                [string] $ContentType,
                [object] $Body,
                [hashtable] $Headers
            )

            $script:mgGraphRequestCalls.Add([pscustomobject] @{
                    Method = $Method
                    Uri    = $Uri
                    Body   = $Body
                })
            return @{}
        }

        try {
            $content = [pscustomobject] @{
                Subject     = 'Attachment report'
                Html        = '<p>Attached</p>'
                Attachments = [pscustomobject] @{
                    Data     = [byte[]] (1, 2, 3)
                    FileName = 'report.bin'
                    MimeType = 'application/x-report'
                }
            }
            Send-EmailMessage -From 'from@example.com' -To 'to@example.com' -MgGraphRequest -Content $content -Confirm:$false | Out-Null
        } finally {
            Remove-Item -Path function:global:Invoke-MgGraphRequest -ErrorAction SilentlyContinue
        }

        $message = $script:mgGraphRequestCalls[0].Body | ConvertFrom-Json
        $message.message.attachments.name | Should -Be 'report.bin'
        $message.message.attachments.contentType | Should -Be 'application/x-report'
        $message.message.attachments.contentBytes | Should -Be 'AQID'
    }
}
