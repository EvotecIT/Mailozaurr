using System.Text;

namespace Mailozaurr.Tests;

/// <summary>Checks that the IMAP and POP3 commands read, delete, move and mark only the messages their parameters describe.</summary>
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
        server["INBOX"].Add(Encoding.ASCII.GetBytes("Message-ID: <ALL@example.test>\r\nSubject: kept\r\n\r\nbody\r\n"));

        PowerShellSmtpDeliveryTests.RunWithMailFiles(Script(
            $"Connect-IMAP -Server 127.0.0.1 -Port {server.Port} -Options None -UserName joe -Password test-only", "Get-IMAPMessage",
            """
            @{ Arguments = @{ All = $true; Subject = 'x' }; Problem = '*-All ignores -Subject,*' },
                @{ Arguments = @{ All = $true; FromContains = 'x'; ToContains = 'x' }; Problem = '*-All ignores -FromContains, -ToContains,*' },
                @{ Arguments = @{ All = $true; Since = $date; Before = $date }; Problem = '*-All ignores -Since, -Before,*' },
                @{ Arguments = @{ Subject = '' }; Problem = '*-Subject has no value*' },
                @{ Arguments = @{ SearchQuery = $null }; Problem = '*-SearchQuery has no value*' },
                @{ Arguments = @{ All = $true; Subject = 'x'; UidStart = 1 }; Problem = '*-All ignores -Subject,*' }
            """,
            "@{ All = $true; Subject = 'x' }, @{ All = $true; Subject = 'x'; UidStart = 1 }"));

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
                @{ Arguments = @{ All = $true; Subject = 'x'; Index = 0 }; Problem = '*-All ignores -Subject,*' }
            """,
            "@{ All = $true; Subject = 'x' }, @{ All = $true; Subject = 'x'; Index = 0 }"));

        Assert.DoesNotContain(server.Commands, command => command.StartsWith("DELE", StringComparison.Ordinal));
    }

    private static byte[] Mail(string subject, string from = "a@example.test", string to = "b@example.test", string headers = "", bool attachment = false, string date = "Thu, 01 Jan 2026 12:00:00 +0000") =>
        Encoding.ASCII.GetBytes($"From: {from}\r\nTo: {to}\r\nSubject: {subject}\r\nDate: {date}\r\n{headers}" + (attachment
            ? "MIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=x\r\n\r\n--x\r\nContent-Type: text/plain\r\n\r\nbody\r\n--x\r\nContent-Type: application/pdf\r\nContent-Disposition: attachment; filename=a.pdf\r\n\r\nx\r\n--x--\r\n"
            : "\r\nbody\r\n"));

    /// <summary>Runs the command with each set of arguments and compares what it returns, warns and refuses.</summary>
    private static string SelectionScript(string connect, string command, string number, string cases, string refused) => $$"""
        $client = {{connect}}
        foreach ($case in {{cases}}) {
            $arguments = $case.Arguments
            $name = ($arguments.GetEnumerator() | ForEach-Object { "-$($_.Key) $($_.Value)" }) -join ' '
            $found = @({{command}} -Client $client @arguments -WarningVariable warnings 3>$null | ForEach-Object { {{number}} }) -join ','
            if ($found -ne $case.Expected) { throw "$name returned '$found' instead of '$($case.Expected)'" }
            if ([bool] $warnings -ne ($found -eq '' -and -not $case.Silent)) { throw "$name warned: $warnings" }
        }
        foreach ($arguments in {{refused}}) {
            foreach ($delete in $false, $true) {
                $problem = $null
                try { $null = {{command}} -Client $client @arguments -Delete:$delete -Confirm:$false } catch { $problem = "$_" }
                if (-not $problem) { throw "$($arguments.Keys) $($arguments.Values) was accepted" }
            }
        }
        """;

    private static void AddRangeMessages(LoopbackImapMailbox.Folder folder) {
        folder.Add(Mail("Report 1"), date: "1-Jan-2026");
        folder.Add(Mail("gone"), date: "1-Jan-2026");
        folder.Add(Mail("Report 3", from: "boss@example.test", attachment: true), date: "3-Jan-2026");
        folder.Add(Mail("Other 4", to: "sales@example.test", headers: "Priority: urgent\r\n"), date: "4-Jan-2026");
        folder.Add(Mail("Report 5"), date: "5-Jan-2026");
        folder.Add(Mail("Other 6", from: "boss@example.test", attachment: true), date: "6-Jan-2026");
        // Positions 0 to 4 are the UIDs 1, 3, 4, 5 and 6.
        folder.Messages.RemoveAt(1);
    }

    [Fact]
    public async Task ImapRangesSelectTheMessagesTheyDescribe() {
        await using var server = new LoopbackImapMailbox();
        AddRangeMessages(server["INBOX"]);
        server.AddFolder("Empty");

        PowerShellSmtpDeliveryTests.RunWithMailFiles(SelectionScript(
            $"Connect-IMAP -Server 127.0.0.1 -Port {server.Port} -Options None -UserName joe -Password test-only", "Get-IMAPMessage", "$_.Uid.Id",
            """
            @{ Arguments = @{}; Expected = '1,3,4,5,6' },
                @{ Arguments = @{ All = $true }; Expected = '1,3,4,5,6' },
                @{ Arguments = @{ Subject = 'nothing' }; Expected = ''; Silent = $true },
                @{ Arguments = @{ UidStart = 3 }; Expected = '3' },
                @{ Arguments = @{ UidStart = 3; UidEnd = 5 }; Expected = '3,4,5' },
                @{ Arguments = @{ UidStart = 2; UidEnd = 3 }; Expected = '3' },
                @{ Arguments = @{ UidStart = 2 }; Expected = '' },
                @{ Arguments = @{ UidStart = 5; UidEnd = [uint32]::MaxValue }; Expected = '5,6' },
                @{ Arguments = @{ UidStart = 100; UidEnd = [uint32]::MaxValue }; Expected = '' },
                @{ Arguments = @{ UidStart = [uint32]::MaxValue }; Expected = '' },
                @{ Arguments = @{ SequenceStart = 0 }; Expected = '1' },
                @{ Arguments = @{ SequenceStart = 1; SequenceEnd = 2 }; Expected = '3,4' },
                @{ Arguments = @{ SequenceStart = 3; SequenceEnd = [int]::MaxValue }; Expected = '5,6' },
                @{ Arguments = @{ SequenceStart = 5; SequenceEnd = 9 }; Expected = '' },
                @{ Arguments = @{ All = $true; UidStart = 3; UidEnd = 4 }; Expected = '3,4' },
                @{ Arguments = @{ All = $true; SequenceStart = 4 }; Expected = '6' },
                @{ Arguments = @{ UidStart = 3; UidEnd = 6; Subject = 'Report' }; Expected = '3,5' },
                @{ Arguments = @{ SequenceStart = 1; SequenceEnd = 3; Subject = 'Report' }; Expected = '3,5' },
                @{ Arguments = @{ UidStart = 1; UidEnd = 5; FromContains = 'boss' }; Expected = '3' },
                @{ Arguments = @{ UidStart = 1; UidEnd = 3; ToContains = 'sales' }; Expected = '' },
                @{ Arguments = @{ UidStart = 4; UidEnd = 6; Since = [datetime] '2026-01-05' }; Expected = '5,6' },
                @{ Arguments = @{ UidStart = 4; UidEnd = 6; Before = [datetime] '2026-01-05' }; Expected = '4' },
                @{ Arguments = @{ UidStart = 3; UidEnd = 6; Priority = 'High' }; Expected = '4' },
                @{ Arguments = @{ All = $true; UidStart = 4; UidEnd = 6; HasAttachment = $true }; Expected = '6' },
                @{ Arguments = @{ All = $true; SequenceStart = 0; SequenceEnd = 3; SearchQuery = [MailKit.Search.SearchQuery]::SubjectContains('Other') }; Expected = '4' }
            """,
            """
            @{ UidEnd = 3 }, @{ UidStart = 5; UidEnd = 3 }, @{ UidStart = 0 }, @{ UidStart = 0; UidEnd = 3 }, @{ UidStart = $null }, @{ UidStart = '' }, @{ UidStart = 3; UidEnd = $null },
                @{ SequenceEnd = 1 }, @{ SequenceStart = 3; SequenceEnd = 1 }, @{ SequenceStart = -1 }, @{ SequenceStart = $null }, @{ SequenceStart = '' }, @{ SequenceStart = 0; SequenceEnd = '' }
            """) + "\n" + """
            $null = Get-IMAPFolder -Client $client -Path 'Empty'
            foreach ($arguments in @{ UidStart = 1; UidEnd = 9 }, @{ SequenceStart = 0; SequenceEnd = 9 }) {
                $found = @(Get-IMAPMessage -Client $client @arguments -Delete -Confirm:$false -WarningVariable warnings 3>$null)
                if ($found.Count -or -not $warnings) { throw "The empty folder returned $($found.Count) and warned: $warnings" }
            }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);

        Assert.DoesNotContain(server.Commands, command => command.Contains("STORE") || command.Contains("EXPUNGE"));
    }

    [Theory]
    [InlineData("-UidStart 3 -UidEnd 5", "3,4,5")]
    [InlineData("-UidStart 3 -UidEnd 5 -Subject Report", "3,5")]
    [InlineData("-SequenceStart 1 -SequenceEnd 2 -All", "3,4")]
    [InlineData("-UidStart 1 -UidEnd 4 -HasAttachment", "3")]
    [InlineData("-UidStart 100 -UidEnd 4294967295", "")]
    [InlineData("-UidStart 3 -UidEnd 5 -WhatIf", "")]
    public async Task ImapDeletesOnlyTheMessagesOfTheRange(string arguments, string deleted) {
        await using var server = new LoopbackImapMailbox();
        AddRangeMessages(server["INBOX"]);
        // Another client marked this message. It isn't part of the deletion.
        server["INBOX"].Messages[4] = server["INBOX"].Messages[4] with { Flags = "\\Deleted" };

        PowerShellSmtpDeliveryTests.RunWithMailFiles($$"""
            $client = Connect-IMAP -Server 127.0.0.1 -Port {{server.Port}} -Options None -UserName joe -Password test-only
            $null = Get-IMAPMessage -Client $client {{arguments}} -Delete -Confirm:$false 3>$null
            Write-Output 'COMMAND_PROOF_PASSED'
            """);

        uint[] expected = deleted.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(uint.Parse).ToArray();
        Assert.Equal(expected.Select(uid => $"UID STORE {uid} +FLAGS.SILENT (\\Deleted)"), server.Commands.Where(command => command.Contains("STORE")));
        var expunges = server.Commands.Where(command => command.Contains("EXPUNGE")).ToArray();
        if (expected.Length == 0) Assert.Empty(expunges);
        else Assert.StartsWith("UID EXPUNGE ", Assert.Single(expunges));
        Assert.Equal(new uint[] { 1, 3, 4, 5, 6 }.Except(expected), server["INBOX"].Messages.Select(message => message.Uid));
    }

    [Fact]
    public async Task AnImapRangeIsSelectedBeforeTheDownload() {
        await using var server = new LoopbackImapMailbox();
        AddRangeMessages(server["INBOX"]);

        PowerShellSmtpDeliveryTests.RunWithMailFiles($$"""
            $client = Connect-IMAP -Server 127.0.0.1 -Port {{server.Port}} -Options None -UserName joe -Password test-only
            $null = Get-IMAPMessage -Client $client -SequenceStart 1 -SequenceEnd 2
            Write-Output 'COMMAND_PROOF_PASSED'
            """);

        Assert.Equal(new[] { "UID FETCH 3 (BODY.PEEK[])", "UID FETCH 4 (BODY.PEEK[])" }, server.Commands.Where(command => command.Contains("BODY")));
    }

    [Fact]
    public async Task WithoutUidExpungeTheMarkOfAnotherClientIsKept() {
        await using var server = new LoopbackImapMailbox(capabilities: "NAMESPACE");
        AddRangeMessages(server["INBOX"]);
        server["INBOX"].Messages[4] = server["INBOX"].Messages[4] with { Flags = "\\Deleted" };

        PowerShellSmtpDeliveryTests.RunWithMailFiles($$"""
            $client = Connect-IMAP -Server 127.0.0.1 -Port {{server.Port}} -Options None -UserName joe -Password test-only
            $null = Get-IMAPMessage -Client $client -UidStart 3 -UidEnd 4 -Delete -Confirm:$false
            Write-Output 'COMMAND_PROOF_PASSED'
            """);

        // The plain EXPUNGE removes every marked message, so the other mark is taken away first and set again.
        Assert.Equal(new[] {
            "UID STORE 3 +FLAGS.SILENT (\\Deleted)", "UID STORE 4 +FLAGS.SILENT (\\Deleted)",
            "UID STORE 6 -FLAGS.SILENT (\\Deleted)", "EXPUNGE", "UID STORE 6 +FLAGS.SILENT (\\Deleted)"
        }, server.Commands.Where(command => command.Contains("STORE") || command.Contains("EXPUNGE")));
        Assert.Equal(new uint[] { 1, 5, 6 }, server["INBOX"].Messages.Select(message => message.Uid));
        Assert.Contains("Deleted", server["INBOX"].Messages[2].Flags);
    }

    private static string[] Pop3Messages() => new[] {
        Mail("Report 0"),
        Mail("Report 1", from: "boss@example.test", attachment: true, date: "Sat, 03 Jan 2026 12:00:00 +0000"),
        Mail("Other 2", to: "sales@example.test", headers: "Priority: urgent\r\n", date: "Sun, 04 Jan 2026 12:00:00 +0000"),
        Mail("Report 3", date: "Mon, 05 Jan 2026 12:00:00 +0000"),
        Mail("Other 4", from: "boss@example.test", attachment: true, date: "Tue, 06 Jan 2026 12:00:00 +0000")
    }.Select(Encoding.ASCII.GetString).ToArray();

    [Fact]
    public void Pop3RangesSelectTheMessagesTheyDescribe() {
        using var server = new LoopbackPop3Server(Pop3Messages());
        using var empty = new LoopbackPop3Server(Array.Empty<string>());

        PowerShellSmtpDeliveryTests.RunWithMailFiles(SelectionScript(
            $"Connect-POP3 -Server 127.0.0.1 -Port {server.Port} -Options None -UserName joe -Password test-only", "Get-POP3Message", "$_.Index",
            """
            @{ Arguments = @{}; Expected = '0,1,2,3,4' },
                @{ Arguments = @{ All = $true }; Expected = '0,1,2,3,4' },
                @{ Arguments = @{ Subject = 'nothing' }; Expected = ''; Silent = $true },
                @{ Arguments = @{ Index = 0 }; Expected = '0' },
                @{ Arguments = @{ Index = 2 }; Expected = '2' },
                @{ Arguments = @{ Count = 2 }; Expected = '0,1' },
                @{ Arguments = @{ Index = 1; Count = 3 }; Expected = '1,2,3' },
                @{ Arguments = @{ Index = 3; Count = [int]::MaxValue }; Expected = '3,4' },
                @{ Arguments = @{ Index = 5; Count = 2 }; Expected = '' },
                @{ Arguments = @{ Index = [int]::MaxValue; Count = [int]::MaxValue }; Expected = '' },
                @{ Arguments = @{ All = $true; Index = 1; Count = 2 }; Expected = '1,2' },
                @{ Arguments = @{ Index = 1; Count = 3; Subject = 'Report' }; Expected = '1,3' },
                @{ Arguments = @{ Index = 2; Count = 3; FromContains = 'boss' }; Expected = '4' },
                @{ Arguments = @{ Index = 0; Count = 2; ToContains = 'sales' }; Expected = '' },
                @{ Arguments = @{ Index = 1; Count = 3; Since = [datetime] '2026-01-04' }; Expected = '2,3' },
                @{ Arguments = @{ Index = 1; Count = 3; Before = [datetime] '2026-01-04' }; Expected = '1' },
                @{ Arguments = @{ Index = 1; Count = 3; Priority = 'High' }; Expected = '2' },
                @{ Arguments = @{ All = $true; Index = 2; Count = 3; HasAttachment = $true }; Expected = '4' }
            """,
            "@{ Index = -1 }, @{ Index = $null }, @{ Index = '' }, @{ Count = 0 }, @{ Count = -1 }, @{ Index = 1; Count = $null }, @{ Index = 1; Count = '' }") + "\n" + $$"""
            $client = Connect-POP3 -Server 127.0.0.1 -Port {{empty.Port}} -Options None -UserName joe -Password test-only
            $found = @(Get-POP3Message -Client $client -Index 0 -Count 5 -Delete -Confirm:$false -WarningVariable warnings 3>$null)
            if ($found.Count -or -not $warnings) { throw "The empty mailbox returned $($found.Count) and warned: $warnings" }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);

        Assert.DoesNotContain(server.Commands.Concat(empty.Commands), command => command.StartsWith("DELE", StringComparison.Ordinal));
    }

    [Fact]
    public void Pop3DeletesOnlyTheMessagesOfTheRangeAndKeepsTheNumbers() {
        using var server = new LoopbackPop3Server(Pop3Messages());

        PowerShellSmtpDeliveryTests.RunWithMailFiles($$"""
            $client = Connect-POP3 -Server 127.0.0.1 -Port {{server.Port}} -Options None -UserName joe -Password test-only
            $first = @(Get-POP3Message -Client $client -Index 0 -Count 2 -FromContains 'boss' -Delete -Confirm:$false) | ForEach-Object Subject
            $second = @(Get-POP3Message -Client $client -Index 2 -Count 2 -Delete -Confirm:$false) | ForEach-Object Subject
            if ("$first|$second" -ne 'Report 1|Other 2 Report 3') { throw "It returned $first|$second" }
            $null = Get-POP3Message -Client $client -Index 4 -Delete -WhatIf
            Disconnect-POP3 -Client $client
            Write-Output 'COMMAND_PROOF_PASSED'
            """);

        Assert.Equal(new[] { "RETR 1", "RETR 2", "DELE 2", "RETR 3", "DELE 3", "RETR 4", "DELE 4", "RETR 5" }, server.Commands.Where(command => command.StartsWith("RETR") || command.StartsWith("DELE")));
        Assert.Equal(new[] { "Report 0", "Other 4" }, server.Messages.Select(message => MimeKit.MimeMessage.Load(new MemoryStream(Encoding.ASCII.GetBytes(message))).Subject));
    }

    [Fact]
    public async Task AnEmptyFolderNameDoesNotStandForTheInbox() {
        await using var server = new LoopbackImapMailbox(capabilities: "NAMESPACE UIDPLUS MOVE");
        for (int index = 1; index <= 4; index++) server["INBOX"].Add(Mail("Message " + index));
        server.AddFolder("Archive").Add(Mail("Archived"));

        PowerShellSmtpDeliveryTests.RunWithMailFiles($$"""
            $client = Connect-IMAP -Server 127.0.0.1 -Port {{server.Port}} -Options None -UserName joe -Password test-only
            foreach ($empty in $null, '', ' ') {
                foreach ($command in { Remove-IMAPMessage -Client $client -Uid 1 -Folder $empty -Confirm:$false }, { Set-IMAPMessage -Client $client -Uid 1 -Read -Folder $empty },
                    { Move-IMAPMessage -Client $client -Uid 1 -SourceFolder $empty -DestinationFolder Archive }, { Move-IMAPMessage -Client $client -Uid 1 -SourceFolder Archive -DestinationFolder $empty }) {
                    $problem = $null
                    try { & $command } catch { $problem = "$_" }
                    if ($problem -notlike '*Folder*') { throw "$command with '$empty' said: $problem" }
                }
            }
            """ + (char)10 + """
            # Without a folder it is still the inbox.
            Remove-IMAPMessage -Client $client -Uid 2 -Confirm:$false
            Set-IMAPMessage -Client $client -Uid 3 -Read
            Move-IMAPMessage -Client $client -Uid 4 -DestinationFolder Archive
            Remove-IMAPMessage -Client $client -Uid 1 -Folder Archive -Confirm:$false
            Write-Output 'COMMAND_PROOF_PASSED'
            """);

        Assert.Equal(new[] { "Message 1", "Message 3" }, server["INBOX"].Messages.Select(message => message.Subject));
        Assert.Equal(new[] { "", "\\Seen" }, server["INBOX"].Messages.Select(message => message.Flags));
        Assert.Equal(new[] { "Message 4" }, server["Archive"].Messages.Select(message => message.Subject));
    }

    [Fact]
    public async Task ACommandWithoutAFolderUsesTheOpenedOneAndNamesIt() {
        await using var server = new LoopbackImapMailbox(capabilities: "NAMESPACE UIDPLUS MOVE");
        foreach (string folder in new[] { "INBOX", "Opened", "Other" }) {
            var added = folder == "INBOX" ? server[folder] : server.AddFolder(folder);
            for (int index = 1; index <= 4; index++) added.Add(Mail(folder + index));
        }

        PowerShellSmtpDeliveryTests.RunWithMailFiles($$"""
            $client = Connect-IMAP -Server 127.0.0.1 -Port {{server.Port}} -Options None -UserName joe -Password test-only
            """ + (char)10 + """
            function Assert-Folder($Expected, [scriptblock] $Command) {
                $text = (& $Command 4>&1 | Where-Object { $_ -is [Management.Automation.VerboseRecord] }) -join ' '
                if ($text -notlike "*$Expected*") { throw "$Command said: $text" }
            }
            Assert-Folder 'UID 1 in folder INBOX' { Remove-IMAPMessage -Client $client -Uid 1 -Confirm:$false -Verbose }
            $null = Set-IMAPFolder -Client $client -Path Opened
            Assert-Folder 'UID 1 in folder Other' { Set-IMAPMessage -Client $client -Uid 1 -Read -Folder Other -Verbose }
            Assert-Folder 'UID 1 in folder Opened' { Remove-IMAPMessage -Client $client -Uid 1 -Confirm:$false -Verbose }
            $null = Get-IMAPFolder -Client $client
            Assert-Folder 'UID 2 in folder Opened' { Set-IMAPMessage -Client $client -Uid 2 -Read -Verbose }
            Remove-IMAPMessage -Client $client -Uid 4 -Folder Other -Confirm:$false
            Assert-Folder 'UID 3 in folder Opened' { Move-IMAPMessage -Client $client -Uid 3 -DestinationFolder Other -Verbose }
            Assert-Folder '"Opened"' { Get-IMAPMessage -Client $client -UidStart 4 -Delete -Confirm:$false -Verbose }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);

        Assert.Equal(new[] { "INBOX2", "INBOX3", "INBOX4" }, server["INBOX"].Messages.Select(message => message.Subject));
        Assert.Equal(new[] { "Opened2" }, server["Opened"].Messages.Select(message => message.Subject));
        Assert.Equal(new[] { "Other1", "Other2", "Other3", "Opened3" }, server["Other"].Messages.Select(message => message.Subject));
    }

    [Fact]
    public async Task AnImapMoveKeepsTheSourceOpenAndFindsTheMovedMessage() {
        await using var server = new LoopbackImapMailbox(capabilities: "NAMESPACE UIDPLUS MOVE");
        server["INBOX"].Add(Mail("moved", headers: "Message-ID: <moved@example.test>\r\n"));
        server["INBOX"].Add(Mail("kept"));
        server.AddFolder("Archive").Add(Mail("archived"));
        using var client = await server.ConnectAsync();

        var result = await ImapMoveOperations.MoveAsync(client, "INBOX", "Archive", new[] { new MailKit.UniqueId(1) });

        var item = Assert.Single(result.Results);
        Assert.True(item.Ok, item.Error);
        Assert.Equal(2, item.TargetUid);
        Assert.Equal(new[] { "kept" }, server["INBOX"].Messages.Select(message => message.Subject));
        Assert.Equal(new[] { "archived", "moved" }, server["Archive"].Messages.Select(message => message.Subject));
    }

    [Theory]
    [InlineData("NAMESPACE UIDPLUS MOVE", true)]
    [InlineData("NAMESPACE UIDPLUS", true)]
    [InlineData("NAMESPACE MOVE", false)]
    [InlineData("NAMESPACE", false)]
    public async Task AnImapMoveReportsOnlyCertainTargetUids(string capabilities, bool reported) {
        await using var server = new LoopbackImapMailbox(capabilities: capabilities);
        byte[] WithId(string subject, string id) => Mail(subject, headers: $"Message-ID: <{id}@example.test>\r\n");
        server["INBOX"].Add(WithId("first copy", "twice"));
        server["INBOX"].Add(WithId("second copy", "twice"));
        server["INBOX"].Add(WithId("also there", "present"));
        server["INBOX"].Add(WithId("single", "single"));
        server.AddFolder("Archive").Add(WithId("earlier", "present"));
        using var client = await server.ConnectAsync();

        var result = await ImapMoveOperations.MoveAsync(client, "INBOX", "Archive", Enumerable.Range(1, 4).Select(uid => new MailKit.UniqueId((uint)uid)).ToArray());

        Assert.All(result.Results, item => Assert.True(item.Ok, item.Error));
        Assert.Empty(server["INBOX"].Messages);
        Assert.Equal(new[] { "earlier", "first copy", "second copy", "also there", "single" }, server["Archive"].Messages.Select(message => message.Subject));
        Assert.Equal(reported ? new long?[] { 2, 3, 4, 5 } : new long?[] { null, null, null, 5 }, result.Results.Select(item => item.TargetUid));
    }

    [Fact]
    public async Task FetchRefusesToDeleteWhenAllIgnoresAFilter() {
        await using var imap = new LoopbackImapMailbox();
        imap["INBOX"].Add(Mail("kept"));
        using var pop3 = new LoopbackPop3Server("kept");
        using var imapClient = await imap.ConnectAsync();
        using var pop3Client = new MailKit.Net.Pop3.Pop3Client();
        await pop3Client.ConnectAsync("127.0.0.1", pop3.Port, MailKit.Security.SecureSocketOptions.None, TestContext.Current.CancellationToken);
        await pop3Client.AuthenticateAsync("joe", "test-only", TestContext.Current.CancellationToken);
        var date = new DateTime(2026, 1, 1);

        Assert.Equal("subject", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(imapClient, subject: "x", all: true, delete: true)).ParamName);
        Assert.Equal("fromContains", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(imapClient, fromContains: "x", all: true, delete: true)).ParamName);
        Assert.Equal("toContains", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(imapClient, toContains: "x", all: true, delete: true)).ParamName);
        Assert.Equal("since", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(imapClient, since: date, all: true, delete: true)).ParamName);
        Assert.Equal("before", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(imapClient, before: date, all: true, delete: true)).ParamName);
        Assert.Equal("subject", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(pop3Client, subject: "x", all: true, delete: true)).ParamName);
        Assert.Equal("fromContains", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(pop3Client, fromContains: "x", all: true, delete: true)).ParamName);
        Assert.Equal("toContains", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(pop3Client, toContains: "x", all: true, delete: true)).ParamName);
        Assert.Equal("priority", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(pop3Client, priority: MessagePriority.High, all: true, delete: true)).ParamName);
        Assert.Equal("since", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(pop3Client, since: date, all: true, delete: true)).ParamName);
        Assert.Equal("before", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(pop3Client, before: date, all: true, delete: true)).ParamName);

        // An empty filter is ignored too, also without all.
        foreach (string empty in new[] { "", " " }) {
            Assert.Equal("subject", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(imapClient, subject: empty, all: true, delete: true)).ParamName);
            Assert.Equal("subject", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(imapClient, subject: empty, delete: true)).ParamName);
            Assert.Equal("fromContains", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(imapClient, fromContains: empty, delete: true)).ParamName);
            Assert.Equal("toContains", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(imapClient, toContains: empty, delete: true)).ParamName);
            Assert.Equal("subject", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(pop3Client, subject: empty, delete: true)).ParamName);
            Assert.Equal("fromContains", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(pop3Client, fromContains: empty, delete: true)).ParamName);
            Assert.Equal("toContains", Assert.Throws<ArgumentException>(() => MessageFetcher.Fetch(pop3Client, toContains: empty, delete: true)).ParamName);
        }

        // The filters that all doesn't ignore still work with it.
        await foreach (var _ in MessageFetcher.Fetch(imapClient, all: true, delete: true, priority: MessagePriority.High)) Assert.Fail("The message has normal priority.");
        await foreach (var _ in MessageFetcher.Fetch(pop3Client, all: true, delete: true, hasAttachment: true)) Assert.Fail("The message has no attachment.");
        Assert.DoesNotContain(imap.Commands, command => command.Contains("STORE"));
        Assert.DoesNotContain(pop3.Commands, command => command.StartsWith("DELE", StringComparison.Ordinal));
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
