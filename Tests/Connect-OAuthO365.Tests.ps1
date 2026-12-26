Describe 'Connect-OAuthO365 cmdlet' {
    It 'Cmdlet derives from AsyncPSCmdlet' {
        $base = [Mailozaurr.PowerShell.CmdletConnectOAuthO365].BaseType
        $base.FullName | Should -Be 'Mailozaurr.PowerShell.AsyncPSCmdlet'
    }

    It 'resolves a relative certificate path from the current location and reports a file it cannot read' {
        Push-Location $TestDrive
        try {
            Set-Content -Path 'app.pfx' -Value 'not a certificate'
            $result = Connect-OAuthO365 -Login 'alerts@contoso.com' -ClientID ([guid]::NewGuid()) -TenantID ([guid]::NewGuid()) -CertificatePath 'app.pfx' -ErrorVariable failure -ErrorAction SilentlyContinue
        } finally {
            Pop-Location
        }

        $result | Should -BeNullOrEmpty
        "$failure" | Should -Match 'app sign-in failed.*certificate file that can be read'
    }
}
