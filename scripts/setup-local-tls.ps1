# Local development certificate provisioner. No administrator rights required.
param([switch]$Rotate, [string]$ServerName = 'localhost')
$ErrorActionPreference = 'Stop'

function Get-Sha256Pin($Certificate) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        return [BitConverter]::ToString($sha.ComputeHash($Certificate.RawData)).Replace('-', '')
    } finally {
        $sha.Dispose()
    }
}

$folder = Join-Path $env:LOCALAPPDATA 'WifiHeatMap\tls'
$pinFile = Join-Path $folder 'server-pin.txt'
if ((Test-Path $pinFile) -and -not $Rotate) {
    $existingPin = (Get-Content -Raw $pinFile).Trim()
    $existing = Get-ChildItem Cert:\CurrentUser\My | Where-Object {
        $_.HasPrivateKey -and $_.NotBefore -le (Get-Date) -and
        $_.NotAfter -gt (Get-Date) -and (Get-Sha256Pin $_) -eq $existingPin
    } | Select-Object -First 1
    if ($existing) {
        Write-Host 'TLS already configured. Use -Rotate with -ServerName to change the certificate name.'
        exit 0
    }
    throw 'Existing TLS pin has no valid matching private certificate. Use -Rotate to intentionally replace it.'
}

$cert = New-SelfSignedCertificate -Type SSLServerAuthentication `
    -DnsName $ServerName -CertStoreLocation 'Cert:\CurrentUser\My' `
    -FriendlyName 'WifiHeatMap TLS' -KeyAlgorithm RSA -KeyLength 3072 `
    -HashAlgorithm SHA256 -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddYears(2)

New-Item -Path $folder -ItemType Directory -Force | Out-Null
Set-Content -Path $pinFile -Value (Get-Sha256Pin $cert) -Encoding ASCII
Write-Host 'TLS setup completed successfully.'
Write-Host "Trusted public fingerprint saved to $pinFile"
Write-Host 'The private key stays in your personal Windows certificate store.'
