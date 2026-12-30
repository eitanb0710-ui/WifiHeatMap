param(
    [Parameter(Mandatory=$true)][string]$ModelPath,
    [string]$ExpectedSha256,
    [string]$Source = 'Unknown - not yet verified',
    [string]$License = 'Unknown - not yet verified',
    [string]$ExportVersion = 'Unknown - not yet verified'
)
$ErrorActionPreference = 'Stop'
$model = Get-Item -LiteralPath $ModelPath
if ($model.PSIsContainer -or $model.Extension -ne '.onnx' -or $model.Length -eq 0) {
    throw 'Choose a nonempty standalone ONNX file.'
}
$hash = (Get-FileHash -LiteralPath $model.FullName -Algorithm SHA256).Hash
if ($ExpectedSha256 -and $hash -ne $ExpectedSha256) { throw 'Model hash does not match the expected value.' }
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dest = Join-Path $root 'WifiHeatMap1\Models\floorplan_ai.onnx'
$manifest = Join-Path (Split-Path -Parent $dest) 'floorplan_ai.provenance.local.json'
if ((Test-Path -LiteralPath $dest) -and
    (Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -ne $hash) {
    throw 'A different model is already installed. Back it up before replacing it.'
}

# Stage next to the destination so external-data dependencies cannot silently
# pass the check from a different source folder. Only standalone models supported.
$stageDir = Join-Path (Split-Path -Parent $dest) ('.model-check-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stageDir | Out-Null
try {
    $staged = Join-Path $stageDir 'floorplan_ai.onnx'
    Copy-Item -LiteralPath $model.FullName -Destination $staged
    if ((Get-FileHash -LiteralPath $staged -Algorithm SHA256).Hash -ne $hash) {
        throw 'The copied model did not match the source hash.'
    }
    Write-Host 'Checking ONNX input/output and running inference...'
    & dotnet run --project (Join-Path $root 'tools/ModelCheck/ModelCheck.csproj') --configuration Release -- $staged
    if ($LASTEXITCODE -ne 0) { throw 'Model compatibility check failed; no model was replaced.' }
    if (-not (Test-Path -LiteralPath $dest)) {
        Move-Item -LiteralPath $staged -Destination $dest
    }
    # Keep a prior verified provenance record for the same hash unless this
    # invocation explicitly supplies replacements.
    $old = $null
    if (Test-Path -LiteralPath $manifest) {
        try { $old = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json } catch { $old = $null }
    }
    if ($old -and $old.sha256 -eq $hash) {
        if (-not $PSBoundParameters.ContainsKey('Source') -and $old.source) { $Source = $old.source }
        if (-not $PSBoundParameters.ContainsKey('License') -and $old.license) { $License = $old.license }
        if (-not $PSBoundParameters.ContainsKey('ExportVersion') -and $old.exportVersion) { $ExportVersion = $old.exportVersion }
    }
    [ordered]@{
        sha256 = $hash
        byteLength = $model.Length
        source = $Source
        license = $License
        exportVersion = $ExportVersion
        compatibilityCheckedUtc = [DateTime]::UtcNow.ToString('o')
        compatibility = 'Passed shape/type and finite inference check'
        semanticAccuracy = 'Not verified'
    } | ConvertTo-Json | Set-Content -LiteralPath $manifest -Encoding UTF8
    Write-Host "Installed and checked local model. SHA256: $hash"
    Write-Host 'Rebuild the client and follow docs/model-verification.md for semantic accuracy tests.'
} finally {
    Remove-Item -LiteralPath $stageDir -Recurse -Force
}
