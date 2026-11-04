param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
if (-not $SkipBuild) { & (Join-Path $PSScriptRoot 'build.ps1') -Test }
$dist = Join-Path $PSScriptRoot 'dist'
$files = @('LawmurfTweaks.exe', 'LawmurfTweaks.exe.config', 'README.md') | ForEach-Object { Join-Path $dist $_ }
foreach ($file in $files) { if (-not (Test-Path -LiteralPath $file)) { throw ('Missing build output: ' + $file) } }
$zipPath = Join-Path $dist 'LawmurfTweaks-v1.8.0-booster-win-x64.zip'
Compress-Archive -LiteralPath $files -DestinationPath $zipPath -Force
Write-Output ('Portable package: ' + $zipPath)
