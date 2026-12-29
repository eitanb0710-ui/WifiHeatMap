param([Parameter(Mandatory=$true)][string]$ModelPath,[string]$ExpectedSha256)
$ErrorActionPreference = 'Stop'
$source = Get-Item -LiteralPath $ModelPath
if ($source.Extension -ne '.onnx' -or $source.Length -eq 0) { throw 'Choose a nonempty compatible ONNX file.' }
$hash = (Get-FileHash -LiteralPath $source.FullName -Algorithm SHA256).Hash
if ($ExpectedSha256 -and $hash -ne $ExpectedSha256) { throw 'Model hash does not match the expected value.' }
$dest = Join-Path $PSScriptRoot '..\WifiHeatMap1\Models\floorplan_ai.onnx'
$dest = [IO.Path]::GetFullPath($dest)
if (Test-Path $dest) {
    if ((Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -eq $hash) {
        Write-Host "Compatible file already installed; SHA256: $hash"
        exit 0
    }
    throw 'A different model is already installed. Back it up before replacing it.'
}
Copy-Item -LiteralPath $source.FullName -Destination $dest
Write-Host "Installed local model. SHA256: $hash"
Write-Host 'Rebuild the client and test indoor detection. Model files are ignored by Git.'
