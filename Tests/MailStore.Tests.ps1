Describe 'OfficeIMO.Email mail-store workflows' {
    BeforeAll {
        $script:previousDevelopmentMode = $env:MAILOZAURR_DEVELOPMENT
        if ([string]::IsNullOrWhiteSpace($env:MAILOZAURR_TEST_MODULE_PATH)) {
            $env:MAILOZAURR_DEVELOPMENT = '1'
            $modulePath = Resolve-Path "$PSScriptRoot/../Mailozaurr.psd1"
        } else {
            $modulePath = Resolve-Path $env:MAILOZAURR_TEST_MODULE_PATH
        }
        Remove-Module Mailozaurr -Force -ErrorAction SilentlyContinue
        Import-Module $modulePath -Force -ErrorAction Stop

        $script:WriteEml = {
            param(
                [string] $Path,
                [string] $Subject,
                [string] $Body,
                [string] $MessageId
            )

            @(
                'From: Alice <alice@example.com>'
                'To: Bob <bob@example.com>'
                "Subject: $Subject"
                'Date: Mon, 21 Jun 2021 10:00:00 +0000'
                "Message-ID: <$MessageId>"
                'MIME-Version: 1.0'
                'Content-Type: text/plain; charset=utf-8'
                ''
                $Body
            ) -join "`r`n" | Set-Content -LiteralPath $Path -NoNewline
        }

        $script:sourceOne = Join-Path $TestDrive 'source-one'
        $script:sourceTwo = Join-Path $TestDrive 'source-two'
        New-Item -ItemType Directory -Path $script:sourceOne, $script:sourceTwo | Out-Null
        & $script:WriteEml (Join-Path $script:sourceOne 'invoice.eml') 'Invoice 2026' 'Renewal contract body' 'invoice@example.test'
        & $script:WriteEml (Join-Path $script:sourceOne 'project.eml') 'Project update' 'Budget planning body' 'project@example.test'
        & $script:WriteEml (Join-Path $script:sourceTwo 'support.eml') 'Support handoff' 'Customer support body' 'support@example.test'

        $script:pstOne = Join-Path $TestDrive 'source-one.pst'
        $script:pstTwo = Join-Path $TestDrive 'source-two.pst'
        # Build raw MIME fixtures without the optional semantic comparison, then
        # exercise verified PST-to-PST conversion against normalized data below.
        $script:conversionOne = ConvertTo-MailPst $script:sourceOne $script:pstOne -SkipVerification -ErrorAction Stop
        $script:conversionTwo = ConvertTo-MailPst $script:sourceTwo $script:pstTwo -SkipVerification -ErrorAction Stop
        $script:data = Import-MailData $script:pstOne -ErrorAction Stop
    }

    AfterAll {
        if ($null -ne $script:data) {
            $script:data | Close-MailData
        }
        $env:MAILOZAURR_DEVELOPMENT = $script:previousDevelopmentMode
    }

    It 'exports the complete archive command family' {
        $commands = @(
            'Import-MailData'
            'Close-MailData'
            'Get-MailStoreFolder'
            'Get-MailStoreItem'
            'Search-MailStore'
            'Test-MailStore'
            'Export-MailStore'
            'ConvertTo-MailPst'
            'Export-GraphMailboxToPst'
            'Merge-MailStore'
        )

        foreach ($command in $commands) {
            Get-Command $command -Module Mailozaurr -ErrorAction Stop | Should -Not -BeNullOrEmpty
        }
    }

    It 'creates Unicode PST output from mailbox directories' {
        $script:pstOne | Should -Exist
        $script:pstTwo | Should -Exist
        $script:conversionOne.SourceFormat.ToString() | Should -Be 'MailboxDirectory'
        $script:conversionOne.ItemsWritten | Should -Be 2
        $script:conversionOne.Verification | Should -BeNullOrEmpty
        $script:conversionTwo.ItemsWritten | Should -Be 1
    }

    It 'keeps single-destination write commands off the pipeline' {
        $convertInput = (Get-Command ConvertTo-MailPst -Module Mailozaurr).Parameters['InputPath']
        $exportInput = (Get-Command Export-MailStore -Module Mailozaurr).Parameters['InputObject']

        @($convertInput.Attributes.ValueFromPipeline) | Should -Not -Contain $true
        @($convertInput.Attributes.ValueFromPipelineByPropertyName) | Should -Not -Contain $true
        @($exportInput.Attributes.ValueFromPipeline) | Should -Not -Contain $true
        @($exportInput.Attributes.ValueFromPipelineByPropertyName) | Should -Not -Contain $true
    }

    It 'verifies a normalized PST conversion before committing it' {
        $verifiedPath = Join-Path $TestDrive 'verified-copy.pst'
        $report = ConvertTo-MailPst $script:pstOne $verifiedPath -ErrorAction Stop

        $verifiedPath | Should -Exist
        $report.Verification.IsSuccessful | Should -BeTrue
        $report.Verification.MatchedItems | Should -Be 2
    }

    It 'splits a store into verified size-limited PST parts that read back completely' {
        $largeSource = Join-Path $TestDrive 'large-source'
        New-Item -ItemType Directory -Path $largeSource | Out-Null
        $body = 'x' * (600 * 1024)
        foreach ($index in 1..3) {
            & $script:WriteEml (Join-Path $largeSource "large-$index.eml") "Large message $index" $body "large-$index@example.test"
        }
        $largePst = Join-Path $TestDrive 'large-source.pst'
        ConvertTo-MailPst $largeSource $largePst -SkipVerification -ErrorAction Stop | Out-Null

        $splitBase = Join-Path $TestDrive 'large-split.pst'
        $report = ConvertTo-MailPst $largePst $splitBase -SplitSizeMB 1 -ErrorAction Stop

        $report.GetType().FullName | Should -Be 'OfficeIMO.Email.Store.EmailStorePstSplitReport'
        $report.IsSuccessful | Should -BeTrue
        $report.ItemsWritten | Should -Be 3
        @($report.Parts).Count | Should -Be 3
        $total = 0
        foreach ($number in 1..3) {
            $partPath = Join-Path $TestDrive ('large-split.part{0:D3}.pst' -f $number)
            $partPath | Should -Exist
            $part = Import-MailData $partPath -ErrorAction Stop
            try {
                $total += @($part | Get-MailStoreItem -MaxItems 10).Count
            } finally {
                $part | Close-MailData
            }
        }
        $total | Should -Be 3
    }

    It 'opens PST data through the unified owner and exposes folders and references' {
        $script:data.Kind.ToString() | Should -Be 'Store'
        $script:data.Store.Format.ToString() | Should -Be 'Pst'
        @($script:data | Get-MailStoreFolder).Count | Should -BeGreaterThan 0
        @($script:data | Get-MailStoreItem -MaxItems 10).Count | Should -Be 2
    }

    It 'selectively reads native OfficeIMO store items' {
        $items = @($script:data | Get-MailStoreItem -Read -Parts Metadata,Bodies -MaxItems 10)

        $items.Count | Should -Be 2
        @($items | ForEach-Object { $_.Document.Subject }) | Should -Contain 'Invoice 2026'
        @($items | ForEach-Object { $_.Document.Body.Text }) | Should -Contain 'Renewal contract body'
    }

    It 'supports bounded metadata and content search' {
        $metadata = @($script:data | Search-MailStore -SubjectContains 'invoice' -MaxResults 10)
        $content = @($script:data | Search-MailStore -Term 'renewal','contract' -MatchMode AllTerms -ResultsOnly)

        $metadata.Count | Should -Be 1
        $metadata[0].Summary.Subject | Should -Be 'Invoice 2026'
        $content.Count | Should -Be 1
        $content[0].Summary.Subject | Should -Be 'Invoice 2026'
        $content[0].Snippet | Should -Match 'Renewal contract'
    }

    It 'continues bounded content search from the native checkpoint' {
        $first = $script:data | Search-MailStore -Term 'body' -Fields Bodies -MaxItemsScanned 1
        $second = $script:data | Search-MailStore -Term 'body' -Fields Bodies -MaxItemsScanned 1 -ResumeFrom $first.NextCheckpoint

        $first.IsComplete | Should -BeFalse
        $first.NextCheckpoint.ItemOffset | Should -Be 1
        $first.Results.Count | Should -Be 1
        $second.IsComplete | Should -BeTrue
        $second.Results.Count | Should -Be 1
        $second.Results[0].Reference.Id | Should -Not -Be $first.Results[0].Reference.Id
    }

    It 'passes custom reader bounds into conversion and per-source merge inputs' {
        $boundedConversionPath = Join-Path $TestDrive 'bounded-conversion.pst'
        $boundedMergePath = Join-Path $TestDrive 'bounded-merge.pst'
        $oneByteReader = [OfficeIMO.Email.Store.EmailStoreReaderOptions] @{ MaxInputBytes = 1 }

        { ConvertTo-MailPst $script:pstOne $boundedConversionPath -StoreReaderOptions $oneByteReader -ErrorAction Stop } | Should -Throw
        $boundedConversionPath | Should -Not -Exist

        $perSourceReaders = @($oneByteReader, [OfficeIMO.Email.Store.EmailStoreReaderOptions]::new())
        { Merge-MailStore $script:pstOne, $script:pstTwo $boundedMergePath -StoreReaderOptions $perSourceReaders -StopOnSourceError -ErrorAction Stop } | Should -Throw
        $boundedMergePath | Should -Not -Exist
    }

    It 'returns a complete native validation report' {
        $report = $script:data | Test-MailStore -VerifyStructuralIntegrity -MaxItems 10

        $report.IsValid | Should -BeTrue
        $report.IsComplete | Should -BeTrue
        $report.ItemsScanned | Should -Be 2
        $report.StructuralIntegritySupported | Should -BeTrue
    }

    It 'exports message directories and aggregate or native mailbox formats' {
        $emlDirectory = Join-Path $TestDrive 'eml-export'
        $mboxPath = Join-Path $TestDrive 'export.mbox'
        $maildirPath = Join-Path $TestDrive 'maildir-export'
        $emlxPath = Join-Path $TestDrive 'emlx-export'

        # The attached message has a Bcc field. Leaving it out breaks the signature around it.
        $signedPath = Join-Path $TestDrive 'signed.mbox'
        [IO.File]::WriteAllText($signedPath, "From a@example.test Thu Jan  2 08:00:00 2020`nFrom: a@example.test`nSubject: Signed`nMIME-Version: 1.0`nContent-Type: multipart/signed; protocol=`"application/pkcs7-signature`"; micalg=sha-256; boundary=x`n`n--x`nContent-Type: message/rfc822`n`nFrom: b@example.test`nBcc: c@example.test`nSubject: Attached`n`nBody`n--x`nContent-Type: application/pkcs7-signature; name=smime.p7s`nContent-Transfer-Encoding: base64`n`nAAAA`n--x--`n`n")
        $signed = Import-MailData $signedPath -ErrorAction Stop
        try {
            { Export-MailStore -InputObject $signed -OutputPath $mboxPath -Format Mbox -ErrorAction Stop } | Should -Throw '*EMAIL_STORE_MBOX_STRICT_REJECTED*'
        } finally {
            $signed | Close-MailData
        }
        Test-Path -LiteralPath $mboxPath | Should -BeFalse

        $eml = Export-MailStore -InputObject $script:data -OutputPath $emlDirectory -Format Eml -Flatten -AllowLoss -ErrorAction Stop
        $mbox = Export-MailStore -InputObject $script:data -OutputPath $mboxPath -Format Mbox -AllowLoss -ErrorAction Stop
        $maildir = Export-MailStore -InputObject $script:data -OutputPath $maildirPath -Format Maildir -Flatten -AllowLoss -ErrorAction Stop
        $emlx = Export-MailStore -InputObject $script:data -OutputPath $emlxPath -Format Emlx -Flatten -AllowLoss -ErrorAction Stop

        $eml.ItemsWritten | Should -Be 2
        $mbox.ItemsWritten | Should -Be 2
        $maildir.ItemsWritten | Should -Be 2
        $emlx.ItemsWritten | Should -Be 2
        $mboxPath | Should -Exist

        $mboxData = Import-MailData $mboxPath -ErrorAction Stop
        try {
            $mboxData.Store.Format.ToString() | Should -Be 'Mbox'
            @($mboxData | Get-MailStoreItem).Count | Should -Be 2
        } finally {
            $mboxData | Close-MailData
        }
    }

    It 'copies a DKIM-signed message as <Format>' -ForEach @{ Format = 'Eml' }, @{ Format = 'Mbox' }, @{ Format = 'Maildir' } {
        $source = Join-Path $TestDrive "dkim-$Format.mbox"
        [IO.File]::WriteAllText($source, "From a@example.test Thu Jan  2 08:00:00 2020`nDKIM-Signature: v=1; a=rsa-sha256; d=example.test; s=s; h=From:Subject; bh=AAAA; b=AAAA`nFrom: a@example.test`nDate: Thu, 02 Jan 2020 08:00:00 +0000`nSubject: News`n`nBody`n`n")
        $data = Import-MailData $source -ErrorAction Stop
        try {
            $report = Export-MailStore -InputObject $data -OutputPath (Join-Path $TestDrive "dkim-out-$Format") -Format $Format -WarningVariable warnings -ErrorAction Stop
        } finally {
            $data | Close-MailData
        }

        $report.ItemsWritten | Should -Be 1
        $warnings | Should -BeNullOrEmpty
        [IO.File]::ReadAllText(($report.Entries[0].DestinationPath)) | Should -Match 'DKIM-Signature: v=1; a=rsa-sha256; d=example.test; s=s; h=From:Subject; bh=AAAA; b=AAAA'
    }

    It 'copies a <Kind> message with an attached text to mbox without AllowLoss' -ForEach @(
        @{ Kind = 'DKIM'; Signature = 'DKIM-Signature: v=1; a=rsa-sha256; d=example.test; s=s; h=From:Subject; bh=AAAA; b=AAAA' }
        @{ Kind = 'S/MIME'; Signature = 'Content-Type: multipart/signed; protocol="application/pkcs7-signature"; micalg=sha-256; boundary=signed' }
    ) {
        $folder = Join-Path $TestDrive "text-$($Kind -replace '\W')"
        $null = 'cur', 'new', 'tmp' | ForEach-Object { New-Item -ItemType Directory -Path (Join-Path $folder $_) -Force }
        $content = "Content-Type: multipart/mixed; boundary=parts`n`n--parts`nContent-Type: text/plain`n`nBody`n--parts`nContent-Type: text/plain; name=a.txt`nContent-Disposition: attachment; filename=a.txt`n`none`ntwo`n--parts--`n"
        if ($Kind -eq 'S/MIME') {
            $content = "$Signature`n`n--signed`n$content`n--signed`nContent-Type: application/pkcs7-signature; name=smime.p7s`nContent-Transfer-Encoding: base64`n`nAAAA`n--signed--`n"
        } else {
            $content = "$Signature`n$content"
        }
        $message = "From: a@example.test`nTo: b@example.test`nDate: Thu, 02 Jan 2020 08:00:00 +0000`nSubject: News`nMIME-Version: 1.0`n$content"
        [IO.File]::WriteAllText((Join-Path (Join-Path $folder 'cur') '1.host'), $message.Replace("`n", "`r`n"))
        $mbox = "$folder.mbox"
        $data = Import-MailData $folder -ErrorAction Stop
        try {
            $report = Export-MailStore -InputObject $data -OutputPath $mbox -Format Mbox -WarningVariable warnings -ErrorAction Stop
        } finally {
            $data | Close-MailData
        }

        $report.ItemsWritten | Should -Be 1
        $warnings | Should -BeNullOrEmpty
        # The export only adds the time the message was received to its header.
        ([IO.File]::ReadAllText($mbox) -replace '(?m)^X-OfficeIMO-Received-Time: .*\n').Contains($message) | Should -BeTrue
    }

    It 'leaves out a DKIM signature with a warning when the message has to be written again' {
        $folder = Join-Path $TestDrive 'dkim-source'
        New-Item -ItemType Directory -Path $folder | Out-Null
        $source = Join-Path $folder 'message.eml'
        [IO.File]::WriteAllText($source, "DKIM-Signature: v=1; a=rsa-sha256; d=example.test; s=s; h=From:Subject; bh=AAAA; b=AAAA`r`nFrom: a@example.test`r`nTo: b@example.test`r`nDate: Thu, 02 Jan 2020 08:00:00 +0000`r`nSubject: News`r`n`r`nBody`r`n")
        $pst = Join-Path $TestDrive 'dkim.pst'
        $msg = Join-Path $TestDrive 'dkim.msg'
        $null = ConvertTo-MailPst $folder $pst -WarningAction SilentlyContinue -ErrorAction Stop
        Import-MailFile $source | Export-MailFile -OutputPath $msg -ErrorAction Stop
        $data = Import-MailData $pst -ErrorAction Stop
        try {
            $report = Export-MailStore -InputObject $data -OutputPath (Join-Path $TestDrive 'dkim-pst') -Format Eml -WarningVariable storeWarnings -WarningAction SilentlyContinue -ErrorAction Stop
        } finally {
            $data | Close-MailData
        }
        $converted = ConvertFrom-MsgToEml $msg (Join-Path $TestDrive 'dkim-msg') -WarningVariable convertWarnings -WarningAction SilentlyContinue -ErrorAction Stop
        $file = Join-Path $TestDrive 'dkim-file.eml'
        Import-MailFile $msg | Export-MailFile -OutputPath $file -WarningVariable fileWarnings -WarningAction SilentlyContinue -ErrorAction Stop

        foreach ($warnings in $storeWarnings, $convertWarnings, $fileWarnings) {
            $warnings -join "`n" | Should -Match 'EMAIL_TRANSPORT_SIGNATURE_INVALIDATED'
        }
        foreach ($path in $report.Entries[0].DestinationPath, $converted.EmlFile, $file) {
            [IO.File]::ReadAllText($path) | Should -Not -Match 'DKIM-Signature'
        }
    }

    It 'says which files of a directory were left out' {
        $folder = Join-Path $TestDrive 'outlook-files'
        New-Item -ItemType Directory -Path $folder | Out-Null
        Import-MailFile (Join-Path $script:sourceOne 'invoice.eml') | Export-MailFile -OutputPath (Join-Path $folder 'invoice.msg') -AllowLoss -WarningAction SilentlyContinue
        $data = Import-MailData $folder -ErrorAction Stop
        try {
            $null = ConvertTo-MailPst $folder (Join-Path $TestDrive 'left-out.pst') -SkipVerification -WarningVariable convertWarnings -WarningAction SilentlyContinue -ErrorAction Stop
            $null = Merge-MailStore $folder (Join-Path $TestDrive 'left-out-merged.pst') -WarningVariable mergeWarnings -WarningAction SilentlyContinue -ErrorAction Stop
            $null = Export-MailStore -InputObject $data -OutputPath (Join-Path $TestDrive 'left-out-export') -Format Eml -AllowLoss -WarningVariable exportWarnings -WarningAction SilentlyContinue -ErrorAction Stop
            $null = $data | Search-MailStore -WarningVariable searchWarnings -WarningAction SilentlyContinue -ErrorAction Stop
        } finally {
            $data | Close-MailData
        }

        foreach ($warnings in $convertWarnings, $mergeWarnings, $exportWarnings, $searchWarnings) {
            $warnings -join "`n" | Should -Match 'EMAIL_STORE_DIRECTORY_MAIL_FILES_NOT_READ.*1 \.msg'
        }
    }

    It 'merges multiple read-only stores into one PST' {
        $mergedPath = Join-Path $TestDrive 'merged.pst'
        $report = Merge-MailStore $script:pstOne, $script:pstTwo $mergedPath -ErrorAction Stop

        $mergedPath | Should -Exist
        $report.ItemsWritten | Should -Be 3
        $report.ItemsSkipped | Should -Be 0
    }

    It 'does not create export, conversion, or merge output under WhatIf' {
        $exportPath = Join-Path $TestDrive 'whatif-export'
        $conversionPath = Join-Path $TestDrive 'whatif-conversion.pst'
        $mergePath = Join-Path $TestDrive 'whatif-merge.pst'

        Export-MailStore -InputObject $script:data -OutputPath $exportPath -Format Eml -WhatIf
        ConvertTo-MailPst $script:pstOne $conversionPath -WhatIf
        ConvertTo-MailPst $script:pstOne $conversionPath -SplitSizeMB 1 -WhatIf
        Merge-MailStore $script:pstOne, $script:pstTwo $mergePath -WhatIf

        $exportPath | Should -Not -Exist
        $conversionPath | Should -Not -Exist
        Join-Path $TestDrive 'whatif-conversion.part001.pst' | Should -Not -Exist
        $mergePath | Should -Not -Exist
    }

    It 'discovers standalone calendar and contact artifacts' {
        $icsPath = Join-Path $TestDrive 'meeting.ics'
        $vcfPath = Join-Path $TestDrive 'contact.vcf'
        @(
            'BEGIN:VCALENDAR'
            'VERSION:2.0'
            'BEGIN:VEVENT'
            'UID:meeting@example.test'
            'DTSTART:20260720T090000Z'
            'SUMMARY:Planning'
            'END:VEVENT'
            'END:VCALENDAR'
        ) -join "`r`n" | Set-Content -LiteralPath $icsPath -NoNewline
        @(
            'BEGIN:VCARD'
            'VERSION:4.0'
            'FN:Ada Lovelace'
            'EMAIL:ada@example.test'
            'END:VCARD'
        ) -join "`r`n" | Set-Content -LiteralPath $vcfPath -NoNewline

        $calendar = Import-MailData $icsPath -ErrorAction Stop
        $contact = Import-MailData $vcfPath -ErrorAction Stop
        try {
            $calendar.Kind.ToString() | Should -Be 'Calendar'
            $calendar.Calendar.GetComponents('VEVENT').Count | Should -Be 1
            $contact.Kind.ToString() | Should -Be 'Contact'
            $contact.Contact.Cards.Count | Should -Be 1
        } finally {
            $calendar | Close-MailData
            $contact | Close-MailData
        }
    }

    It 'closes imported store ownership explicitly' {
        $owned = Import-MailData $script:pstTwo -ErrorAction Stop
        $owned | Close-MailData

        { $owned | Get-MailStoreItem -ErrorAction Stop } | Should -Throw
    }
}
