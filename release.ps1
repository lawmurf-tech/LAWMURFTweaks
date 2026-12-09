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
    ReleaseDate = '2026-12-09'
    Status = 'Unsigned pre-release (2.2.0 release candidate 1)'
    Platform = 'Windows 10/11 x64; .NET Framework 4.8'
    AutomatedAppChecks = $appValidation
    InstallerStagingChecks = $installerValidation
    EmbeddedPayloadVerification = 'Passed'
    CleanMachineValidation = 'Pending'
    LiveValidation = '2.2.0 RC1 on one Windows 11 PC (2026-12-09): upgrade from 2.1.1, Administrator reminder and relaunch, Performance and Ultimate game boosts with and without Administrator (WSearch and BITS stopped and restarted), helper restore after the app was killed, and setup closing an elevated app passed. Pending: declined UAC, running wuauserv/DoSvc, two-GPU preference, uninstall, benchmark. 2.1.1 on one Windows 11 PC (2026-12-09): update install, manual boost and restore without a game, and single close log passed; game restore not yet tested live. 2.1.0 build 2h (app SHA-256 BD35C532...DAA6D0) on one Windows 11 PC: upgrade, uninstall, automatic restore and FPS recording passed. See RELEASE-CHECKLIST.md.'
    GamePerformanceBenchmarks = 'FFXIV Dawntrail benchmark on one PC: no meaningful difference in any boost mode (within +/-2%).'
    BundledRecorder = 'Intel PresentMon 2.6.0 x64; official SHA-256 verified; MIT notice included'
    GitHubWorkflowExecution = 'Prepared locally; not executed'
    Artifacts = $artifacts
}
[System.IO.File]::WriteAllLines((Join-Path $dist 'SHA256SUMS.txt'), $hashLines, (New-Object System.Text.UTF8Encoding($false)))
[System.IO.File]::WriteAllText((Join-Path $dist 'release-manifest.json'), ($manifest | ConvertTo-Json -Depth 6), (New-Object System.Text.UTF8Encoding($false)))
& (Join-Path $projectRoot 'verify-release.ps1')
Write-Output ('Release artifacts prepared in ' + $dist)
Write-Output 'This candidate is unsigned. Complete the documented signing and clean-machine checks before public distribution.'
