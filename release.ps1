param([switch]$SkipTests, [switch]$RefreshSourceOnly)
$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$version = (Get-Content -LiteralPath (Join-Path $projectRoot 'VERSION') -Raw).Trim()
# -RefreshSourceOnly keeps the built app, installer and portable ZIP (and their hashes) and
# rebuilds only the source ZIP, hash list and manifest, after the notes get those hashes.
if (-not $RefreshSourceOnly) {
    if ($SkipTests) { $appOutput = & (Join-Path $projectRoot 'build.ps1') } else { $appOutput = & (Join-Path $projectRoot 'build.ps1') -Test }
    $appOutput | Write-Output
    if ($SkipTests) { $installerOutput = & (Join-Path $projectRoot 'build-installer.ps1') -SkipTests } else { $installerOutput = & (Join-Path $projectRoot 'build-installer.ps1') }
    $installerOutput | Write-Output
    & (Join-Path $projectRoot 'package.ps1') -SkipBuild
}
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
if ($RefreshSourceOnly) {
    # The app and installer weren't rebuilt, so keep the check results recorded with them.
    $previous = Get-Content -LiteralPath (Join-Path $dist 'release-manifest.json') -Raw | ConvertFrom-Json
    $appValidation = $previous.AutomatedAppChecks; $installerValidation = $previous.InstallerStagingChecks
}
elseif (-not $SkipTests) {
    if (($appOutput -join "`n") -notmatch '(\d+) checks passed\.') { throw 'Application check count was not reported.' }
    $appValidation = 'Passed (' + $Matches[1] + ')'
    if (($installerOutput -join "`n") -notmatch '(\d+) installer checks passed\.') { throw 'Installer check count was not reported.' }
    $installerValidation = 'Passed (' + $Matches[1] + ')'
}
$manifest = [ordered]@{
    Product = 'LAWMURF Tweaks'
    Version = $version
    ReleaseDate = '2026-12-10'
    Status = 'Unsigned release (2.2.0)'
    Platform = 'Windows 10/11 x64; .NET Framework 4.8'
    AutomatedAppChecks = $appValidation
    InstallerStagingChecks = $installerValidation
    EmbeddedPayloadVerification = 'Passed'
    CleanMachineValidation = 'Pending'
    LiveValidation = '2.2.0 RC1 on one Windows 11 PC (2026-12-09): upgrade from 2.1.1, Administrator reminder and relaunch, Performance and Ultimate game boosts with and without Administrator (WSearch and BITS stopped and restarted), helper restore after the app was killed, and setup closing an elevated app passed. RC1 (2026-12-10): declined UAC, DoSvc stop and restart, Windows Update left running while servicing, uninstall and reinstall, and a 3DMark Time Spy comparison (no meaningful difference) passed. Not tested live: two-GPU preference, idle wuauserv stop, 2.1.1 benchmark comparison, recording-error fix. 2.1.1 on one Windows 11 PC (2026-12-09): update install, manual boost and restore without a game, and single close log passed; game restore not yet tested live. 2.1.0 build 2h (app SHA-256 BD35C532...DAA6D0) on one Windows 11 PC: upgrade, uninstall, automatic restore and FPS recording passed. See RELEASE-CHECKLIST.md.'
    GamePerformanceBenchmarks = '2.2.0 RC1, 3DMark Time Spy on one PC, one run per mode, standard access: Off 15515, Ultimate 15585 (+0.5%), Performance 15673 (+1.0%); no meaningful difference. 2.1.x: FFXIV Dawntrail benchmark, no meaningful difference in any mode (within +/-2%).'
    BundledRecorder = 'Intel PresentMon 2.6.0 x64; official SHA-256 verified; MIT notice included'
    GitHubWorkflowExecution = 'Prepared locally; not executed'
    Artifacts = $artifacts
}
[System.IO.File]::WriteAllLines((Join-Path $dist 'SHA256SUMS.txt'), $hashLines, (New-Object System.Text.UTF8Encoding($false)))
[System.IO.File]::WriteAllText((Join-Path $dist 'release-manifest.json'), ($manifest | ConvertTo-Json -Depth 6), (New-Object System.Text.UTF8Encoding($false)))
& (Join-Path $projectRoot 'verify-release.ps1')
Write-Output ('Release artifacts prepared in ' + $dist)
Write-Output 'This candidate is unsigned. Complete the documented signing and clean-machine checks before public distribution.'
