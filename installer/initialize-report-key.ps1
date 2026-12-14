# Owner-only setup. Run with PowerShell 7 on the Windows account that will open reports.
# The application only embeds the public key. Never put a private key in the repository.
$ErrorActionPreference = 'Stop'
$keyName = 'VRCGT.BugReports.1'
$destination = Join-Path $PSScriptRoot '../src/Services/ReportRecipient.spki'
$provider = [System.Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
if ([System.Security.Cryptography.CngKey]::Exists($keyName, $provider)) {
    $key = [System.Security.Cryptography.CngKey]::Open($keyName, $provider)
} else {
    if (Test-Path -LiteralPath $destination) { throw 'This profile does not hold the existing recipient key. No changes made.' }
    $options = [System.Security.Cryptography.CngKeyCreationParameters]::new()
    $options.Provider = $provider
    $options.ExportPolicy = [System.Security.Cryptography.CngExportPolicies]::None
    $options.KeyUsage = [System.Security.Cryptography.CngKeyUsages]::Decryption
    $options.Parameters.Add([System.Security.Cryptography.CngProperty]::new('Length', [BitConverter]::GetBytes(3072), [System.Security.Cryptography.CngPropertyOptions]::None))
    $key = [System.Security.Cryptography.CngKey]::Create([System.Security.Cryptography.CngAlgorithm]::Rsa, $keyName, $options)
}
$rsa = [System.Security.Cryptography.RSACng]::new($key)
try {
    if ($rsa.KeySize -ne 3072 -or $key.IsMachineKey -or $key.ExportPolicy -ne 0) { throw 'Unexpected key policy.' }
    $public = $rsa.ExportSubjectPublicKeyInfo()
    if (Test-Path -LiteralPath $destination) {
        if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($destination)) -cne [Convert]::ToBase64String($public)) {
            throw 'Recipient mismatch. Existing public key preserved.'
        }
    } else {
        $stream = [IO.File]::Open($destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        try { $stream.Write($public) } finally { $stream.Dispose() }
    }
    $sample = [System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
    $padding = [System.Security.Cryptography.RSAEncryptionPadding]::OaepSHA256
    if (![System.Linq.Enumerable]::SequenceEqual[byte]($sample, $rsa.Decrypt($rsa.Encrypt($sample, $padding), $padding))) {
        throw 'Key round trip failed.'
    }
    'Verified owner public key SHA256 ' + [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($public))
}
finally {
    $rsa.Dispose()
    $key.Dispose()
}
