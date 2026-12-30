param([string]$OutputPath = "$env:USERPROFILE\Documents\WifiHeatMap-Code-Appendix.md")
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add('# WiFi Heat Map — Source code appendix')
$lines.Add('')
$lines.Add('Generated from the current checkout; includes source code, XAML and setup/test scripts only.')
foreach ($folder in @('Shared','WifiHeatMapServer','WifiHeatMap1','scripts','tests','tools')) {
    $lines.Add("## $folder")
    $files = Get-ChildItem (Join-Path $root $folder) -Recurse -File |
        Where-Object { $_.Extension -in @('.cs','.xaml','.ps1','.csproj') -and $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
        Sort-Object FullName
    foreach ($file in $files) {
        $rel = $file.FullName.Substring($root.Length + 1)
        $lines.Add("### $rel")
        $lines.Add('~~~~' + $file.Extension.TrimStart('.'))
        $lines.Add((Get-Content -LiteralPath $file.FullName -Raw))
        $lines.Add('~~~~')
        $lines.Add('')
    }
}
$lines | Set-Content -LiteralPath $OutputPath -Encoding UTF8
Write-Host "Saved $OutputPath"
