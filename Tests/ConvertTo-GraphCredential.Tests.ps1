Describe 'ConvertTo-GraphCredential cmdlet' {
    It 'accepts ClientSecretSecureString and returns a PSCredential' {
        $secret = ConvertTo-SecureString 'graph-secret' -AsPlainText -Force

        $credential = ConvertTo-GraphCredential -ClientId 'client' -ClientSecretSecureString $secret -DirectoryId 'tenant'

        $credential | Should -BeOfType ([pscredential])
        $credential.UserName | Should -Be 'client@tenant'
        $credential.GetNetworkCredential().Password | Should -Be 'graph-secret'
    }

    It 'accepts ClientSecretEncrypted produced by ConvertFrom-SecureString' {
        $secret = ConvertTo-SecureString 'graph-secret' -AsPlainText -Force | ConvertFrom-SecureString

        $credential = ConvertTo-GraphCredential -ClientId 'client' -ClientSecretEncrypted $secret -DirectoryId 'tenant'

        $credential | Should -BeOfType ([pscredential])
        $credential.UserName | Should -Be 'client@tenant'
        $credential.GetNetworkCredential().Password | Should -Be 'graph-secret'
    }

    It 'rejects plain text passed to ClientSecretEncrypted' {
        { ConvertTo-GraphCredential -ClientId 'client' -ClientSecretEncrypted 'graph-secret' -DirectoryId 'tenant' -ErrorAction Stop } |
            Should -Throw
    }

    It 'accepts SecretName and resolves the client secret via Get-Secret' {
        function Get-Secret {
            param(
                [string] $Name,
                [string] $Vault
            )

            $script:LastVaultName = $Vault
            if ($Name -ne 'graph-client-secret') {
                throw "Unexpected secret name: $Name"
            }

            ConvertTo-SecureString 'graph-secret-from-vault' -AsPlainText -Force
        }

        try {
            $credential = ConvertTo-GraphCredential -ClientId 'client' -DirectoryId 'tenant' -SecretName 'graph-client-secret' -VaultName 'LocalVault'

            $credential.GetNetworkCredential().Password | Should -Be 'graph-secret-from-vault'
            $script:LastVaultName | Should -Be 'LocalVault'
        } finally {
            Remove-Item Function:\Get-Secret -ErrorAction SilentlyContinue
            Remove-Variable LastVaultName -Scope Script -ErrorAction SilentlyContinue
        }
    }

    It 'creates a managed identity credential that needs no secret' {
        (ConvertTo-GraphCredential -ManagedIdentity).UserName | Should -Be 'system-assigned@managed-identity'

        $id = [guid]::NewGuid().ToString()
        (ConvertTo-GraphCredential -ManagedIdentity -ClientId $id).UserName | Should -Be "$id@managed-identity"
    }
}
