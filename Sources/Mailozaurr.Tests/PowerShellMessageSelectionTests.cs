using System.Text;

namespace Mailozaurr.Tests;

/// <summary>Checks that Get-IMAPMessage and Get-POP3Message don't delete more than their parameters describe.</summary>
[Collection("GraphCollection")]
public sealed class PowerShellMessageSelectionTests {
    /// <summary>Runs every refused combination, then the ones that only warn.</summary>
    private static string Script(string connect, string command, string refused, string warned) => $$"""
        $client = {{connect}}
        $date = [datetime] '2026-01-01'
        foreach ($case in {{refused}}) {
            $arguments = $case.Arguments
            $problem = $null
            try { $null = {{command}} -Client $client @arguments -Delete -Confirm:$false } catch { $problem = "$_" }
            if ($problem -notlike $case.Problem) { throw "$($arguments.Keys) said: $problem" }
        }
        foreach ($arguments in {{warned}}) {
            $found = @({{command}} -Client $client @arguments -WarningVariable warnings 3>$null)
            if ($found.Count -ne 1) { throw "$($arguments.Keys) returned $($found.Count)" }
            if ("$warnings" -notlike '* is ignored*') { throw "$($arguments.Keys) warned: $warnings" }
        }
        Write-Output 'COMMAND_PROOF_PASSED'
        """;

    [Fact]
    public async Task ImapDeletionStopsWhenAParameterWouldBeIgnored() {
        await using var server = new LoopbackImapMailbox();
        // The local server finds what contains the last search word.
        server["INBOX"].Add(Encoding.ASCII.GetBytes("Message-ID: <ALL@example.test>\r\nSubject: kept\r\n\r\nbody\r\n"));

        PowerShellSmtpDeliveryTests.RunWithMailFiles(Script(
            $"Connect-IMAP -Server 127.0.0.1 -Port {server.Port} -Options None -UserName joe -Password test-only", "Get-IMAPMessage",
            """
            @{ Arguments = @{ All = $true; Subject = 'x' }; Problem = '*-All ignores -Subject,*' },
                @{ Arguments = @{ All = $true; FromContains = 'x'; ToContains = 'x' }; Problem = '*-All ignores -FromContains, -ToContains,*' },
                @{ Arguments = @{ All = $true; Since = $date; Before = $date }; Problem = '*-All ignores -Since, -Before,*' },
                @{ Arguments = @{ Subject = '' }; Problem = '*-Subject has no value*' },
                @{ Arguments = @{ SearchQuery = $null }; Problem = '*-SearchQuery has no value*' },
                @{ Arguments = @{ SequenceStart = 0; SequenceEnd = 0 }; Problem = "*doesn't use -SequenceStart, -SequenceEnd*Remove-IMAPMessage*" },
                @{ Arguments = @{ UidStart = 1; UidEnd = 1 }; Problem = "*doesn't use -UidStart, -UidEnd*Remove-IMAPMessage*" }
            """,
            "@{ All = $true; Subject = 'x' }, @{ UidStart = 7 }"));

        Assert.DoesNotContain(server.Commands, command => command.Contains("STORE") || command.Contains("EXPUNGE"));
    }

    [Fact]
    public void Pop3DeletionStopsWhenAParameterWouldBeIgnored() {
        using var server = new LoopbackPop3Server("kept");

        PowerShellSmtpDeliveryTests.RunWithMailFiles(Script(
            $"Connect-POP3 -Server 127.0.0.1 -Port {server.Port} -Options None -UserName joe -Password test-only", "Get-POP3Message",
            """
            @{ Arguments = @{ All = $true; Subject = 'x' }; Problem = '*-All ignores -Subject,*' },
                @{ Arguments = @{ All = $true; FromContains = 'x'; ToContains = 'x' }; Problem = '*-All ignores -FromContains, -ToContains,*' },
                @{ Arguments = @{ All = $true; Priority = 'High'; Since = $date; Before = $date }; Problem = '*-All ignores -Priority, -Since, -Before,*' },
                @{ Arguments = @{ FromContains = ' ' }; Problem = '*-FromContains has no value*' },
                @{ Arguments = @{ Index = 1; Count = 1 }; Problem = "*doesn't use -Index, -Count*Remove-POP3Message*" }
            """,
            "@{ All = $true; Subject = 'x' }, @{ Index = 7 }"));

        Assert.DoesNotContain(server.Commands, command => command.StartsWith("DELE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ClearingJunkWithAnEmptyFolderNameLeavesTheInboxAlone() {
        await using var server = new LoopbackImapMailbox();
        server["INBOX"].Add(Encoding.ASCII.GetBytes("Message-ID: <ALL@example.test>\r\nSubject: kept\r\n\r\nbody\r\n"));

        PowerShellSmtpDeliveryTests.RunWithMailFiles($$"""
            $client = Connect-IMAP -Server 127.0.0.1 -Port {{server.Port}} -Options None -UserName joe -Password test-only
            $problem = $null
            try { Clear-IMAPJunk -Client $client -Folder '' -Confirm:$false } catch { $problem = "$_" }
            if ($problem -notlike '*-Folder has no name*') { throw "It said: $problem" }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);

        Assert.DoesNotContain(server.Commands, command => command.Contains("STORE") || command.Contains("EXPUNGE"));
    }
}
