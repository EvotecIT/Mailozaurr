using Mailozaurr.PowerShell;

namespace Mailozaurr.Tests;

[Collection("GraphCollection")]
public sealed class PowerShellDefaultSessionTests {
    [Fact]
    public async Task ImapCommandsUseTheLastConnectionOfTheirRunspace() {
        await using var first = new LoopbackImapMailbox();
        await using var second = new LoopbackImapMailbox();
        PowerShellSmtpDeliveryTests.RunWithMailFiles($$"""
            function Connect-Test($Port) { Connect-IMAP -Server 127.0.0.1 -Port $Port -Options None -UserName joe -Password test-only }
            function Assert-Session($Port, $Step) {
                $uri = try { (Get-IMAPFolder -ErrorAction Stop).Uri } catch { if ($_.FullyQualifiedErrorId -notlike 'ClientNotConnected*') { throw }; 'none' }
                $expected = if ($Port) { "imaps://127.0.0.1:$Port/" } else { 'none' }
                if ($uri -ne $expected) { throw "$Step used $uri instead of $expected" }
            }
            $a = Connect-Test {{first.Port}}
            Assert-Session {{first.Port}} 'The next command'

            # Another runspace has its own session, also while both are open.
            $other = [powershell]::Create()
            $null = $other.AddScript({
                param($module, $port)
                Import-Module $module
                $before = try { (Get-IMAPFolder -ErrorAction Stop).Uri } catch { 'none' }
                $null = Connect-IMAP -Server 127.0.0.1 -Port $port -Options None -UserName joe -Password test-only
                $before
                (Get-IMAPFolder).Uri
            }).AddArgument('{{typeof(CmdletSendEmailMessage).Assembly.Location.Replace("'", "''")}}').AddArgument({{second.Port}})
            $result = $other.Invoke()
            if ("$result" -ne 'none imaps://127.0.0.1:{{second.Port}}/') { throw "The other runspace used: $result $($other.Streams.Error)" }
            Assert-Session {{first.Port}} 'The first runspace'
            $other.Dispose()

            $b = Connect-Test {{second.Port}}
            $null = Get-IMAPFolder -Client $a
            Assert-Session {{second.Port}} 'A command after one with -Client'
            Disconnect-IMAP -Client $a
            Assert-Session {{second.Port}} 'A command after another connection was closed'
            Disconnect-IMAP -Client $b
            Assert-Session $null 'A command after its connection was closed'

            # A failed connection must not leave the next command with the mailbox before it.
            $b = Connect-Test {{second.Port}}
            $null = Connect-Test 1 3>$null
            Assert-Session $null 'A command after a failed connection'

            # Also when the settings are refused before connecting.
            $b = Connect-Test {{second.Port}}
            try { $null = Connect-IMAP -Server 127.0.0.1 -Port {{first.Port}} -UserName joe -Password test-only -Proxy 'not a proxy'; throw 'Connected' } catch { if ("$_" -eq 'Connected') { throw } }
            Assert-Session $null 'A command after a refused proxy'
            Write-Output 'COMMAND_PROOF_PASSED'
            """);
    }

    [Fact]
    public void Pop3CommandsUseTheLastConnection() {
        using var first = new LoopbackPop3Server("First");
        using var second = new LoopbackPop3Server("Second");
        PowerShellSmtpDeliveryTests.RunWithMailFiles($$"""
            function Connect-Test($Port) { Connect-POP3 -Server 127.0.0.1 -Port $Port -Options None -UserName joe -Password test-only }
            function Assert-Session($Subject, $Step) {
                $found = try { "$((Get-POP3Message -All -ErrorAction Stop 3>$null).Subject)" } catch { if ($_.FullyQualifiedErrorId -notlike 'ClientNotConnected*') { throw }; '' }
                if ($found -ne $Subject) { throw "$Step read '$found' instead of '$Subject'" }
            }
            $a = Connect-Test {{first.Port}}
            Assert-Session 'First' 'The next command'
            $b = Connect-Test {{second.Port}}
            Disconnect-POP3 -Client $a
            Assert-Session 'Second' 'A command after another connection was closed'
            Disconnect-POP3 -Client $b
            Assert-Session '' 'A command after its connection was closed'
            $b = Connect-Test {{second.Port}}
            $null = Connect-Test 1 3>$null
            Assert-Session '' 'A command after a failed connection'
            $b = Connect-Test {{second.Port}}
            try { $null = Connect-POP3 -Server 127.0.0.1 -Port {{first.Port}} -UserName joe -Password test-only -Proxy 'not a proxy'; throw 'Connected' } catch { if ("$_" -eq 'Connected') { throw } }
            Assert-Session '' 'A command after a refused proxy'
            Write-Output 'COMMAND_PROOF_PASSED'
            """);
    }

    [Fact]
    public void GraphCommandsUseTheLastConnection() {
        int requests = 0;
        using var endpoint = new LoopbackIdentityEndpoint(_ => ++requests == 3
            ? LoopbackIdentityEndpoint.Response("400 Bad Request", "{}")
            : LoopbackIdentityEndpoint.Token("test-only-" + requests));
        PowerShellSmtpDeliveryTests.RunWithMailFiles($$"""
            $env:IDENTITY_ENDPOINT = '{{endpoint.Address}}'
            $env:IDENTITY_HEADER = 'test-only'
            function Assert-Session([bool] $Expected, $Step) {
                $found = try { Export-GraphMailboxToPst -Identity joe@example.test -OutputPath ([IO.Path]::GetTempPath()) -WhatIf; $true } catch { if ($_.FullyQualifiedErrorId -notlike 'ClientNotConnected*') { throw }; $false }
                if ($found -ne $Expected) { throw "$Step should have a session: $Expected" }
            }
            $a = Connect-EmailGraph -ManagedIdentity
            Assert-Session $true 'The next command'
            $b = Connect-EmailGraph -ManagedIdentity -ClientId 11111111-1111-1111-1111-111111111111
            Disconnect-EmailGraph -Connection $a
            Assert-Session $true 'A command after another connection was cleared'
            try { $null = Connect-EmailGraph -ManagedIdentity -ClientId 22222222-2222-2222-2222-222222222222 3>$null; throw 'Connected' } catch { if ("$_" -notlike '*HTTP 400*') { throw } }
            Assert-Session $false 'A command after a failed connection'
            $c = Connect-EmailGraph -ManagedIdentity -ClientId 33333333-3333-3333-3333-333333333333
            Disconnect-EmailGraph -Connection $c
            Assert-Session $false 'A command after its connection was cleared'
            Write-Output 'COMMAND_PROOF_PASSED'
            """);
    }

    [Fact]
    public void AStoppedGraphConnectionDoesNotReplaceANewerOne() {
        using var stopped = new ManualResetEventSlim();
        using var waiting = new ManualResetEventSlim();
        using var endpoint = new LoopbackIdentityEndpoint(_ => {
            waiting.Set();
            stopped.Wait(TimeSpan.FromSeconds(20));
            return LoopbackIdentityEndpoint.Token("late");
        });
        // Tells the script when the sign-in has started, then lets it finish.
        using var control = new LoopbackIdentityEndpoint(request => {
            if (request.StartsWith("GET /started", StringComparison.Ordinal)) waiting.Wait(TimeSpan.FromSeconds(20));
            else stopped.Set();
            return LoopbackIdentityEndpoint.Response("200 OK", "{}");
        });
        string controlAddress = new Uri(control.Address).GetLeftPart(UriPartial.Authority);
        PowerShellSmtpDeliveryTests.RunWithMailFiles($$"""
            $env:IDENTITY_ENDPOINT = '{{endpoint.Address}}'
            $env:IDENTITY_HEADER = 'test-only'
            $web = [Net.WebClient]::new()
            $runspace = [runspacefactory]::CreateRunspace()
            $runspace.Open()
            function Invoke-There($Script) {
                $shell = [powershell]::Create()
                $shell.Runspace = $runspace
                $shell.AddScript($Script).Invoke()
            }
            $null = Invoke-There "Import-Module '{{typeof(CmdletSendEmailMessage).Assembly.Location.Replace("'", "''")}}'"
            $first = [powershell]::Create()
            $first.Runspace = $runspace
            $null = $first.AddScript('Connect-EmailGraph -ManagedIdentity').BeginInvoke()
            $null = $web.DownloadString('{{controlAddress}}/started')
            $first.Stop()
            $newer = [Mailozaurr.PowerShell.GraphConnectionInfo]::new()
            $runspace.SessionStateProxy.SetVariable('newer', $newer)
            $null = Invoke-There '[Mailozaurr.PowerShell.DefaultSessions]::GraphSession = $newer'
            $null = $web.DownloadString('{{controlAddress}}/finish')
            # Time for the late answer to do harm. Too short a time could only hide a failure.
            Start-Sleep -Milliseconds 1500
            $same = Invoke-There '[object]::ReferenceEquals([Mailozaurr.PowerShell.DefaultSessions]::GraphSession, $newer)'
            if (-not $same[0]) { throw 'The stopped connection replaced the newer one' }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);
    }

    [Fact]
    public void EveryGraphCommandFailsWithoutAConnection() => PowerShellSmtpDeliveryTests.RunWithMailFiles("""
        function Get-Sample([type] $Type) {
            if ($Type.IsArray) { return , @(Get-Sample $Type.GetElementType()) }
            if ($Type -eq [string]) { return 'x' }
            if ($Type -eq [scriptblock]) { return {} }
            if ($Type.IsEnum) { return [Enum]::GetValues($Type).GetValue(0) }
            if ($Type -eq [switch]) { return $true }
            [Activator]::CreateInstance($Type)
        }
        $tested = 0
        # Get-Command would search every module on the machine, which can take longer than this test may.
        $commands = (Get-Module Mailozaurr.PowerShell).ExportedCmdlets.Values | Where-Object { $_.Verb -ne 'Disconnect' -and $_.Parameters['Connection'].ParameterType.Name -eq 'GraphConnectionInfo' }
        foreach ($command in $commands) {
            foreach ($set in $command.ParameterSets | Where-Object { $_.Parameters.Name -contains 'Connection' }) {
                $arguments = @{}
                foreach ($parameter in $set.Parameters | Where-Object IsMandatory) { $arguments[$parameter.Name] = Get-Sample $parameter.ParameterType }
                if ($set.Name -eq 'Filter') { $arguments['Role'] = 'Owner' }
                if ($command.Name -eq 'Set-GraphMessage') { $arguments['Read'] = $true }
                foreach ($simulate in $false, $true) {
                    if ($simulate) { if (-not $command.Parameters.ContainsKey('WhatIf')) { continue }; $arguments['WhatIf'] = $true }
                    $failure = $null
                    $name = "$($command.Name) ($($set.Name), WhatIf $simulate)"
                    [Console]::WriteLine($name)
                    try { $output = & $command @arguments 3>&1 } catch { $failure = $_ }
                    if (-not $failure) { throw "$name returned: $output" }
                    if ($failure.FullyQualifiedErrorId -notlike 'ClientNotConnected,*' -or $failure.Exception -isnot [InvalidOperationException]) { throw "$name failed with: $($failure.FullyQualifiedErrorId) $failure" }
                    if ("$failure" -notlike "$($command.Name) - *Connect-EmailGraph*-Connection*") { throw "$name says: $failure" }
                }
            }
            $tested++
        }
        if ($tested -lt 26) { throw "Only $tested commands were found" }
        # The upload needs an IMAP connection.
        $failure = $null
        try { Copy-MailToMailbox -Path x -WhatIf } catch { $failure = $_ }
        if ($failure.FullyQualifiedErrorId -notlike 'ClientNotConnected,*') { throw "Copy-MailToMailbox: $failure" }
        Write-Output 'COMMAND_PROOF_PASSED'
        """);

    [Fact]
    public void PipedFilesAreReadFromTheirFolder() {
        string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
        try {
            File.WriteAllText(Path.Combine(folder, "a[1].eml"), "Subject: Piped\r\n\r\nbody\r\n");
            PowerShellSmtpDeliveryTests.RunWithMailFiles($$"""
                $folder = '{{folder.Replace("'", "''")}}'
                Set-Location $PSHOME
                $data = Get-ChildItem $folder -Filter *.eml | Import-MailData
                if ($data.EmailDocument.Subject -ne 'Piped') { throw "Import-MailData read: $($data | Out-String)" }
                $converted = Get-ChildItem $folder -Filter *.eml | ConvertFrom-EmlToMsg -OutputFolder "$folder\msg"
                if (-not $converted.Status) { throw 'ConvertFrom-EmlToMsg did not find the file' }
                $converted = Get-ChildItem "$folder\msg" -Filter *.msg | ConvertFrom-MsgToEml -OutputFolder "$folder\eml" -AllowLoss
                if (-not $converted.Status) { throw 'ConvertFrom-MsgToEml did not find the file' }
                $converted = ConvertFrom-EmlToMsg -InputPath (Get-ChildItem $folder -Filter *.eml) -OutputFolder "$folder\argument"
                if (-not $converted.Status) { throw 'ConvertFrom-EmlToMsg did not find the file given as an argument' }
                Write-Output 'COMMAND_PROOF_PASSED'
                """);
        } finally {
            Directory.Delete(folder, recursive: true);
        }
    }
}
