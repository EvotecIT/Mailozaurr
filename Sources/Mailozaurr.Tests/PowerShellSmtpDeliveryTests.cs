using System.Diagnostics;
using System.Text;
using Mailozaurr.PowerShell;

namespace Mailozaurr.Tests;

[Collection("GraphCollection")]
public sealed class PowerShellSmtpDeliveryTests {
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task GraphHost_UsesScriptblockFallbackOnlyAfterConfirmedRejection(bool dropAfterData, bool suppressDiagnostics) {
        await using var smtp = new LoopbackSmtpServer(dropAfterData: dropAfterData);
        RunCommand($$"""
            $source = @'
            using System.IO;
            using System.Net;
            using System.Net.Http;
            using System.Reflection;
            using System.Threading;
            using System.Threading.Tasks;

            #if CORE
            public sealed class GraphFixtureLoadContext : System.Runtime.Loader.AssemblyLoadContext {
                private readonly string directory;

                public GraphFixtureLoadContext(string directory) { this.directory = directory; }

                protected override Assembly Load(AssemblyName name) {
                    if (name.Name == "System.Management.Automation") return null;
                    string path = Path.Combine(directory, name.Name + ".dll");
                    return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
                }
            }
            #endif

            public sealed class DelayedGraphSendResponse : HttpMessageHandler {
                public int Status;
                public int Sends;

                protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
                    if (request.Method != HttpMethod.Post || !request.RequestUri.AbsolutePath.EndsWith("/sendMail")) {
                        throw new System.InvalidOperationException("Unexpected Graph request");
                    }
                    Sends++;
                    await Task.Delay(20, token).ConfigureAwait(false);
                    return new HttpResponseMessage((HttpStatusCode)Status);
                }
            }
            '@
            $graphPath = '{{Quote(typeof(Graph).Assembly.Location)}}'
            if ($PSEdition -eq 'Core') {
                # Use one module context for Graph, Internet, and their bundled JSON dependency.
                Add-Type -TypeDefinition $source -CompilerOptions '/define:CORE'
                $context = [GraphFixtureLoadContext]::new((Split-Path -Parent $graphPath))
                $graphAssembly = $context.LoadFromAssemblyPath($graphPath)
                $internetAssembly = $context.LoadFromAssemblyPath('{{Quote(typeof(Smtp).Assembly.Location)}}')
            } else {
                Import-Module '{{Quote(typeof(CmdletSendEmailMessage).Assembly.Location)}}'
                Add-Type -TypeDefinition $source -ReferencedAssemblies 'System.Net.Http.dll'
                $graphAssembly = [Reflection.Assembly]::LoadFrom($graphPath)
                $internetAssembly = [Mailozaurr.Smtp].Assembly
            }
            $graphType = $graphAssembly.GetType('Mailozaurr.Graph', $true)
            $policyType = $graphAssembly.GetType('Mailozaurr.GraphSendPolicy', $true)
            $optionsType = $graphAssembly.GetType('Mailozaurr.MailozaurrOptions', $true)
            $smtpType = $internetAssembly.GetType('Mailozaurr.Smtp', $true)
            $script:factoryCalls = 0
            $optionsType::SmtpFallbackFactory = {
                param($graph)
                $script:factoryCalls++
                if ($graph.Subject -ne 'Graph fallback proof') { throw 'Unexpected Graph message' }
                $fallback = $smtpType::new()
                $fallback.ErrorAction = 'Stop'
                $null = $fallback.Connect('127.0.0.1', {{smtp.Port}}, 'None')
                $fallback
            }
            $method = $graphType.GetMethod('SendMessageOnCallingThread', [Reflection.BindingFlags]'Instance,NonPublic')
            try {
                foreach ($status in 202, 504, 400) {
                    $http = [DelayedGraphSendResponse]::new()
                    $http.Status = $status
                    $graph = $graphType::new($http)
                    try {
                        $graph.From = 'from@example.test'
                        $graph.To = @('to@example.test')
                        $graph.Subject = 'Graph fallback proof'
                        $graph.HTML = 'Graph fallback body'
                        $graph.AccessToken = 'synthetic'
                        $graph.TokenType = 'Bearer'
                        $graph.SuppressSensitiveDiagnostics = {{(suppressDiagnostics ? "$true" : "$false")}}
                        $policy = $policyType::new()
                        $policy.EnableSmtpFallback = $true
                        $policy.BaseDelayMs = 0
                        $policy.JitterMs = 0
                        $null = $graph.WithSendPolicy($policy)
                        $result = $method.Invoke($graph, @([Threading.CancellationToken]::None))
                        if ($http.Sends -ne 1) { throw "Unexpected Graph send count for HTTP $status" }
                        if ($status -eq 504) {
                            if (-not $result.DeliveryUnknown -or $result.Status -or $script:factoryCalls) { throw 'Unknown delivery was retried' }
                        } elseif ($status -eq 202) {
                            if (-not $result.Status -or $script:factoryCalls) { throw 'Accepted Graph send invoked fallback' }
                        } elseif ($script:factoryCalls -ne 1 -or $result.Server -ne '127.0.0.1') {
                            throw 'Rejected Graph send did not use SMTP'
                        } elseif ($result.DeliveryUnknown -ne {{(dropAfterData ? "$true" : "$false")}} -or $result.DeliveryAccepted -eq $result.DeliveryUnknown) {
                            throw "Unexpected SMTP fallback outcome. $($result.Error)"
                        }
                    } finally {
                        $graph.Dispose()
                    }
                }
            } finally {
                $optionsType::SmtpFallbackFactory = $null
            }
            Write-Output 'COMMAND_PROOF_PASSED'
            """, importModule: false);
        Assert.Equal(1, smtp.Connections);
        Assert.Equal(1, smtp.ContentSubmissions);
        Assert.Equal(dropAfterData ? 0 : 1, smtp.Accepted);
    }

    [Fact]
    public async Task Command_BindsTypedServerListAndWhatIfOpensNoConnections() {
        await using var first = new LoopbackSmtpServer();
        await using var second = new LoopbackSmtpServer();
        RunCommand($$"""
            $command = Get-Command Send-EmailMessage
            if ($command.Parameters['Server'].ParameterType -ne [string[]]) { throw 'Server must accept a list' }
            if ($command.Parameters['Strategy'].ParameterType -ne [Mailozaurr.SmtpServerStrategy]) { throw 'Strategy must be typed' }
            if ($command.Parameters['DeliverySession'].ParameterType -ne [Mailozaurr.SmtpDeliverySession]) { throw 'Session must be typed' }
            $result = Send-EmailMessage -From from@example.test -To to@example.test -SmtpServer @('smtp://127.0.0.1:{{first.Port}}', 'smtp://127.0.0.1:{{second.Port}}') -Strategy RoundRobin -Text body -WhatIf -ErrorAction Stop
            if ($result.Status -or $result.Error -ne 'Email not sent (WhatIf)') { throw 'WhatIf result is incorrect' }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);
        Assert.Equal(0, first.Connections);
        Assert.Equal(0, second.Connections);
    }

    [Fact]
    public async Task Command_UseSslNeverSendsWithoutEncryption() {
        await using var server = new LoopbackSmtpServer();
        RunCommand($$"""
            $mail = @{ From = 'from@example.test'; To = 'to@example.test'; Text = 'body'; UseSsl = $true; ErrorAction = 'SilentlyContinue'; WarningAction = 'SilentlyContinue' }
            $attempts = @(
                @{ Server = '127.0.0.1'; Port = {{server.Port}} }
                foreach ($option in 'Auto', 'None', 'StartTlsWhenAvailable') {
                    @{ Server = '127.0.0.1'; Port = {{server.Port}}; SecureSocketOptions = $option }
                    @{ Server = '127.0.0.1'; Port = {{server.Port}}; SecureSocketOptions = $option; Strategy = 'RoundRobin' }
                }
                @{ Server = 'smtp://127.0.0.1:{{server.Port}}' }
            )
            foreach ($attempt in $attempts) {
                $result = Send-EmailMessage @mail @attempt
                if ($result.Status) { throw "Sent without encryption: $($attempt | Out-String)" }
            }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);
        Assert.Equal(8, server.Connections);
        Assert.Equal(0, server.ContentSubmissions);
    }

    [Fact]
    public async Task Command_ReusesCallerSessionAcrossInvocationsAndRefreshesSentLog() {
        await using var first = new LoopbackSmtpServer();
        await using var second = new LoopbackSmtpServer();
        string directory = Path.Combine(Path.GetTempPath(), "Mailozaurr-PowerShell-Smtp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try {
            RunCommand($$"""
                $session = [Mailozaurr.SmtpDeliverySession]::new()
                try {
                    $arguments = @{ From = 'from@example.test'; To = 'to@example.test'; Server = @('smtp://127.0.0.1:{{first.Port}}', 'smtp://127.0.0.1:{{second.Port}}'); Strategy = 'RoundRobin'; SecureSocketOptions = 'None'; DeliverySession = $session; Text = 'body'; ErrorAction = 'Stop' }
                    foreach ($number in 1..3) {
                        $arguments.Subject = "message-$number"
                        $arguments.SentLogPath = Join-Path '{{Quote(directory)}}' "sent-$number.json"
                        $result = Send-EmailMessage @arguments
                        if (-not $result.DeliveryAccepted -or $result.Attempts.Count -ne 1) { throw 'Command delivery failed' }
                        $record = Get-Content $arguments.SentLogPath | ConvertFrom-Json
                        if ($record.Subject -ne "message-$number") { throw 'Sent log retained previous message configuration' }
                    }
                } finally { $session.Dispose() }
                $single = Send-EmailMessage -From from@example.test -To to@example.test -Server 'smtp://127.0.0.1:{{first.Port}}' -Text body -ErrorAction Stop
                if (-not $single.DeliveryAccepted -or $single.Attempts.Count -ne 1) { throw 'Single URI did not select a delivery session' }
                Write-Output 'COMMAND_PROOF_PASSED'
                """);
            Assert.Equal(3, first.Accepted);
            Assert.Equal(1, second.Accepted);
            Assert.Equal(2, first.Connections);
            Assert.Equal(1, second.Connections);
        } finally {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Command_ErrorActionStopReturnsPermanentFailureWithAttempts() {
        await using var primary = new LoopbackSmtpServer(recipientCode: 550);
        await using var secondary = new LoopbackSmtpServer();
        RunCommand($$"""
            $result = Send-EmailMessage -From from@example.test -To to@example.test -Server @('smtp://127.0.0.1:{{primary.Port}}', 'smtp://127.0.0.1:{{secondary.Port}}') -Text body -RetryCount 4 -RetryAlways -ErrorAction Stop
            if ($result.Status -or $result.DeliveryAccepted -or $result.IsTransient -or $result.DeliveryUnknown) { throw 'Permanent rejection was not preserved' }
            if ($result.Attempts.Count -ne 1 -or $result.Attempts[0].Port -ne {{primary.Port}} -or [string]::IsNullOrEmpty($result.Error)) { throw 'Failure attempt metadata was lost' }
            $single = Send-EmailMessage -From from@example.test -To to@example.test -Server '127.0.0.1' -Port {{primary.Port}} -SecureSocketOptions None -CircuitBreakMinutes 0 -Text body -ErrorAction Stop
            if ($single.Status -or $single.Attempts.Count -ne 1) { throw 'Explicit circuit settings did not select a delivery session' }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);
        Assert.Equal(2, primary.Recipients);
        Assert.Equal(0, secondary.Connections);
    }

    [Fact]
    public async Task Command_MimeSaveFailurePreservesAcceptedResultWithErrorActionStop() {
        await using var primary = new LoopbackSmtpServer();
        await using var secondary = new LoopbackSmtpServer();
        string directory = Path.Combine(Path.GetTempPath(), "Mailozaurr-PowerShell-Mime-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try {
            RunCommand($$"""
                $results = @(Send-EmailMessage -From from@example.test -To to@example.test -Server @('smtp://127.0.0.1:{{primary.Port}}', 'smtp://127.0.0.1:{{secondary.Port}}') -Text body -RetryCount 4 -MimeMessagePath '{{Quote(directory)}}' -ErrorAction Stop)
                if ($results.Count -ne 1) { throw 'Expected one final result' }
                $result = $results[0]
                if (-not $result.Status -or -not $result.DeliveryAccepted -or $result.Attempts.Count -ne 1) { throw 'Accepted delivery was lost after MIME save failure' }
                if ($result.PostSendErrors.Count -ne 1 -or $result.PostSendErrors[0] -notlike 'MIME save:*') { throw 'MIME save error was not retained' }
                Write-Output 'COMMAND_PROOF_PASSED'
                """);
            Assert.Equal(1, primary.Accepted);
            Assert.Equal(0, secondary.Connections);
        } finally {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Command_ReusedSessionClearsOmittedDeliveryNotifications() {
        await using var server = new LoopbackSmtpServer(advertiseDsn: true);
        RunCommand($$"""
            $session = [Mailozaurr.SmtpDeliverySession]::new()
            try {
                $arguments = @{ From = 'from@example.test'; To = 'to@example.test'; Server = 'smtp://127.0.0.1:{{server.Port}}'; DeliverySession = $session; Text = 'body'; ErrorAction = 'Stop' }
                $cases = @(
                    @{ Name = 'omitted'; Parameters = @{} }
                    @{ Name = 'null'; Parameters = @{ DeliveryNotificationOption = $null } }
                    @{ Name = 'empty'; Parameters = @{ DeliveryNotificationOption = @() } }
                    @{ Name = 'none'; Parameters = @{ DeliveryNotificationOption = [Mailozaurr.DeliveryNotification]::None } }
                )
                foreach ($case in $cases) {
                    $first = Send-EmailMessage @arguments -DeliveryNotificationOption Never -DeliveryStatusNotificationType Full
                    $options = $case.Parameters
                    $second = Send-EmailMessage @arguments @options
                    if (-not $first.DeliveryAccepted -or -not $second.DeliveryAccepted) { throw "DSN command delivery failed: $($case.Name)" }
                }
            } finally { $session.Dispose() }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);
        Assert.Equal(1, server.Connections);
        Assert.Equal(8, server.Accepted);
        var mailCommands = server.MailFromCommands.ToArray();
        var recipientCommands = server.RecipientCommands.ToArray();
        Assert.Equal(8, mailCommands.Length);
        Assert.Equal(8, recipientCommands.Length);
        for (int index = 0; index < mailCommands.Length; index += 2) {
            Assert.Contains(" RET=FULL", mailCommands[index]);
            Assert.Contains(" NOTIFY=NEVER", recipientCommands[index]);
            Assert.DoesNotContain(" RET=", mailCommands[index + 1]);
            Assert.DoesNotContain(" NOTIFY=", recipientCommands[index + 1]);
        }
    }

    private static string Quote(string value) => value.Replace("'", "''");

    [Fact]
    public async Task Command_SendsCompleteMessagesAsTheyAre() {
        await using var smtp = new LoopbackSmtpServer();
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".eml");
        File.WriteAllText(path, "From: author@example.test\r\nTo: one@example.test\r\nBcc: hidden@example.test\r\nSubject: Quarterly report\r\nMessage-ID: <original@example.test>\r\n" +
            "MIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=x\r\n\r\n--x\r\nContent-Type: text/html\r\n\r\n<p>BODY-MARKER</p>\r\n" +
            "--x\r\nContent-Type: application/pdf\r\nContent-Disposition: attachment; filename=report.pdf\r\nContent-Transfer-Encoding: base64\r\n\r\nQUJDREVG\r\n--x--\r\n");
        try {
            RunWithMailFiles($$"""
                $smtp = @{ Server = '127.0.0.1'; Port = {{smtp.Port}}; SecureSocketOptions = 'None'; ErrorAction = 'Stop' }
                $file = Import-MailFile -FilePath '{{Quote(path)}}'
                $file.OfficeDocument | Send-EmailMessage @smtp -From sender@example.test -To other@example.test | Out-Null
                '{{Quote(path)}}', $file | Send-EmailMessage @smtp | Out-Null
                $preview = Send-EmailMessage @smtp -Message '{{Quote(path)}}' -WhatIf
                if ($preview.SentTo -ne 'one@example.test,hidden@example.test') { throw "Unexpected preview: $($preview.SentTo)" }
                Write-Output 'COMMAND_PROOF_PASSED'
                """);
        } finally {
            File.Delete(path);
        }

        Assert.Equal(3, smtp.Accepted);
        Assert.Equal(5, smtp.RecipientCommands.Count);
        Assert.Contains("other@example.test", smtp.RecipientCommands.First());
        Assert.Contains("sender@example.test", smtp.MailFromCommands.First());
        Assert.Contains("author@example.test", smtp.MailFromCommands.Last());
        foreach (byte[] sent in smtp.Messages) {
            var message = MimeKit.MimeMessage.Load(new MemoryStream(sent));
            Assert.Equal("Quarterly report", message.Subject);
            Assert.Contains("BODY-MARKER", message.HtmlBody);
            Assert.Equal("report.pdf", Assert.IsAssignableFrom<MimeKit.MimePart>(Assert.Single(message.Attachments)).FileName);
            Assert.Equal("original@example.test", message.MessageId);
            Assert.Empty(message.Bcc);
        }
    }

    [Fact]
    public async Task Command_KeepsTheGivenSubjectForEveryMessageOfThePipeline() {
        await using var smtp = new LoopbackSmtpServer();
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".eml");
        File.WriteAllText(path, "Subject: Original\r\n\r\ntext\r\n");
        try {
            RunCommand($$"""
                '{{Quote(path)}}', [pscustomobject] @{ Subject = 'Rendered'; Html = '<p>text</p>' } |
                    Send-EmailMessage -Server 127.0.0.1 -Port {{smtp.Port}} -SecureSocketOptions None -From from@example.test -To to@example.test -Subject 'Given' -ErrorAction Stop | Out-Null
                Write-Output 'COMMAND_PROOF_PASSED'
                """);
        } finally {
            File.Delete(path);
        }

        Assert.Equal(new[] { "Given", "Given" }, smtp.Messages.Select(sent => MimeKit.MimeMessage.Load(new MemoryStream(sent)).Subject));
    }

    [Fact]
    public async Task Command_RefusesContentItWouldLoseAndSendsTheRestOfThePipeline() {
        await using var smtp = new LoopbackSmtpServer();
        RunWithMailFiles($$"""
            $smtp = @{ Server = '127.0.0.1'; Port = {{smtp.Port}}; SecureSocketOptions = 'None'; From = 'from@example.test'; To = 'to@example.test' }
            $content = @(
                [pscustomobject] @{ Subject = 'Unmapped body'; Body = 'lost' }
                [pscustomobject] @{ Subject = 'Unreadable attachment'; Html = 'text'; Attachments = @([pscustomobject] @{ FileName = 'report.pdf'; Path = 'report.pdf' }) }
                [pscustomobject] @{ Subject = 'Unreadable headers'; Html = 'text'; Headers = 'X-Test: 1' }
                [pscustomobject] @{ Subject = 'Complete'; Html = '<p>kept</p>'; Attachments = @([pscustomobject] @{ FileName = 'report.pdf'; Data = [byte[]] (1, 2, 3) }) }
            )
            $results = @($content | Send-EmailMessage @smtp -ErrorAction SilentlyContinue -ErrorVariable failures)
            if ($failures.Count -ne 3 -or @($failures | Where-Object FullyQualifiedErrorId -notlike 'MessageNotSent*').Count) { throw "Unexpected errors: $failures" }
            if ($results.Count -ne 1 -or -not $results[0].Status) { throw 'The complete message was not sent' }
            $null | Send-EmailMessage @smtp -ErrorAction SilentlyContinue -ErrorVariable failures
            if ($failures.Count -ne 1) { throw 'An empty variable was accepted as content' }
            $results = @($content[3], $null | Send-EmailMessage @smtp -ErrorAction SilentlyContinue -ErrorVariable failures)
            if ($results.Count -ne 1 -or $failures.Count -ne 1) { throw "An empty item after a message sent $($results.Count) messages" }
            [pscustomobject] @{ Text = 'summary'; BodyHtml = '<p>full</p>' } | Send-EmailMessage @smtp -Attachment 'report.pdf' -ErrorAction SilentlyContinue -ErrorVariable failures
            if (@($failures | Where-Object FullyQualifiedErrorId -like 'MessageNotSent*').Count -ne 1) { throw 'A body next to an attachment was lost' }
            [pscustomobject] @{ Text = 'summary'; LinkedResources = @('logo') } | Send-EmailMessage @smtp -HTML '<img src="cid:logo">' -ErrorAction SilentlyContinue -ErrorVariable failures
            if (@($failures | Where-Object FullyQualifiedErrorId -like 'MessageNotSent*').Count -ne 1) { throw 'The resources of the body were lost' }
            try { Send-EmailMessage @smtp -Message 'mail.eml' -Text 'added' -ErrorAction Stop; throw 'not refused' } catch { if ("$_" -notlike '*-Text*') { throw } }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);
        Assert.Equal(2, smtp.Accepted);
        string sent = Encoding.ASCII.GetString(smtp.Messages.First());
        Assert.Contains("Subject: Complete", sent);
        Assert.DoesNotContain("Priority: urgent", sent);
    }

    [Fact]
    public async Task Command_AcceptsEverySendMailMessageParameter() {
        await using var smtp = new LoopbackSmtpServer(advertiseDsn: true);
        RunCommand($$"""
            Send-EmailMessage 'Ann <ann@example.test>', 'bob@example.test' 'Positions' '<b>body</b>' '127.0.0.1' -From 'Joe <joe@example.test>' -Port {{smtp.Port}} -Suppress
            $mail = @{ ComputerName = '127.0.0.1'; Port = {{smtp.Port}}; From = 'joe@example.test'; To = 'ann@example.test'; Suppress = $true }
            Send-EmailMessage @mail -Sub 'Values' -Body '<b>x</b>' -BAH -Encoding ([Text.Encoding]::UTF8) -Priority ([Net.Mail.MailPriority]::High) `
                -DNO ([Net.Mail.DeliveryNotificationOptions] 'OnSuccess, OnFailure') -ReplyTo 'one@example.test', 'two@example.test'
            foreach ($encoding in 'ASCII', 'utf8NoBOM', 'iso-8859-1', 65001) {
                Send-EmailMessage @mail -Subject 'Names' -Body 'x' -BE $encoding -DeliveryNotificationOption 'OnSuccess, OnFailure'
            }
            try { Send-EmailMessage @mail -Subject 'Bad' -Body 'x' -Encoding 'no-such-encoding'; throw 'accepted' } catch { if ("$_" -notlike '*not a known encoding*') { throw } }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);
        var messages = smtp.Messages.Select(sent => MimeKit.MimeMessage.Load(new MemoryStream(sent))).ToArray();

        Assert.Equal(6, messages.Length);
        Assert.Equal("Positions", messages[0].Subject);
        Assert.Equal("<b>body</b>", messages[0].HtmlBody?.Trim());
        Assert.Equal("\"Ann\" <ann@example.test>, bob@example.test", messages[0].To.ToString());
        Assert.Equal(MimeKit.MessageImportance.High, messages[1].Importance);
        Assert.Equal(MimeKit.XMessagePriority.Highest, messages[1].XPriority);
        Assert.Equal(2, messages[1].ReplyTo.Count);
        Assert.Equal(5, smtp.RecipientCommands.Count(command => command.Contains("NOTIFY=SUCCESS,FAILURE")));
    }

    [Fact]
    public async Task Command_BodyStaysHtmlUnlessPlainTextIsAskedFor() {
        await using var smtp = new LoopbackSmtpServer();
        RunCommand($$"""
            $mail = @{ Server = '127.0.0.1'; Port = {{smtp.Port}}; From = 'joe@example.test'; To = 'ann@example.test'; Suppress = $true }
            Send-EmailMessage @mail -Body "one`ntwo" -WarningVariable joined -WarningAction SilentlyContinue
            if ("$joined" -notlike '*-BodyAsHtml:$false*') { throw "Lost line breaks were not reported: $joined" }
            Send-EmailMessage @mail -Body "<p>one</p>`n<p>two</p>" -WarningVariable markup
            Send-EmailMessage @mail -Body "one`ntwo" -BodyAsHtml -WarningVariable asked
            if ($markup -or $asked) { throw 'A body meant as HTML gave a warning' }
            $PSDefaultParameterValues['Send-EmailMessage:BodyAsHtml'] = $false
            Send-EmailMessage @mail -Body "one`ntwo" -WarningVariable plain
            Send-EmailMessage @mail -HTML '<p>html</p>' -Body 'text'
            if ($plain) { throw 'A plain text body gave a warning' }
            try { Send-EmailMessage @mail -BodyAsHtml -HTML 'a' -Body 'b'; throw 'accepted' } catch { if ("$_" -notlike '*same part*') { throw } }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);
        var messages = smtp.Messages.Select(sent => MimeKit.MimeMessage.Load(new MemoryStream(sent))).ToArray();

        Assert.Equal(5, messages.Length);
        Assert.All(messages.Take(3), message => Assert.True(message.HtmlBody != null && message.TextBody == null));
        Assert.Null(messages[3].HtmlBody);
        Assert.Equal(new[] { "one", "two" }, messages[3].TextBody!.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(("<p>html</p>", "text"), (messages[4].HtmlBody?.Trim(), messages[4].TextBody?.Trim()));
    }

    [Fact]
    public void Command_UsesPSEmailServerOnlyWhenNoServerIsGiven() => RunCommand("""
        $mail = @{ From = 'joe@example.test'; To = 'ann@example.test'; Body = 'x'; WhatIf = $true }
        $PSEmailServer = ''
        try { Send-EmailMessage @mail; throw 'accepted' } catch { if ("$_" -notlike '*PSEmailServer*') { throw } }
        $PSEmailServer = 'relay.example.test'
        $credential = New-Object pscredential 'user', (ConvertTo-SecureString 'test-only' -AsPlainText -Force)
        $targets = @(
            Send-EmailMessage @mail
            Send-EmailMessage @mail -Credential $credential
            Send-EmailMessage @mail -Port 587
            Send-EmailMessage @mail -SmtpServer 'other.example.test'
        ) | ForEach-Object { '{0}:{1}' -f $_.Server, $_.Port }
        if ("$targets" -ne 'relay.example.test:25 relay.example.test:25 relay.example.test:587 other.example.test:587') { throw "Wrong servers: $targets" }
        Write-Output 'COMMAND_PROOF_PASSED'
        """);

    [Fact]
    public async Task Command_AttachesPipedFilesToOneMessageWhenItHasABody() {
        await using var smtp = new LoopbackSmtpServer();
        RunCommand($$"""
            $folder = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid())
            $null = New-Item -ItemType Directory $folder, (Join-Path $folder 'folder')
            try {
                foreach ($name in 'a.csv', 'b.csv', 'c.eml') { Set-Content (Join-Path $folder $name) 'x' }
                $mail = @{ SmtpServer = '127.0.0.1'; Port = {{smtp.Port}}; From = 'joe@example.test'; To = 'ann@example.test'; Suppress = $true; ErrorAction = 'SilentlyContinue' }
                Get-ChildItem $folder -File | Sort-Object Name | Send-EmailMessage @mail -Subject 'Files' -Body 'x'
                Set-Location $folder
                '.\a.csv' | Send-EmailMessage @mail -Subject 'Paths' -Text 'x' -Attachments '.\b.csv'
                Get-ChildItem $folder | Send-EmailMessage @mail -Subject 'With a folder' -Body 'x' -ErrorVariable failures
                if (@($failures | Where-Object FullyQualifiedErrorId -like 'AttachmentNotFound*').Count -ne 1) { throw "Unexpected errors: $failures" }
            } finally {
                Set-Location ([IO.Path]::GetTempPath())
                Remove-Item $folder -Recurse -Force
            }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);
        var messages = smtp.Messages.Select(sent => MimeKit.MimeMessage.Load(new MemoryStream(sent))).ToArray();

        Assert.Equal(new[] { "Files", "Paths" }, messages.Select(message => message.Subject));
        Assert.Equal(new[] { "a.csv", "b.csv", "c.eml" }, messages[0].Attachments.Select(part => part.ContentType.Name));
        Assert.Equal(new[] { "b.csv", "a.csv" }, messages[1].Attachments.Select(part => part.ContentType.Name));
    }

    [Fact]
    public async Task Command_KeepsMessagesOfOnePipelineApart() {
        await using var smtp = new LoopbackSmtpServer();
        RunCommand($$"""
            $folder = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid())
            $null = New-Item -ItemType Directory $folder
            try {
                foreach ($name in 'a.csv', 'b.csv', 'given.txt') { Set-Content (Join-Path $folder $name) 'x' }
                Set-Location $folder
                $mail = @{ SmtpServer = '127.0.0.1'; Port = {{smtp.Port}}; From = 'joe@example.test'; To = 'ann@example.test'; Suppress = $true }
                $files = Get-Item 'a.csv', 'b.csv'
                $rendered = [pscustomobject] @{ Subject = 'Rendered'; Html = '<p>rendered</p>'; Attachments = @([pscustomobject] @{ FileName = 'secret.txt'; Data = [byte[]] 1 }); InlineResources = @([pscustomobject] @{ FileName = 'logo.png'; ContentId = 'logo'; Data = [byte[]] 1 }); Headers = @{ 'X-Rendered' = 'yes' } }
                $other = [pscustomobject] @{ Subject = 'Other'; Html = '<p>other</p>' }
                $given = @{ Text = 'given'; Attachment = 'given.txt'; Headers = @{ 'X-Given' = 'yes' } }
                $rendered, $files[0], $files[1] | Send-EmailMessage @mail @given
                $files[0], $rendered, $other, $files[1] | Send-EmailMessage @mail @given
                $rendered, $null | Send-EmailMessage @mail @given
            } finally {
                Set-Location ([IO.Path]::GetTempPath())
                Remove-Item $folder -Recurse -Force
            }
            Write-Output 'COMMAND_PROOF_PASSED'
            """);
        string[] messages = smtp.Messages.Select(sent => {
            var message = MimeKit.MimeMessage.Load(new MemoryStream(sent));
            var files = message.BodyParts.Select(part => part.ContentType.Name).Where(name => name != null);
            return $"{message.Subject}|{message.HtmlBody?.Trim()}|{message.TextBody?.Trim()}|{message.Headers["X-Rendered"]}|{message.Headers["X-Given"]}|{string.Join(",", files.OrderBy(name => name, StringComparer.Ordinal))}";
        }).ToArray();
        const string rendered = "Rendered|<p>rendered</p>|given|yes|yes|given.txt,logo.png,secret.txt";
        const string files = "||given||yes|a.csv,b.csv,given.txt";

        Assert.Equal(new[] { rendered, files, rendered, "Other|<p>other</p>|given||yes|given.txt", files, rendered, "||given||yes|given.txt" }, messages);
        Assert.All(smtp.RecipientCommands, command => Assert.Contains("ann@example.test", command));
    }

    [Fact]
    public async Task CopyMailToMailboxUploadsThroughAConnectionThatIsLost() {
        string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
        try {
            MailboxUploadSamples.CreatePst(Path.Combine(folder, "archive.pst"));
            foreach (int number in new[] { 1, 2 }) File.WriteAllText(Path.Combine(folder, number + ".eml"), $"Subject: File {number}\r\nMessage-ID: <{number}@example.test>\r\n\r\n");
            await using var server = new LoopbackImapMailbox();
            server.AddFolder("Sent", "\\Sent");
            server.OnAppend = (number, _) => number switch {
                2 => LoopbackImapMailbox.DropAfterStoring,
                9 => "NO [OVERQUOTA] full",
                _ => null
            };

            RunWithMailFiles($$"""
                $imap = Connect-IMAP -Server 127.0.0.1 -Port {{server.Port}} -Options None -UserName joe -Password test-only
                $folder = '{{Quote(folder)}}'
                $plan = Copy-MailToMailbox -Path "$folder\archive.pst" -Client $imap -WhatIf
                if (-not $plan.IsPlan -or $plan.ItemsPlanned -ne 6 -or $plan.Folders.Count -ne 6) { throw "Unexpected plan: $($plan | Out-String)" }
                if (@(Get-ChildItem $folder).Count -ne 3) { throw 'WhatIf wrote a file' }

                $first = Copy-MailToMailbox -Path "$folder\archive.pst" -Client $imap -TargetFolder Old
                if ($first.ItemsUploaded -ne 6 -or -not $first.IsSuccessful) { throw "Unexpected result: $($first | Out-String)" }
                if (-not (Test-Path -LiteralPath "$folder\mailbox-upload.joe.journal")) { throw 'No journal next to the source' }

                # The connection object still works after the reconnect.
                $files = Get-ChildItem $folder -Filter *.eml | Copy-MailToMailbox -Client $imap -ErrorAction SilentlyContinue -ErrorVariable problem -WarningVariable warning -WarningAction SilentlyContinue
                if ($files.ItemsUploaded -ne 2 -or $problem) { throw "Unexpected result: $($files | Out-String) $problem" }
                Remove-Item -LiteralPath "$folder\mailbox-upload.joe.journal"
                $full = Copy-MailToMailbox -Path "$folder\*.eml" -Client $imap -TargetFolder Full -ErrorAction SilentlyContinue -ErrorVariable problem -WarningVariable warning -WarningAction SilentlyContinue
                if ($full.ItemsFailed -ne 1 -or $problem.Count -ne 1 -or $problem[0].FullyQualifiedErrorId -notlike 'MailboxUploadStopped*' -or -not $warning) { throw "Unexpected result: $($full | Out-String) $problem" }

                # Tab completion escapes the brackets of a folder name.
                foreach ($name in 'cur', 'new', 'tmp') { $null = [IO.Directory]::CreateDirectory("$folder/Mail[1]/$name") }
                [IO.File]::WriteAllText("$folder/Mail[1]/cur/1.host", "Subject: Maildir`n`nx`n")
                $escaped = Copy-MailToMailbox -Path "$folder\Mail``[1``]" -Client $imap -WhatIf
                if ($escaped.ItemsPlanned -ne 1) { throw "Unexpected plan: $($escaped | Out-String)" }
                # Two servers on one host are two mailboxes.
                if ($escaped.Mailbox -ne 'joe on 127.0.0.1:{{server.Port}}') { throw "Unexpected mailbox: $($escaped.Mailbox)" }
                Write-Output 'COMMAND_PROOF_PASSED'
                """);

            Assert.Equal(new[] { "INBOX: File 1", "INBOX: File 2", "Old/A.B/Sent: Not the sent folder", "Old/A.B: Nested", "Old/Inbox: Flagged", "Old/Inbox: Plain", "Old/Sent Items: Sent", "Old/Trash: Deleted" },
                server.Folders.SelectMany(item => item.Messages.Select(message => $"{item.Name}: {message.Subject}")).OrderBy(text => text, StringComparer.Ordinal).ToArray());
        } finally {
            Directory.Delete(folder, recursive: true);
        }
    }

    // The development build keeps the module next to its libraries, so PowerShell 7 needs them in one load context.
    internal static void RunWithMailFiles(string body) => RunCommand($$"""
        if ($PSEdition -eq 'Core') { Get-ChildItem '{{Quote(Path.GetDirectoryName(typeof(CmdletSendEmailMessage).Assembly.Location)!)}}\*' -Include 'Mailozaurr*.dll', 'OfficeIMO.Email.dll', 'MimeKit*.dll' -Exclude '*PowerShell*', '*Tests*' | ForEach-Object { Add-Type -Path $_.FullName } }
        Import-Module '{{Quote(typeof(CmdletSendEmailMessage).Assembly.Location)}}'
        """ + "\n" + body, importModule: false);

    internal static void RunCommand(string body, bool importModule = true) {
        string assembly = typeof(CmdletSendEmailMessage).Assembly.Location;
        string script = "$ErrorActionPreference = 'Stop'; " + (importModule ? $"Import-Module '{Quote(assembly)}'; " : string.Empty) + body;
#if NETFRAMEWORK
        const string executable = "powershell.exe";
#else
        const string executable = "pwsh";
#endif
        using var process = new Process {
            StartInfo = new ProcessStartInfo(executable) {
                Arguments = "-NoLogo -NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
#if NETFRAMEWORK
        // When PowerShell 7 started the tests, this lists its modules, which Windows PowerShell can't load.
        process.StartInfo.EnvironmentVariables.Remove("PSModulePath");
#endif
        Assert.True(process.Start());
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30000)) {
            process.Kill();
            process.WaitForExit();
            // The output shows how far the script came.
            throw new TimeoutException("Owned PowerShell command proof exceeded 30 seconds. " + output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult());
        }
        string diagnostics = output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult();
        Assert.True(process.ExitCode == 0, diagnostics);
        Assert.Contains("COMMAND_PROOF_PASSED", diagnostics);
    }
}
