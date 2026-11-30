Describe 'Graph upload session parsing' {
    It 'Deserializes uploadUrl correctly through the module parser' {
        $json = '{"uploadUrl":"https://example.com/upload"}'
        $flags = [System.Reflection.BindingFlags]'NonPublic, Static'
        $parser = [Mailozaurr.Graph].GetMethod('ParseUploadSessionResult', $flags)
        $parser.Invoke($null, @($json)) | Should -Be 'https://example.com/upload'
    }
}
