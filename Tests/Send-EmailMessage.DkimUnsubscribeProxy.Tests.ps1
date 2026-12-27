BeforeAll {
    $script:Peers = [System.Collections.Generic.List[object]]::new()

    # One-connection loopback peer on its own runspace. It answers each line with the script block's replies
    # and returns everything the client sent, so no test can reach a real server.
    function Start-LoopbackPeer {
        param([string] $Greeting, [scriptblock] $Responder)

        $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
        $listener.Start()
        $shell = [powershell]::Create()
        $null = $shell.AddScript({
                param($Listener, $Greeting, $ResponderText)
                $respond = [scriptblock]::Create($ResponderText)
                $client = $Listener.AcceptTcpClient()
                $client.ReceiveTimeout = 15000
                try {
                    $stream = $client.GetStream()
                    $reader = [System.IO.StreamReader]::new($stream, [System.Text.Encoding]::ASCII)
                    $writer = [System.IO.StreamWriter]::new($stream, [System.Text.Encoding]::ASCII)
                    $writer.NewLine = "`r`n"
                    $writer.AutoFlush = $true
                    if ($Greeting) { $writer.WriteLine($Greeting) }
                    while ($null -ne ($line = $reader.ReadLine())) {
                        $line
                        foreach ($reply in (& $respond $line)) { $writer.WriteLine($reply) }
                    }
                } catch [System.IO.IOException] {
                    # The client may drop the connection after a refusal.
                } finally {
                    $client.Dispose()
                }
            }).AddArgument($listener).AddArgument($Greeting).AddArgument($Responder.ToString())
        $peer = [pscustomobject]@{
            Port     = $listener.LocalEndpoint.Port
            Listener = $listener
            Shell    = $shell
            Pending  = $shell.BeginInvoke()
        }
        $script:Peers.Add($peer)
        $peer
    }

    function Stop-LoopbackPeer {
        param($Peer)
        try {
            if (-not $Peer.Pending.AsyncWaitHandle.WaitOne(15000)) {
                $Peer.Listener.Stop()
                throw 'The loopback peer did not finish.'
            }
            $Peer.Shell.EndInvoke($Peer.Pending)
        } finally {
            $Peer.Listener.Stop()
            $Peer.Shell.Dispose()
        }
    }

    function Get-RefusingProxy {
        Start-LoopbackPeer -Responder { param($line) if ($line -eq '') { 'HTTP/1.1 403 Forbidden'; 'Content-Length: 0'; '' } }
    }
}

AfterAll {
    # A peer still waiting after a failed test would keep PowerShell from ending.
    foreach ($peer in $script:Peers) {
        $peer.Listener.Stop()
        $peer.Shell.Dispose()
    }
}

Describe 'Send-EmailMessage DKIM and unsubscribe headers' {
    BeforeAll {
        $rsa = [System.Security.Cryptography.RSA]::Create()
        if ($rsa.KeySize -lt 2048) {
            $rsa.Dispose()
            $rsa = [System.Security.Cryptography.RSACryptoServiceProvider]::new(2048)
            $rsa.PersistKeyInCsp = $false
        }
        $key = $rsa.ExportParameters($true)
        $rsa.Dispose()

        # PKCS#1 DER by hand: Windows PowerShell has no PEM export for RSA keys.
        function ConvertTo-DerElement {
            param([byte] $Tag, [byte[]] $Content)
            $length = $Content.Length
            $prefix = if ($length -lt 128) { $length } elseif ($length -lt 256) { 0x81, $length } else { 0x82, ($length -shr 8), ($length -band 0xFF) }
            [byte[]] (@($Tag) + @($prefix) + $Content)
        }
        $integers = foreach ($value in [byte[]] 0, $key.Modulus, $key.Exponent, $key.D, $key.P, $key.Q, $key.DP, $key.DQ, $key.InverseQ) {
            $bytes = [byte[]] $value
            # About one key in a hundred has a value that starts with a zero, which DER doesn't allow here.
            $first = 0
            while ($first -lt $bytes.Length - 1 -and $bytes[$first] -eq 0) { $first++ }
            $bytes = [byte[]] $bytes[$first..($bytes.Length - 1)]
            if ($bytes[0] -ge 0x80) { $bytes = [byte[]] (@(0) + $bytes) }
            ConvertTo-DerElement -Tag 2 -Content $bytes
        }
        $der = ConvertTo-DerElement -Tag 0x30 -Content ([byte[]] $integers)
        $script:Pem = "-----BEGIN RSA PRIVATE KEY-----`n" +
            [Convert]::ToBase64String($der, [Base64FormattingOptions]::InsertLineBreaks) +
            "`n-----END RSA PRIVATE KEY-----`n"
    }

    It 'sends a signed message that carries one-click unsubscribe headers' {
        $server = Start-LoopbackPeer -Greeting '220 loopback' -Responder {
            param($line)
            if ($script:inData) {
                if ($line -eq '.') { $script:inData = $false; '250 accepted' }
            } elseif ($line -like 'DATA*') { $script:inData = $true; '354 go' }
            elseif ($line -like 'QUIT*') { '221 bye' }
            else { '250 ok' }
        }

        $result = Send-EmailMessage -From 'sender@example.com' -To 'recipient@example.com' -Subject 'Signed' -Text 'Hello' `
            -Server '127.0.0.1' -Port $server.Port -SecureSocketOptions None `
            -DkimDomain 'example.com' -DkimSelector 'test' -DkimPrivateKey $script:Pem `
            -ListUnsubscribe 'unsubscribe@example.com', 'https://example.com/u/1' -ListUnsubscribeOneClick

        $sent = (Stop-LoopbackPeer $server) -join "`n"
        $result.Status | Should -BeTrue
        $headers = ($sent -split "`n`n", 2)[0] -replace "`n[ `t]+", ' '
        $headers | Should -Match 'List-Unsubscribe: <mailto:unsubscribe@example\.com>, <https://example\.com/u/1>'
        $headers | Should -Match 'List-Unsubscribe-Post: List-Unsubscribe=One-Click'
        $signature = ([regex]::Match($headers, '(?m)^DKIM-Signature: .*$').Value) -replace '\s', ''
        $signature | Should -Match 'd=example\.com;'
        $signature | Should -Match 's=test;'
        $signature | Should -Match '(?i):list-unsubscribe-post'
    }

    It 'rejects <Name> before connecting' -TestCases @(
        @{ Name = 'DKIM without a key'; Extra = @{ DkimDomain = 'example.com'; DkimSelector = 'test' }; Message = '*DKIM signing needs*' }
        @{ Name = 'one-click without a URL'; Extra = @{ ListUnsubscribe = 'u@example.com'; ListUnsubscribeOneClick = $true }; Message = '*https URL*' }
        @{ Name = 'a proxy with an API provider'; Extra = @{ Proxy = 'socks5://127.0.0.1:1'; SendGrid = $true }; Message = '*SMTP only*' }
    ) {
        $arguments = @{ From = 'sender@example.com'; To = 'recipient@example.com'; Subject = 's'; Text = 't' }
        if ($Extra.ContainsKey('SendGrid')) {
            $arguments.Credential = [pscredential]::new('key', (ConvertTo-SecureString 'x' -AsPlainText -Force))
        } else {
            $arguments.Server = '127.0.0.1'
        }
        { Send-EmailMessage @arguments @Extra -WhatIf -ErrorAction Stop } | Should -Throw $Message
    }

    It 'warns when a sent message loses its old DKIM signature' {
        $path = Join-Path $TestDrive 'received.eml'
        "DKIM-Signature: v=1; d=example.com`r`nFrom: a@example.com`r`nTo: b@example.com`r`nSubject: Old`r`n`r`nBody`r`n" | Set-Content -LiteralPath $path -NoNewline

        $null = Send-EmailMessage -Content $path -Subject 'New' -Server '127.0.0.1' -WhatIf -WarningVariable warnings -WarningAction SilentlyContinue

        @($warnings) -match 'DKIM' | Should -HaveCount 1
    }

    It 'rejects List-Unsubscribe with Microsoft Graph' {
        $credential = [pscredential]::new('client@tenant', (ConvertTo-SecureString 'x' -AsPlainText -Force))
        { Send-EmailMessage -From 'sender@example.com' -To 'recipient@example.com' -Subject 's' -Text 't' -Graph -Credential $credential `
                -ListUnsubscribe 'u@example.com' -WhatIf -ErrorAction Stop } | Should -Throw '*x-*'
    }
}

Describe '<Command> -Proxy' -ForEach @(
    @{ Command = 'Connect-IMAP'; Port = 993; Invoke = { param($proxy, $credential) Connect-IMAP -Server 'mail.invalid' -UserName 'u' -Password 'p' -Proxy $proxy -ProxyCredential $credential -TimeOut 10000 -WarningAction SilentlyContinue } }
    @{ Command = 'Connect-POP3'; Port = 995; Invoke = { param($proxy, $credential) Connect-POP3 -Server 'mail.invalid' -UserName 'u' -Password 'p' -Proxy $proxy -ProxyCredential $credential -TimeOut 10000 -WarningAction SilentlyContinue } }
    @{ Command = 'Send-EmailMessage'; Port = 587; Invoke = { param($proxy, $credential) Send-EmailMessage -From 'a@example.com' -To 'b@example.com' -Subject 's' -Text 't' -Server 'mail.invalid' -Proxy $proxy -ProxyCredential $credential -WarningAction SilentlyContinue } }
    @{ Command = 'Test-SmtpConnection'; Port = 587; Invoke = { param($proxy, $credential) Test-SmtpConnection -Server 'mail.invalid' -Proxy $proxy -ProxyCredential $credential -ErrorAction SilentlyContinue -WarningAction SilentlyContinue } }
) {
    It 'asks the proxy for the mail server with the proxy credential' {
        $proxy = Get-RefusingProxy
        $credential = [pscredential]::new('relay', (ConvertTo-SecureString 'proxy-secret' -AsPlainText -Force))

        try { $null = & $Invoke "http://127.0.0.1:$($proxy.Port)" $credential } catch { Write-Verbose $_.Exception.Message }

        $request = Stop-LoopbackPeer $proxy
        $request[0] | Should -Be "CONNECT mail.invalid:$Port HTTP/1.1"
        $expected = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('relay:proxy-secret'))
        $request | Should -Contain "Proxy-Authorization: Basic $expected"
    }
}
