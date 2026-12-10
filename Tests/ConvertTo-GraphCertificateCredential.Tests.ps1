Describe 'ConvertTo-GraphCertificateCredential cmdlet' {
    It 'Cmdlet derives from AsyncPSCmdlet' {
        $base = [Mailozaurr.PowerShell.CmdletConvertToGraphCertificateCredential].BaseType
        $base.FullName | Should -Be 'Mailozaurr.PowerShell.AsyncPSCmdlet'
    }

    It 'exposes CertificatePasswordSecureString as a SecureString parameter' {
        $command = Get-Command ConvertTo-GraphCertificateCredential

        $command.Parameters.ContainsKey('CertificatePasswordSecureString') | Should -BeTrue
        $command.Parameters['CertificatePasswordSecureString'].ParameterType | Should -Be ([securestring])
    }

    It 'exposes SecretName for vault-based certificate password resolution' {
        $command = Get-Command ConvertTo-GraphCertificateCredential

        $command.Parameters.ContainsKey('SecretName') | Should -BeTrue
        $command.Parameters['SecretName'].ParameterType | Should -Be ([string])
    }

    It 'exposes VaultName for vault selection' {
        $command = Get-Command ConvertTo-GraphCertificateCredential

        $command.Parameters.ContainsKey('VaultName') | Should -BeTrue
        $command.Parameters['VaultName'].ParameterType | Should -Be ([string])
    }

    It 'connects directly to Graph when given a certificate token credential' -Skip:($PSVersionTable.PSEdition -eq 'Desktop') {
        $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
        $originalProxy = [System.Net.Http.HttpClient]::DefaultProxy
        $job = $null
        try {
            $listener.Start()
            $port = $listener.LocalEndpoint.Port
            [System.Net.Http.HttpClient]::DefaultProxy = [System.Net.WebProxy]::new("http://127.0.0.1:$port")
            $job = Start-ThreadJob -ArgumentList $listener -ScriptBlock {
                param($Listener)
                $client = $Listener.AcceptTcpClient()
                try {
                    $client.ReceiveTimeout = 5000
                    $stream = $client.GetStream()
                    $reader = [System.IO.StreamReader]::new($stream)
                    $requestLine = $reader.ReadLine()
                    # Reject the tunnel so all traffic stays on loopback.
                    $response = [System.Text.Encoding]::ASCII.GetBytes("HTTP/1.1 403 Forbidden`r`nContent-Length: 0`r`nConnection: close`r`n`r`n")
                    $stream.Write($response, 0, $response.Length)
                    $requestLine
                } finally {
                    $client.Dispose()
                }
            }

            # Use a synthetic token in the converter's credential format.
            $token = ConvertTo-SecureString 'fixture-access-token' -AsPlainText -Force
            $credential = [pscredential]::new('Mailozaurr.GraphAccessToken', $token)
            $graphFailure = $null
            Send-EmailMessage -Graph -Credential $credential -From 'reports@example.test' `
                -To 'reader@example.test' -Subject 'Graph certificate' -Text 'fixture' `
                -RetryCount 0 -Suppress -ErrorAction SilentlyContinue -ErrorVariable graphFailure

            $job | Wait-Job -Timeout 10 | Out-Null
            $requestLine = $job | Receive-Job -ErrorAction Stop
            $requestLine | Should -Match '^CONNECT graph\.microsoft\.com:443 HTTP/'
            $graphFailure.FullyQualifiedErrorId | Should -Match '^GraphSendFailed,'
        } finally {
            [System.Net.Http.HttpClient]::DefaultProxy = $originalProxy
            $listener.Stop()
            if ($job) { Remove-Job -Job $job -Force }
        }
    }
}
