param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
if (-not $SkipBuild) { & (Join-Path $PSScriptRoot 'build.ps1') -Test }
$dist = Join-Path $PSScriptRoot 'dist'
$files = @('LawmurfTweaks.exe', 'LawmurfTweaks.exe.config', 'README.md', 'FEATURES-2.0.0.md', 'PresentMon.exe', 'PresentMon-LICENSE.txt', 'THIRD-PARTY-NOTICES.txt', 'LICENSE') | ForEach-Object { Join-Path $dist $_ }
foreach ($file in $files) { if (-not (Test-Path -LiteralPath $file)) { throw ('Missing build output: ' + $file) } }
$version = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'VERSION') -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid VERSION.' }
$zipPath = Join-Path $dist ('LawmurfTweaks-v' + $version + '-booster-win-x64.zip')
Compress-Archive -LiteralPath $files -DestinationPath $zipPath -Force
Write-Output ('Portable package: ' + $zipPath)
