Describe 'Connect-EmailGraph cmdlet' {
    It 'Cmdlet derives from AsyncPSCmdlet' {
        $base = [Mailozaurr.PowerShell.CmdletConnectEmailGraph].BaseType
        $base.FullName | Should -Be 'Mailozaurr.PowerShell.AsyncPSCmdlet'
    }

    It 'exposes ClientSecretSecureString as a SecureString parameter' {
        $command = Get-Command Connect-EmailGraph

        $command.Parameters.ContainsKey('ClientSecretSecureString') | Should -BeTrue
        $command.Parameters['ClientSecretSecureString'].ParameterType | Should -Be ([securestring])
    }

    It 'exposes CertificatePasswordSecureString as a SecureString parameter' {
        $command = Get-Command Connect-EmailGraph

        $command.Parameters.ContainsKey('CertificatePasswordSecureString') | Should -BeTrue
        $command.Parameters['CertificatePasswordSecureString'].ParameterType | Should -Be ([securestring])
    }

    It 'exposes OnBehalfOfTokenSecureString as a SecureString parameter' {
        $command = Get-Command Connect-EmailGraph

        $command.Parameters.ContainsKey('OnBehalfOfTokenSecureString') | Should -BeTrue
        $command.Parameters['OnBehalfOfTokenSecureString'].ParameterType | Should -Be ([securestring])
    }

    It 'exposes ClientSecretSecretName for vault-based client secret resolution' {
        $command = Get-Command Connect-EmailGraph

        $command.Parameters.ContainsKey('ClientSecretSecretName') | Should -BeTrue
        $command.Parameters['ClientSecretSecretName'].ParameterType | Should -Be ([string])
    }

    It 'exposes CertificatePasswordSecretName for vault-based certificate password resolution' {
        $command = Get-Command Connect-EmailGraph

        $command.Parameters.ContainsKey('CertificatePasswordSecretName') | Should -BeTrue
        $command.Parameters['CertificatePasswordSecretName'].ParameterType | Should -Be ([string])
    }

    It 'exposes OnBehalfOfTokenSecretName for vault-based token resolution' {
        $command = Get-Command Connect-EmailGraph

        $command.Parameters.ContainsKey('OnBehalfOfTokenSecretName') | Should -BeTrue
        $command.Parameters['OnBehalfOfTokenSecretName'].ParameterType | Should -Be ([string])
    }

    It 'signs in with a managed identity without asking for a secret' {
        # An incomplete App Service environment is refused before any request, so nothing leaves the machine.
        $names = 'IDENTITY_ENDPOINT', 'IDENTITY_HEADER', 'IMDS_ENDPOINT', 'MSI_ENDPOINT'
        $before = @{}
        foreach ($name in $names) {
            $before[$name] = [Environment]::GetEnvironmentVariable($name)
            [Environment]::SetEnvironmentVariable($name, $null)
        }
        try {
            [Environment]::SetEnvironmentVariable('IDENTITY_ENDPOINT', 'http://127.0.0.1:1/token')
            $result = Connect-EmailGraph -ManagedIdentity -ClientId ([guid]::NewGuid()) -ErrorVariable failure -ErrorAction SilentlyContinue
        } catch {
            $failure = $_
        } finally {
            foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $before[$name]) }
        }

        $result | Should -BeNullOrEmpty
        "$failure" | Should -Match 'IDENTITY_HEADER'
    }
}
