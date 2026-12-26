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
                Export-GraphMailboxToPst -Identity joe@example.test -OutputPath ([IO.Path]::GetTempPath()) -WhatIf -WarningVariable missing 3>$null
                if ([bool] $missing -eq $Expected) { throw "$Step should have a session: $Expected" }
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
