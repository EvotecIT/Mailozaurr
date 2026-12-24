Describe 'Mail file paths and conversion errors' {
    BeforeAll {
        $script:previousDevelopmentMode = $env:MAILOZAURR_DEVELOPMENT
        $env:MAILOZAURR_DEVELOPMENT = '1'
        $modulePath = if ($env:MAILOZAURR_TEST_MODULE_PATH) { $env:MAILOZAURR_TEST_MODULE_PATH } else { Resolve-Path "$PSScriptRoot/../Mailozaurr.psd1" }
        Remove-Module Mailozaurr -Force -ErrorAction SilentlyContinue
        Import-Module $modulePath -Force -ErrorAction Stop
    }

    AfterAll {
        $env:MAILOZAURR_DEVELOPMENT = $script:previousDevelopmentMode
    }

    BeforeEach {
        # The PowerShell location differs from the process directory, as it does after any Set-Location.
        $script:folder = (New-Item -ItemType Directory -Path (Join-Path $TestDrive ([guid]::NewGuid()))).FullName
        Push-Location $script:folder
        foreach ($name in 'one', 'two') {
            "From: ada@example.test`r`nTo: ben@example.test`r`nSubject: $name`r`nContent-Type: text/plain`r`n`r`nBody`r`n" |
                Set-Content -LiteralPath (Join-Path $script:folder "$name.eml") -NoNewline
        }
    }

    AfterEach { Pop-Location }

    It 'Import-MailFile reads a path relative to the PowerShell location' {
        $message = Import-MailFile ./one.eml -ErrorAction Stop
        try {
            $message.Subject | Should -Be 'one'
            $message.Format | Should -Be 'Eml'
        } finally { $message.Dispose() }
    }

    It 'Import-MailFile reports an unsupported file type' {
        Set-Content -LiteralPath ./notes.txt -Value 'data'
        Import-MailFile ./notes.txt -ErrorAction SilentlyContinue -ErrorVariable failure | Should -BeNullOrEmpty
        $failure[0].FullyQualifiedErrorId | Should -BeLike 'MailFileTypeNotSupported*'
    }

    It 'Send-EmailMessage finds a relative attachment and warns about missing ones' {
        $send = @{
            From = 'ada@example.test'; To = 'ben@example.test'; Subject = 'Relative'; Text = 'Body'
            Server = '127.0.0.1'; Port = 1; Attachment = './one.eml', './absent.eml', 'nodrive:\absent.eml'
            WarningAction = 'SilentlyContinue'; WarningVariable = 'warnings'
            ErrorAction = 'SilentlyContinue'; WhatIf = $true
        }
        $null = Send-EmailMessage @send
        "$warnings" | Should -Not -BeLike '*one.eml*'
        "$warnings" | Should -BeLike '*absent.eml*nodrive:*'
    }

    It 'converts relative paths and wildcards into a relative folder and back' {
        $toMsg = @(ConvertFrom-EmlToMsg -InputPath ./*.eml -OutputFolder ./msg -ErrorAction Stop)
        $toMsg.Status | Should -Be @($true, $true)
        Join-Path $script:folder 'msg/one.msg' | Should -Exist

        $toEml = ConvertFrom-MsgToEml -InputPath ./msg/two.msg -OutputFolder ./eml -AllowLoss -ErrorAction Stop
        $toEml.Status | Should -BeTrue
        Join-Path $script:folder 'eml/two.eml' | Should -Exist
    }

    It 'converts the other files when a path cannot be resolved' {
        $result = @(ConvertFrom-EmlToMsg -InputPath ./absent/*.eml, ./none*.eml, nodrive:/a.eml, ./one.eml -OutputFolder ./msg -ErrorAction SilentlyContinue -ErrorVariable failure)
        $result.Status | Should -Be @($true)
        $failure.FullyQualifiedErrorId | Should -BeLike 'MailFileNotFound*'
        $failure.TargetObject | Should -Be @('./absent/*.eml', './none*.eml', 'nodrive:/a.eml')
    }

    It 'converts a file with brackets in its name from <Path>' -ForEach @(
        @{ Path = './mail[1].eml' }
        @{ Path = './mail`[1`].eml' }
    ) {
        Copy-Item -LiteralPath ./one.eml -Destination './mail[1].eml'
        (ConvertFrom-EmlToMsg -InputPath $Path -OutputFolder ./msg -ErrorAction Stop).Status | Should -BeTrue
        Test-Path -LiteralPath './msg/mail[1].msg' | Should -BeTrue
    }

    It 'New-TemporaryMailCrypto accepts an unset output path' {
        $crypto = New-TemporaryMailCrypto -Smime -OutputPath $null -ErrorAction Stop
        try { $crypto | Should -Not -BeNullOrEmpty } finally { $crypto.Dispose() }
    }

    It 'Send-EmailMessage follows the location of each piped message' {
        $send = @{
            From = 'ada@example.test'; To = 'ben@example.test'; Server = '127.0.0.1'; Port = 1
            LogPath = './smtp.log'; WarningAction = 'SilentlyContinue'; ErrorAction = 'SilentlyContinue'
        }
        $null = New-Item -ItemType Directory ./first, ./second
        'first', 'second' | ForEach-Object {
            Set-Location (Join-Path $script:folder $_)
            [pscustomobject]@{ Subject = $_; TextBody = 'Body' }
        } | Send-EmailMessage @send | Out-Null
        Join-Path $script:folder 'first/smtp.log' | Should -Exist
        Join-Path $script:folder 'second/smtp.log' | Should -Exist
    }

    It '<Command> returns the failed result and writes an error' -ForEach @(
        @{ Command = 'ConvertFrom-EmlToMsg'; File = 'missing.eml' }
        @{ Command = 'ConvertFrom-MsgToEml'; File = 'missing.msg' }
    ) {
        $result = & $Command -InputPath "./$File" -OutputFolder ./out -ErrorAction SilentlyContinue -ErrorVariable failure

        $result.Status | Should -BeFalse
        $failure[0].FullyQualifiedErrorId | Should -BeLike 'MailFileConversionFailed*'
        $failure[0].TargetObject | Should -Be (Join-Path $script:folder $File)
        { & $Command -InputPath "./$File" -OutputFolder ./out -ErrorAction Stop } | Should -Throw '*does not exist*'
    }

    It 'New-EmailAttachment and Save-MimeMessage agree on a relative path' {
        $message = New-MimeMessage -From 'ada@example.test' -To 'ben@example.test' -Subject 'Relative' -TextBody 'Body'
        Save-MimeMessage -InputObject $message -Path ./attached.eml
        (New-EmailAttachment -Path ./attached.eml).FilePath | Should -Be (Join-Path $script:folder 'attached.eml')
    }
}
