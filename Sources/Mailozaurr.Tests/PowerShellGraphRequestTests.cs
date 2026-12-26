namespace Mailozaurr.Tests;

[Collection("GraphCollection")]
public sealed class PowerShellGraphRequestTests {
    /// <summary>Runs Graph commands with a connection and with a fake Invoke-MgGraphRequest. Both record their requests, and nothing is sent.</summary>
    private static void Run(string body, MicrosoftCloud cloud = MicrosoftCloud.Global) {
        using var endpoint = new LoopbackIdentityEndpoint();
        string module = typeof(Mailozaurr.PowerShell.CmdletMoveGraphFolder).Assembly.Location.Replace("'", "''");
        PowerShellSmtpDeliveryTests.RunCommand($$"""
            if ($PSEdition -eq 'Core') {
                # Like the packaged module: everything in one load context, with its own System.Text.Json.
                $context = [Runtime.Loader.AssemblyLoadContext]::new('Mailozaurr')
                Get-ChildItem "$(Split-Path '{{module}}')/*" -Include 'Mailozaurr*.dll', 'MailKit.dll', 'MimeKit*.dll', 'OfficeIMO*.dll', 'System.*.dll' -Exclude '*Tests*', 'System.Management.Automation.dll' | ForEach-Object { $null = $context.LoadFromAssemblyPath($_.FullName) }
                Import-Module -Assembly ($context.Assemblies | Where-Object Location -EQ '{{module}}')
            } else {
                Import-Module '{{module}}'
            }
            $env:IDENTITY_ENDPOINT = '{{endpoint.Address}}'
            $env:IDENTITY_HEADER = 'test-only'
            # Nothing listens here, so a request that misses the handler can't leave the machine.
            $env:HTTPS_PROXY = 'http://127.0.0.1:9'
            [Net.WebRequest]::DefaultWebProxy = [Net.WebProxy]::new('http://127.0.0.1:9')
            $references = if ($PSEdition -eq 'Core') { @{} } else { @{ ReferencedAssemblies = 'System.Net.Http' } }
            Add-Type @references -TypeDefinition @'
            using System.Collections.Generic;
            using System.Net.Http;
            using System.Threading;
            using System.Threading.Tasks;
            public class RecordingHandler : HttpMessageHandler {
                public static readonly List<string> Requests = new List<string>();
                public static readonly List<string> Hosts = new List<string>();
                public static readonly List<string> Addresses = new List<string>();
                public static int Failures, Throttled, Dropped, Gone, SignIns, BrokenSignIn, MorePages;
                public static bool UnknownTenantAfterFailure;
                public static readonly Dictionary<string, object> Pages = new Dictionary<string, object>();
                public static string RetryAfter = "1";
                protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
                    string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync();
                    if (request.RequestUri.Host.StartsWith("login.")) {
                        if (++SignIns == BrokenSignIn) return new HttpResponseMessage((System.Net.HttpStatusCode)503) { Content = new StringContent("{}") };
                        if (UnknownTenantAfterFailure && Failures <= 0) return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { Content = new StringContent("{}") };
                        // Too short to be kept.
                        return new HttpResponseMessage { Content = new StringContent("{\"access_token\":\"t\",\"token_type\":\"Bearer\",\"expires_in\":60}") };
                    }
                    Hosts.Add(request.RequestUri.Host);
                    Addresses.Add(request.RequestUri.AbsoluteUri);
                    if (request.Method.Method != "GET") Requests.Add((request.Method + " " + request.RequestUri + " " + body).Trim());
                    if (Throttled-- > 0) {
                        var throttled = new HttpResponseMessage((System.Net.HttpStatusCode)429) { Content = new StringContent("") };
                        throttled.Headers.TryAddWithoutValidation("Retry-After", RetryAfter);
                        return throttled;
                    }
                    if (Dropped-- > 0) throw new HttpRequestException("The connection was closed.");
                    if (Failures-- > 0) return new HttpResponseMessage((System.Net.HttpStatusCode)503) { Content = new StringContent("") };
                    if (Gone-- > 0) return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { Content = new StringContent("") };
                    string answer = "{\"value\":[{\"id\":\"owner\",\"displayName\":\"Owner\",\"roles\":[\"owner\"]},{\"id\":\"reader\",\"displayName\":\"Reader\",\"roles\":[\"read\"]}]}";
                    if (MorePages-- > 0) answer = "{\"value\":[],\"@odata.nextLink\":\"" + request.RequestUri.AbsoluteUri + "\"}";
                    return new HttpResponseMessage { Content = new StringContent(answer) };
                }
            }
            '@
            # Connecting also loads the library in Windows PowerShell.
            $connection = Connect-EmailGraph -ManagedIdentity -Cloud {{cloud}}
            $library = $connection.Credential.GetType().Assembly
            $flags = [Reflection.BindingFlags] 'NonPublic, Static, Instance'
            $client = $library.GetType('Mailozaurr.MicrosoftGraphUtils').GetField('HttpClient', $flags).GetValue($null)
            $invoker = [Net.Http.HttpMessageInvoker]
            $field = $invoker.GetField('_handler', $flags)
            if (-not $field) { $field = $invoker.GetField('handler', $flags) }
            $field.SetValue($client, [RecordingHandler]::new())
            function Invoke-MgGraphRequest {
                [CmdletBinding()] param($Method, $Uri, $Body, $ContentType)
                # Without a host, the address belongs to the cloud Connect-MgGraph signed in to.
                if ($Uri -like '*://*') { throw "Invoke-MgGraphRequest got the host of one cloud: $Uri" }
                [RecordingHandler]::Requests.Add("$Method https://graph.microsoft.com/$Uri $Body".Trim())
                foreach ($page in [RecordingHandler]::Pages.GetEnumerator()) { if ("$Method $Uri" -like $page.Key) { return $page.Value } }
            }
            function Get-Requests([scriptblock] $Action) {
                [RecordingHandler]::Requests.Clear()
                $null = & $Action
                [RecordingHandler]::Requests -join '|'
            }
            function Assert-Requests($Name, [scriptblock] $Command, $Expected) {
                foreach ($route in @{ Connection = $connection }, @{ MgGraphRequest = $true }) {
                    $actual = Get-Requests { & $Command $route }
                    # The user name is escaped in the path, which .NET Framework shows unescaped.
                    $actual = $actual.Replace('joe@', 'joe%40')
                    if ($actual -notlike $Expected) { throw "$Name with $($route.Keys) sent: $actual" }
                }
                # The connection can't be ignored without a word.
                try { $null = & $Command @{ Connection = $connection; MgGraphRequest = $true }; throw 'No error' } catch { if ("$_" -notlike '*either -Connection or -MgGraphRequest*') { throw } }
            }
            function Assert-Error($Name, [scriptblock] $Command) {
                [RecordingHandler]::Requests.Clear()
                $failed = $false
                try { $null = & $Command } catch { $failed = $true }
                if (-not $failed -or [RecordingHandler]::Requests.Count) { throw "$Name should fail without a request: $([RecordingHandler]::Requests)" }
            }
            $user = @{ UserPrincipalName = 'joe@example.test'; Confirm = $false }
            """ + "\n" + body + "\nWrite-Output 'COMMAND_PROOF_PASSED'", importModule: false);
    }

    [Fact]
    public async Task TheTimeoutCanChangeBetweenRequests() {
        // Accepts connections and never answers.
        var silent = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        silent.Start();
        int original = MicrosoftGraphUtils.TimeoutSeconds;
        try {
            foreach (int seconds in new[] { 1, 2 }) {
                MicrosoftGraphUtils.TimeoutSeconds = seconds;
                Assert.Equal(seconds, MicrosoftGraphUtils.TimeoutSeconds);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MicrosoftGraphUtils.InvokeGraphApiAsync("GET", $"http://{silent.LocalEndpoint}/", cancellationToken: TestContext.Current.CancellationToken));
            }
        } finally {
            MicrosoftGraphUtils.TimeoutSeconds = original;
            silent.Stop();
        }
    }

    [Theory]
    [InlineData(MicrosoftCloud.Global, "graph.microsoft.com")]
    [InlineData(MicrosoftCloud.USGovDoD, "dod-graph.microsoft.us")]
    public void EveryCommandAsksTheCloudOfItsConnection(MicrosoftCloud cloud, string host) => Run($$"""
        function Get-Sample([type] $Type) {
            if ($Type.IsArray) { return , @(Get-Sample $Type.GetElementType()) }
            if ($Type -eq [string]) { return 'x' }
            if ($Type -eq [scriptblock]) { return {} }
            if ($Type.IsEnum) { return [Enum]::GetValues($Type).GetValue(0) }
            if ($Type -eq [switch]) { return $true }
            $sample = [Activator]::CreateInstance($Type)
            foreach ($property in $Type.GetProperties() | Where-Object { $_.CanWrite -and $_.PropertyType -eq [string] }) { $property.SetValue($sample, 'x') }
            $sample
        }
        $csv = [IO.Path]::GetTempFileName()
        $pst = Join-Path ([IO.Path]::GetTempPath()) "$([guid]::NewGuid()).pst"
        try {
            Set-Content -LiteralPath $csv -Value 'PermissionId,Role', 'one,read'
            $special = @{ CsvPath = $csv; Path = $pst; OutputPath = $pst; FilePath = $pst; PermissionId = 'one'; Permission = @{ roles = @('read') }; Role = 'Owner'; Status = 'Disabled'; DestinationFolderId = 'd'; Confirm = $false; RuleObject = $library.GetType('Mailozaurr.GraphInboxRule')::new() }
            $commands = (Get-Command Connect-EmailGraph).Module.ExportedCmdlets.Values | Where-Object { $_.Verb -ne 'Disconnect' -and $_.Parameters['Connection'].ParameterType.Name -eq 'GraphConnectionInfo' }
            if (@($commands).Count -lt 28) { throw "Only $(@($commands).Count) commands were found" }
            foreach ($command in $commands) {
                foreach ($set in $command.ParameterSets | Where-Object { $_.Parameters.Name -contains 'Connection' }) {
                    $name = "$($command.Name) ($($set.Name))"
                    [Console]::WriteLine($name)
                    $arguments = @{}
                    foreach ($parameter in $set.Parameters) {
                        if ($special.ContainsKey($parameter.Name)) { $arguments[$parameter.Name] = $special[$parameter.Name] }
                        elseif ($parameter.IsMandatory) { $arguments[$parameter.Name] = Get-Sample $parameter.ParameterType }
                    }
                    if ($command.Name -eq 'Set-GraphMessage') { $arguments['Read'] = $true }
                    if ($command.Name -eq 'Wait-GraphMessage') { $arguments['TimeoutSeconds'] = 1 }
                    [RecordingHandler]::Hosts.Clear()
                    # The answers fit no command in particular, so only the requests count. The connection is the last one.
                    try { $null = & $command @arguments 3>$null 2>$null } catch { $failure = $_ }
                    $hosts = @([RecordingHandler]::Hosts | Select-Object -Unique)
                    if ($hosts.Count -ne 1 -or $hosts[0] -ne '{{host}}') { throw "$name asked: '$hosts' $failure" }
                }
            }
        } finally {
            Remove-Item -LiteralPath $csv, $pst -ErrorAction SilentlyContinue
        }
        """, cloud);

    [Fact]
    public void AutomaticReplyChangesOnlyWhatIsGiven() => Run("""
        $path = 'PATCH https://graph.microsoft.com/v1.0/users/joe%40example.test/mailboxSettings '
        function Assert-Change($Name, $Change, $Expected) {
            # The fake answer has no mailbox settings, which is reported after the change was sent.
            $actual = (Get-Requests { Set-GraphAutomaticReply @user @Change -ErrorAction SilentlyContinue 3>$null }).Replace('joe@', 'joe%40')
            if ($actual -cne "$path{`"automaticRepliesSetting`":{$Expected}}") { throw "$Name sent: $actual" }
        }
        Assert-Change 'Status' @{ Status = 'Disabled' } '"status":"disabled"'
        Assert-Change 'Texts' @{ InternalMessage = 'In'; ExternalMessage = ''; ExternalAudience = 'ContactsOnly' } '"externalAudience":"contactsOnly","internalReplyMessage":"In","externalReplyMessage":""'
        $winter = '"scheduledStartDateTime":{"dateTime":"2026-12-24T11:00:00","timeZone":"UTC"}'
        $utc = [datetime]::SpecifyKind('2026-12-24 11:00', 'Utc')
        # Tokyo has no summer time. Warsaw does, so its offset differs between the two dates.
        Assert-Change 'A plain time in another zone' @{ Start = '2026-12-24 20:00'; TimeZone = 'Tokyo Standard Time' } $winter
        Assert-Change 'A summer time' @{ Status = 'Scheduled'; Start = '2026-12-24 12:00'; End = '2027-07-01 12:00'; TimeZone = 'Central European Standard Time' } "`"status`":`"scheduled`",$winter,`"scheduledEndDateTime`":{`"dateTime`":`"2027-07-01T10:00:00`",`"timeZone`":`"UTC`"}"
        Assert-Change 'A time with an offset' @{ Start = '2026-12-24T06:00:00-05:00' } $winter
        Assert-Change 'A time within a second' @{ Start = $utc.AddMilliseconds(100) } $winter.Replace('11:00:00', '11:00:00.1')
        Assert-Change 'A time in UTC' @{ Start = $utc } $winter
        Assert-Change 'A time of this computer' @{ Start = $utc.ToLocalTime() } $winter
        Assert-Change 'A plain time of this computer' @{ Start = [datetime]::SpecifyKind($utc.ToLocalTime(), 'Unspecified') } $winter
        foreach ($retries in 0, 1) {
            [RecordingHandler]::Failures = 1
            $sent = @(Get-Requests { Set-GraphAutomaticReply @user -Status Disabled -RetryCount $retries -ErrorAction SilentlyContinue 3>$null }) -join "`n"
            $count = [regex]::Matches($sent, 'PATCH').Count
            if ($count -ne $retries + 1) { throw "With $retries retries it was sent $count times" }
        }
        [RecordingHandler]::Failures = 0
        foreach ($command in { Get-GraphAutomaticReply -UserPrincipalName joe@example.test @args }, { Set-GraphAutomaticReply @user -Status Disabled @args }) {
            # The request itself waits once, and the command waits before it asks again.
            [RecordingHandler]::Throttled = 2
            $watch = [Diagnostics.Stopwatch]::StartNew()
            $null = & $command -Connection $connection -RetryCount 1 -ErrorAction SilentlyContinue 3>$null
            if ([RecordingHandler]::Throttled -ge 0) { throw "$command did not ask a third time" }
            if ($watch.ElapsedMilliseconds -lt 1900) { throw "$command waited only $($watch.ElapsedMilliseconds) ms" }
        }
        [RecordingHandler]::Throttled = 0
        if (Get-Requests { Set-GraphAutomaticReply @user -Status Disabled -WhatIf }) { throw 'WhatIf changed the mailbox' }
        Assert-Error 'Nothing to change' { Set-GraphAutomaticReply @user }
        Assert-Error 'An end before the start' { Set-GraphAutomaticReply @user -Start '2026-12-24' -End '2026-12-23' }
        Assert-Error 'Two time zones for one time' { Set-GraphAutomaticReply @user -Start ([datetime]::UtcNow) -TimeZone 'Tokyo Standard Time' }
        Assert-Error 'An unknown time zone' { Set-GraphAutomaticReply @user -Start '2026-12-24' -TimeZone 'Nowhere' }
        Assert-Error 'A time the clocks skip' { Set-GraphAutomaticReply @user -Start '2026-03-29 02:30' -TimeZone 'Central European Standard Time' }
        """);

    [Fact]
    public void SetGraphMessageChangesOnlyTheGivenReadState() => Run("""
        foreach ($route in @{ Connection = $connection }, @{ MgGraphRequest = $true }) {
            foreach ($read in $true, $false) {
                $sent = Get-Requests { Set-GraphMessage @user @route -MessageId m -Read:$read }
                if ($sent -notlike "PATCH *messages/m {`"isRead`":$("$read".ToLower())}") { throw "-Read:$read with $($route.Keys) sent: $sent" }
            }
            Assert-Error "Nothing to change with $($route.Keys)" { Set-GraphMessage @user @route -MessageId m }
        }
        """);

    [Fact]
    public void RetryCountRepeatsOnlyWhatCannotHappenTwice() => Run("""
        $event = $library.GetType('Mailozaurr.GraphEvent')::new()
        $rule = $library.GetType('Mailozaurr.GraphInboxRule')::new()
        $reads = @{
            'Get-EmailGraphFolder' = @{}; 'Get-EmailGraphMessage' = @{}; 'Get-EmailGraphMessageAttachment' = @{ MessageId = 'm' }; 'Get-GraphEvent' = @{}
            'Get-GraphInboxRule' = @{}; 'Get-GraphMailboxPermission' = @{}; 'Get-GraphMailboxStatistics' = @{}; 'Clear-GraphJunk' = @{ Preview = $true }
        }
        $repeatable = @{
            'Set-GraphMessage' = @{ MessageId = 'm'; Read = $true }; 'Set-GraphInboxRule' = @{ RuleId = 'r'; RuleObject = $rule }; 'Rename-GraphFolder' = @{ FolderId = 'f'; NewName = 'n' }
        }
        $deletions = @{
            'Remove-GraphEvent' = @{ EventId = 'e' }; 'Remove-GraphInboxRule' = @{ RuleId = 'r' }; 'Remove-GraphMailboxPermission' = @{ PermissionId = 'p' }; 'Remove-GraphMessage' = @{ MessageId = 'm' }
        }
        $once = @{
            'New-GraphEvent' = @{ Event = $event }; 'Set-GraphEvent' = @{ EventId = 'e'; Event = $event }; 'New-GraphInboxRule' = @{ RuleObject = $rule }
            'Add-GraphMailboxPermission' = @{ Permission = @{ roles = @('read') } }; 'Move-GraphMessage' = @{ MessageId = 'm'; DestinationFolderId = 'd' }
            'Move-GraphFolder' = @{ FolderId = 'f'; DestinationFolderId = 'd' }; 'Remove-GraphFolder' = @{ FolderId = 'f' }
        }
        # Every command with -RetryCount has its place here, or its own test.
        $module = (Get-Command Connect-EmailGraph).Module
        $known = @($reads.Keys) + $repeatable.Keys + $deletions.Keys + $once.Keys + 'Get-GraphAutomaticReply' + 'Set-GraphAutomaticReply'
        $missing = $module.ExportedCmdlets.Values | Where-Object { $_.Parameters['Connection'].ParameterType.Name -eq 'GraphConnectionInfo' -and $_.Parameters.ContainsKey('RetryCount') -and $_.Name -notin $known }
        if ($missing) { throw "Not covered: $missing" }
        function Invoke-Failing($Name, $Arguments, $Failure, $Retries) {
            [RecordingHandler]::Hosts.Clear()
            foreach ($kind in 'Failures', 'Throttled', 'Dropped', 'Gone') { [RecordingHandler]::$kind = [int] $Failure[$kind] }
            $arguments = $Arguments.Clone()
            if ((Get-Command $Name).Parameters.ContainsKey('Confirm')) { $arguments.Confirm = $false }
            $null = & $Name -UserPrincipalName joe@example.test -Connection $connection @arguments -RetryCount $Retries -ErrorAction SilentlyContinue -ErrorVariable problems 3>$null
            @{ Requests = [RecordingHandler]::Hosts.Count; Problem = "$(@($problems)[0])" }
        }
        function Assert-Outcome($Name, $Arguments, $Failure, $Retries, $Requests, $Problem) {
            $outcome = Invoke-Failing $Name $Arguments $Failure $Retries
            if ($outcome.Requests -lt $Requests -or ($Problem -and $outcome.Requests -ne $Requests) -or $outcome.Problem -notlike $Problem) {
                throw "$Name with $($Failure.Keys) and $Retries retries sent $($outcome.Requests) requests: $($outcome.Problem)"
            }
        }
        [RecordingHandler]::RetryAfter = '0'
        foreach ($group in $reads, $repeatable, $deletions) {
            foreach ($command in $group.GetEnumerator()) {
                foreach ($kind in 'Failures', 'Dropped') {
                    Assert-Outcome $command.Key $command.Value @{ $kind = 1 } 0 1 '?*'
                    Assert-Outcome $command.Key $command.Value @{ $kind = 2 } 2 3 ''
                }
            }
        }
        foreach ($command in $deletions.GetEnumerator()) {
            # The first answer was lost, and the second one says that nothing is left to delete.
            Assert-Outcome $command.Key $command.Value @{ Failures = 1; Gone = 1 } 1 2 ''
            Assert-Outcome $command.Key $command.Value @{ Gone = 1 } 1 1 '?*'
            Assert-Outcome $command.Key $command.Value @{ Throttled = 2; Gone = 1 } 1 3 '?*'
        }
        foreach ($command in $once.GetEnumerator()) {
            Assert-Outcome $command.Key $command.Value @{ Failures = 1 } 3 1 '?*'
            Assert-Outcome $command.Key $command.Value @{ Dropped = 1 } 3 1 '?*'
            # A throttled request was not carried out. The request itself is repeated once, then the command repeats it.
            Assert-Outcome $command.Key $command.Value @{ Throttled = 2 } 1 3 ''
        }
        # A deletion that fails doesn't list or write the messages again.
        [RecordingHandler]::Hosts.Clear()
        $script:seen = 0
        Get-EmailGraphMessage -UserPrincipalName joe@example.test -Connection $connection -Delete -Confirm:$false -RetryCount 2 3>$null | ForEach-Object { if (-not $script:seen++) { [RecordingHandler]::Failures = 1 } }
        if ($script:seen -ne 2) { throw "Wrote $script:seen messages" }
        [RecordingHandler]::RetryAfter = '2592000'
        foreach ($group in $reads, $repeatable, $deletions, $once) {
            foreach ($command in $group.GetEnumerator()) { Assert-Outcome $command.Key $command.Value @{ Throttled = 9 } 3 1 '*asks to wait 43,200 minutes*' }
        }
        """);

    [Fact]
    public void ACredentialCarriesItsCloudToTheCommandThatSignsIn() => Run("""
        $credential = ConvertTo-GraphCredential -ManagedIdentity -Cloud China
        $connection = Connect-EmailGraph -Credential $credential
        if ($connection.Cloud -ne 'China') { throw "Connected to $($connection.Cloud)" }
        try { $null = Connect-EmailGraph -Credential $credential -Cloud USGov; throw 'No error' } catch { if ("$_" -notlike '*for the China cloud, not for USGov*') { throw } }
        """);

    [Fact]
    public void MoveFolderSendsItsDestinationOnBothRoutes() => Run("""
        $folder = 'POST https://graph.microsoft.com/v1.0/users/joe%40example.test/mailFolders/f/move '
        Assert-Requests 'A folder' { param($route) Move-GraphFolder @user @route -FolderId f -DestinationFolderId d } ($folder + '{"destinationId":"d"}')
        Assert-Requests 'The root' { param($route) Move-GraphFolder @user @route -FolderId f -Root } ($folder + '{"destinationId":"msgfolderroot"}')
        Assert-Error 'No destination' { Move-GraphFolder @user -FolderId f }
        Assert-Error 'No destination with a connection' { Move-GraphFolder @user -FolderId f -Connection $connection }
        Assert-Error 'No destination with Invoke-MgGraphRequest' { Move-GraphFolder @user -FolderId f -MgGraphRequest }
        """);

    [Fact]
    public void PermissionCommandsSendTheirDataOnBothRoutes() => Run("""
        $add = 'POST https://graph.microsoft.com/v1.0/users/joe%40example.test/permissions *'
        $remove = 'DELETE https://graph.microsoft.com/v1.0/users/joe%40example.test/permissions/'
        $permission = $library.GetType('Mailozaurr.GraphMailboxPermission')
        $object = $permission::new()
        $object.Id = 'one'
        $object.Roles = 'Owner'
        $csv = [IO.Path]::GetTempFileName()
        try {
            Set-Content -LiteralPath $csv -Value 'PermissionId,Role', 'one,read', 'two,read'
            Assert-Requests 'Add a table' { param($route) Add-GraphMailboxPermission @user @route -Permission @{ roles = @('read'); grantedTo = @{ user = @{ id = 'x' } } } } "$add`"user`":{`"id`":`"x`"}*"
            Assert-Requests 'Add an object' { param($route) $object | Add-GraphMailboxPermission @user @route } "$add`"owner`"*"
            Assert-Requests 'Add a file' { param($route) Add-GraphMailboxPermission @user @route -CsvPath $csv } "$add`"one`"*|$add`"two`"*"
            Assert-Requests 'Remove an id' { param($route) Remove-GraphMailboxPermission @user @route -PermissionId one, two } "${remove}one|${remove}two"
            Assert-Requests 'Remove an object' { param($route) $object | Remove-GraphMailboxPermission @user @route } "${remove}one"
            Assert-Requests 'Remove a file' { param($route) Remove-GraphMailboxPermission @user @route -CsvPath $csv } "${remove}one|${remove}two"
            $filtered = (Get-Requests { Remove-GraphMailboxPermission @user -Connection $connection -Role Owner }).Replace('joe@', 'joe%40')
            if ($filtered -ne "${remove}owner") { throw "The filter removed: $filtered" }
            foreach ($route in @{ Connection = $connection }, @{ MgGraphRequest = $true }) {
                $simulated = Get-Requests { Remove-GraphMailboxPermission @user @route -CsvPath $csv -WhatIf }
                if ($simulated) { throw "WhatIf removed: $simulated" }
                Assert-Error 'Nothing to add' { Add-GraphMailboxPermission @user @route }
                Assert-Error 'Nothing to remove' { Remove-GraphMailboxPermission @user @route }
                Assert-Error 'A permission without an id' { Remove-GraphMailboxPermission @user @route -MailboxPermission ($permission::new()) }
            }
            Assert-Error 'An empty filter' { Remove-GraphMailboxPermission @user -Connection $connection -Role @() }
        } finally {
            Remove-Item -LiteralPath $csv
        }
        """);

    [Fact]
    public void RuleCommandsSendTheirRuleOnBothRoutes() => Run("""
        $rules = 'https://graph.microsoft.com/v1.0/users/joe%40example.test/mailFolders/inbox/messageRules'
        $rule = $library.GetType('Mailozaurr.GraphInboxRule')::new()
        $rule.DisplayName = 'x'
        $table = @{ displayName = 'x'; sequence = 2; conditions = @{ senderContains = @('boss') } }
        Assert-Requests 'New from a table' { param($route) New-GraphInboxRule @user @route -Rule $table } "POST $rules *`"displayName`":`"x`",`"sequence`":2*`"senderContains`":[[]`"boss`"]*"
        # The type can be the one of PowerShell or the one of the module.
        $copies = @([AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -eq 'System.Text.Json' })
        if ($copies.Count -lt $(if ($PSEdition -eq 'Core') { 2 } else { 1 })) { throw "Copies of System.Text.Json: $copies" }
        foreach ($copy in $copies) {
            $type = $copy.GetType('System.Text.Json.JsonDocument')
            $parse = $type.GetMethods() | Where-Object { $_.Name -eq 'Parse' -and $_.GetParameters()[0].ParameterType -eq [string] }
            $element = $type.GetProperty('RootElement').GetValue($parse.Invoke($null, @('{"senderContains":["boss"]}', $parse.GetParameters()[1].ParameterType::new())))
            Assert-Requests 'New with a JSON value' { param($route) New-GraphInboxRule @user @route -Rule @{ displayName = 'x'; conditions = $element } } "POST $rules *`"senderContains`":[[]`"boss`"]*"
        }
        Assert-Requests 'New with an object in the table' { param($route) New-GraphInboxRule @user @route -Rule @{ displayName = 'x'; conditions = [pscustomobject] @{ senderContains = @('boss') } } } "POST $rules *`"senderContains`":[[]`"boss`"]*"
        $endless = @{ displayName = 'x' }
        $endless.conditions = $endless
        $list = [Collections.ArrayList]::new()
        $null = $list.Add($list)
        Assert-Requests 'New from an object' { param($route) New-GraphInboxRule @user @route -RuleObject $rule } "POST $rules *`"displayName`":`"x`"*"
        Assert-Requests 'New from parameters' { param($route) New-GraphInboxRule @user @route -DisplayName x } "POST $rules *`"displayName`":`"x`"*"
        Assert-Requests 'Set from a table' { param($route) Set-GraphInboxRule @user @route -RuleId r -Rule $table } "PATCH $rules/r *`"displayName`":`"x`",`"sequence`":2*`"senderContains`":[[]`"boss`"]*"
        Assert-Requests 'Set from an object' { param($route) Set-GraphInboxRule @user @route -RuleId r -RuleObject $rule } "PATCH $rules/r *`"displayName`":`"x`"*"
        foreach ($route in @{ Connection = $connection }, @{ MgGraphRequest = $true }) {
            Assert-Error 'No new rule' { New-GraphInboxRule @user @route }
            Assert-Error 'A table that contains itself' { New-GraphInboxRule @user @route -Rule $endless }
            Assert-Error 'A list that contains itself' { New-GraphInboxRule @user @route -Rule @{ displayName = 'x'; conditions = $list } }
            Assert-Error 'A value JSON has no form for' { New-GraphInboxRule @user @route -Rule @{ displayName = [Threading.Thread]::CurrentThread } }
            Assert-Error 'No change' { Set-GraphInboxRule @user @route -RuleId r }
        }
        """);

    [Fact]
    public void AFailedSignInIsNoAnswerToTheRequest() => Run("""
        $cache = Join-Path ([IO.Path]::GetTempPath()) "$([guid]::NewGuid()).json"
        $env:MAILOZAURR_OAUTH_CACHE_PATH = $cache
        try {
            $credential = $library.GetType('Mailozaurr.GraphCredential')::new()
            $credential.ClientId = $credential.ClientSecret = 'x'
            $credential.DirectoryId = 'tenant'
            $connection = $connection.GetType()::new()
            $connection.Credential = $credential
            $connection.IsConnected = $true

            # The sign-in belongs to the command. Another one before the request would fail here.
            [RecordingHandler]::BrokenSignIn = 2
            $sent = Get-Requests { Move-GraphMessage @user -Connection $connection -MessageId m -DestinationFolderId d -RetryCount 1 -ErrorAction Stop }
            if ($sent -notlike 'POST *' -or $sent -like '*|*') { throw "Move sent: $sent" }
            # When it fails, nothing was sent yet, so even a move is safe to repeat.
            [RecordingHandler]::SignIns = 0
            [RecordingHandler]::BrokenSignIn = 1
            $sent = Get-Requests { Move-GraphMessage @user -Connection $connection -MessageId m -DestinationFolderId d -RetryCount 1 -ErrorAction Stop 3>$null }
            if ($sent -notlike 'POST *' -or $sent -like '*|*') { throw "Move after a failed sign-in sent: $sent" }
            [RecordingHandler]::BrokenSignIn = 0

            # The message may still be there: only the tenant wasn't found.
            [RecordingHandler]::Failures = 1
            [RecordingHandler]::UnknownTenantAfterFailure = $true
            Remove-GraphMessage @user -Connection $connection -MessageId m -RetryCount 2 -ErrorAction SilentlyContinue -ErrorVariable problems 3>$null
            if (-not $problems) { throw 'A failed sign-in counted as a deleted message' }
        } finally {
            Remove-Item -LiteralPath $cache -ErrorAction SilentlyContinue
        }
        """);

    [Fact]
    public void DeletingWhatWasFoundWorksWithInvokeMgGraphRequest() => Run("""
        $messages = 'https://graph.microsoft.com/v1.0/users/joe%40example.test/messages'
        $pages = [RecordingHandler]::Pages
        $pages['GET *messages?*page=2*'] = [pscustomobject] @{ value = @([pscustomobject] @{ id = 'three'; subject = 'Third' }) }
        $pages['GET *messages?*importance*'] = @{ value = @(@{ id = 'one'; subject = 'First'; from = @{ emailAddress = @{ address = 'a@example.test' } } }, @{ id = 'two' }); '@odata.nextLink' = 'https://graph.microsoft.us/v1.0/users/x/messages?page=2' }
        $arguments = @{ UserPrincipalName = 'joe@example.test'; MgGraphRequest = $true; Delete = $true; Priority = 'High'; Property = 'subject'; Filter = 'a eq 1 or b eq 2' }
        function Get-Deleted([scriptblock] $Action) { (Get-Requests $Action).Split('|') -like 'DELETE*' -join '|' }

        $script:found = $null
        $deleted = Get-Deleted { $script:found = @(Get-EmailGraphMessage @arguments -Confirm:$false) }
        if ($deleted -ne "DELETE $messages/one|DELETE $messages/two|DELETE $messages/three") { throw "Deleted: $deleted" }
        if ("$($found.Id)" -ne 'one two three' -or $found[0].From -ne 'a@example.test' -or $found[2].Subject -ne 'Third') { throw "Returned: $($found | Out-String)" }
        $list = [uri]::UnescapeDataString([RecordingHandler]::Requests[0])
        if ($list -notlike "*importance eq 'high' and (a eq 1 or b eq 2)*" -or $list -notlike '*subject,id*') { throw "Asked for: $list" }
        $deleted = Get-Deleted { Get-EmailGraphMessage @arguments -Limit 1 -Confirm:$false }
        if ($deleted -ne "DELETE $messages/one") { throw "With a limit it deleted: $deleted" }
        $deleted = Get-Deleted { Get-EmailGraphMessage @arguments -WhatIf }
        if ($deleted) { throw "WhatIf deleted: $deleted" }

        # A page elsewhere is not followed, and nothing is deleted from a list that is incomplete.
        $pages['GET *messages?*importance*'] = @{ value = @(@{ id = 'one' }); '@odata.nextLink' = 'https://graph.microsoft.com.example.test/v1.0/x' }
        $deleted = Get-Deleted { try { Get-EmailGraphMessage @arguments -Confirm:$false; throw 'No error' } catch { if ("$_" -notlike '*next page*') { throw } } }
        if ($deleted) { throw "Deleted from an incomplete list: $deleted" }

        $pages.Clear()
        $pages['GET *junkemail*'] = @{ value = @(
            @{ id = 'kept'; from = @{ emailAddress = @{ address = 'boss@example.test' } } }
            @{ id = 'invoice'; hasAttachments = $true }
            @{ id = 'spam'; hasAttachments = $true }) }
        $pages['GET *invoice/attachments*'] = @{ value = @(@{ name = 'invoice.PDF' }) }
        $pages['GET *spam/attachments*'] = @{ value = @(@{ name = 'spam.exe' }) }
        $skip = @{ UserPrincipalName = 'joe@example.test'; MgGraphRequest = $true; SkipFrom = 'boss@example.test'; SkipAttachmentExtension = '.pdf' }
        $deleted = Get-Deleted { Clear-GraphJunk @skip -Confirm:$false }
        if ($deleted -ne "DELETE $messages/spam") { throw "Junk deleted: $deleted" }
        $preview = $null
        $deleted = Get-Deleted { $script:preview = @(Clear-GraphJunk @skip -Preview) }
        if ($deleted -or $script:preview.Count -ne 1 -or $script:preview[0].id -ne 'spam') { throw "Preview: $deleted $($script:preview | Out-String)" }

        # An error that doesn't stop the script by itself is still an error.
        function Invoke-MgGraphRequest { [CmdletBinding()] param($Method, $Uri, $Body, $ContentType) Write-Error 'Forbidden' }
        try { Clear-GraphJunk @skip -Confirm:$false; throw 'No error' } catch { if ("$_" -notlike '*Forbidden*') { throw } }
        """);

    [Fact]
    public void ImportanceFiltersOnBothRoutes() => Run("""
        foreach ($route in @{ Connection = $connection }, @{ MgGraphRequest = $true }) {
            [RecordingHandler]::Addresses.Clear()
            $null = Get-Requests { Get-EmailGraphMessage -UserPrincipalName joe@example.test @route -Priority Low }
            $asked = [uri]::UnescapeDataString("$([RecordingHandler]::Addresses) $([RecordingHandler]::Requests)")
            if ($asked -notlike "*importance eq 'low'*") { throw "$($route.Keys) asked for: $asked" }
        }
        """);

    [Fact]
    public void ReadingSeveralPagesRenewsTheSignIn() => Run("""
        $cache = Join-Path ([IO.Path]::GetTempPath()) "$([guid]::NewGuid()).json"
        $env:MAILOZAURR_OAUTH_CACHE_PATH = $cache
        try {
            $credential = $library.GetType('Mailozaurr.GraphCredential')::new()
            $credential.ClientId = $credential.ClientSecret = 'x'
            $credential.DirectoryId = 'tenant'
            $connection = $connection.GetType()::new()
            $connection.Credential = $credential
            $connection.IsConnected = $true
            foreach ($command in { Get-GraphMailboxStatistics @common }, { Get-EmailGraphFolder @common }, { Get-EmailGraphMessage @common },
                { Get-EmailGraphMessageAttachment @common -MessageId m }, { Clear-GraphJunk @common -Preview }) {
                $common = @{ UserPrincipalName = 'joe@example.test'; Connection = $connection }
                [RecordingHandler]::SignIns = 0
                [RecordingHandler]::Addresses.Clear()
                [RecordingHandler]::MorePages = 2
                $null = & $command
                # The test's tokens are too short-lived to be used twice.
                $requests = [RecordingHandler]::Addresses.Count
                if ($requests -lt 3 -or [RecordingHandler]::SignIns -lt $requests) { throw "$command signed in $([RecordingHandler]::SignIns) times for $requests requests" }
            }
        } finally {
            Remove-Item -LiteralPath $cache -ErrorAction SilentlyContinue
        }
        """);

    [Fact]
    public void DeletingStopsWhenAFilterWouldBeIgnored() => Run("""
        $filters = @{ Subject = 'x'; FromContains = 'x'; ToContains = 'x'; Priority = 'Low'; Since = [datetime] '2026-01-01'; Before = [datetime] '2026-01-01' }
        foreach ($route in @{ Connection = $connection }, @{ MgGraphRequest = $true }) {
            function Assert-Stopped($Arguments, $Expected) {
                [RecordingHandler]::Hosts.Clear()
                [RecordingHandler]::Requests.Clear()
                $problem = $null
                try { $null = Get-EmailGraphMessage @user @route @Arguments -Delete } catch { $problem = "$_" }
                if ([RecordingHandler]::Hosts.Count -or [RecordingHandler]::Requests.Count) { throw "$($route.Keys) with $($Arguments.Keys) sent requests: $([RecordingHandler]::Requests)" }
                if ($problem -notlike $Expected) { throw "$($route.Keys) with $($Arguments.Keys) said: $problem" }
            }
            foreach ($name in $filters.Keys) {
                Assert-Stopped @{ All = $true; $name = $filters[$name] } "*-All ignores -$name,*Leave out -All*"
                # Reading is not dangerous, so it still returns everything.
                $filter = @{ $name = $filters[$name] }
                [RecordingHandler]::Addresses.Clear()
                $sent = Get-Requests { Get-EmailGraphMessage -UserPrincipalName joe@example.test @route @filter -All -WarningVariable script:warnings 3>$null }
                if ("$script:warnings" -notlike "*-$name is ignored because of -All*") { throw "$name warned: $script:warnings" }
                if ("$sent $([RecordingHandler]::Addresses)" -like '*filter=*') { throw "$name changed the result: $sent $([RecordingHandler]::Addresses)" }
            }
            Assert-Stopped @{ Subject = '' } '*-Subject has no value*'
            Assert-Stopped @{ Since = $null; Filter = ' ' } '*-Since, -Filter has no value*'
            Assert-Stopped @{ Limit = 0 } '*-Limit has to be at least 1*'
        }
        """);
}
