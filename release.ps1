param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$version = (Get-Content -LiteralPath (Join-Path $projectRoot 'VERSION') -Raw).Trim()
if ($SkipTests) { $appOutput = & (Join-Path $projectRoot 'build.ps1') } else { $appOutput = & (Join-Path $projectRoot 'build.ps1') -Test }
$appOutput | Write-Output
if ($SkipTests) { $installerOutput = & (Join-Path $projectRoot 'build-installer.ps1') -SkipTests } else { $installerOutput = & (Join-Path $projectRoot 'build-installer.ps1') }
$installerOutput | Write-Output
& (Join-Path $projectRoot 'package.ps1') -SkipBuild
& (Join-Path $projectRoot 'package-source.ps1')
$dist = Join-Path $projectRoot 'dist'
$artifactNames = @('LawmurfTweaks.exe', ('LawmurfTweaks-Setup-' + $version + '.exe'), ('LawmurfTweaks-v' + $version + '-booster-win-x64.zip'), ('LawmurfTweaks-v' + $version + '-github-source.zip'))
$artifacts = @()
$hashLines = @()
foreach ($name in $artifactNames) {
    $path = Join-Path $dist $name
    $file = Get-Item -LiteralPath $path
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    $signature = if ($file.Extension -eq '.exe') { (Get-AuthenticodeSignature -LiteralPath $path).Status.ToString() } else { 'NotApplicable' }
    $artifacts += [ordered]@{ Name = $name; Bytes = $file.Length; Sha256 = $hash; Signature = $signature }
    $hashLines += ($hash.ToLowerInvariant() + '  ' + $name)
}
$appValidation = 'Skipped'; $installerValidation = 'Skipped'
if (-not $SkipTests) {
    if (($appOutput -join "`n") -notmatch '(\d+) checks passed\.') { throw 'Application check count was not reported.' }
    $appValidation = 'Passed (' + $Matches[1] + ')'
    if (($installerOutput -join "`n") -notmatch '(\d+) installer checks passed\.') { throw 'Installer check count was not reported.' }
    $installerValidation = 'Passed (' + $Matches[1] + ')'
}
$manifest = [ordered]@{
    Product = 'LAWMURF Tweaks'
    Version = $version
    ReleaseDate = '2026-11-05'
    Status = 'Unsigned release candidate'
    Platform = 'Windows 10/11 x64; .NET Framework 4.8'
    AutomatedAppChecks = $appValidation
    InstallerStagingChecks = $installerValidation
    EmbeddedPayloadVerification = 'Passed'
    CleanMachineValidation = 'Pending'
    GamePerformanceBenchmarks = 'Not measured'
    BundledRecorder = 'Intel PresentMon 2.6.0 x64; official SHA-256 verified; MIT notice included'
    GitHubWorkflowExecution = 'Prepared locally; not executed'
    Artifacts = $artifacts
}
[System.IO.File]::WriteAllLines((Join-Path $dist 'SHA256SUMS.txt'), $hashLines, (New-Object System.Text.UTF8Encoding($false)))
[System.IO.File]::WriteAllText((Join-Path $dist 'release-manifest.json'), ($manifest | ConvertTo-Json -Depth 6), (New-Object System.Text.UTF8Encoding($false)))
& (Join-Path $projectRoot 'verify-release.ps1')
Write-Output ('Release artifacts prepared in ' + $dist)
Write-Output 'This candidate is unsigned. Complete the documented signing and clean-machine checks before public distribution.'
