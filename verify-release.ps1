$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$projectRoot = $PSScriptRoot
$dist = Join-Path $projectRoot 'dist'
$version = (Get-Content -LiteralPath (Join-Path $projectRoot 'VERSION') -Raw).Trim()
if ((Get-FileHash -LiteralPath (Join-Path $dist 'PresentMon.exe') -Algorithm SHA256).Hash -ne 'B2A706BC6AD475749E3B7E3409263AA1E6906D45BDCF993F6DBC0F660188F1AF') { throw 'Bundled recorder does not match the official pinned release.' }
$manifest = Get-Content -LiteralPath (Join-Path $dist 'release-manifest.json') -Raw | ConvertFrom-Json
if ($manifest.Version -ne $version) { throw 'Release manifest version does not match VERSION.' }
foreach ($item in $manifest.Artifacts) {
    if ($item.Name -notmatch '^LawmurfTweaks[^/\\]*\.(exe|zip)$') { throw 'Invalid artifact name.' }
    $path = Join-Path $dist $item.Name
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $item.Sha256) { throw ('Artifact hash mismatch: ' + $item.Name) }
    if ($item.Name.EndsWith('.exe') -and (Get-Item -LiteralPath $path).VersionInfo.FileVersion -ne ($version + '.0')) { throw 'Executable version mismatch.' }
}
$portable = [IO.Compression.ZipFile]::OpenRead((Join-Path $dist ('LawmurfTweaks-v' + $version + '-booster-win-x64.zip')))
try {
    $names = @('LawmurfTweaks.exe','LawmurfTweaks.exe.config','README.md','FEATURES-2.0.0.md','PresentMon.exe','PresentMon-LICENSE.txt','THIRD-PARTY-NOTICES.txt','LICENSE')
    if ($portable.Entries.Count -ne $names.Count) { throw 'Portable ZIP must contain exactly the application, licence and included recording dependencies.' }
    foreach ($entry in $portable.Entries) {
        if ($names -notcontains $entry.FullName) { throw 'Unexpected portable ZIP entry.' }
        $stream = $entry.Open(); $sha = [Security.Cryptography.SHA256]::Create()
        try { $hash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') } finally { $stream.Dispose(); $sha.Dispose() }
        if ($hash -ne (Get-FileHash -LiteralPath (Join-Path $dist $entry.FullName) -Algorithm SHA256).Hash) { throw 'Portable ZIP differs from the tested build.' }
    }
} finally { $portable.Dispose() }
$source = [IO.Compression.ZipFile]::OpenRead((Join-Path $dist ('LawmurfTweaks-v' + $version + '-github-source.zip')))
try {
    $entryNames = @($source.Entries | ForEach-Object { $_.FullName })
    foreach ($required in @('src/GamingPowerCatalog.cs','src/GamingProcessPolicies.cs','src/PerformanceScope.cs','tests/GamingPowerChecks.cs','tests/GamingProcessChecks.cs','tests/PerformanceScopeChecks.cs')) {
        if ($entryNames -notcontains $required) { throw ('Gaming performance source archive is missing ' + $required) }
    }
    foreach ($required in @('FEATURES-2.0.0.md','src/WindowsSettingsCatalog.cs','src/WindowsSettingsTweaks.cs','src/AppModes.cs','src/TweakTabs.cs','tests/Version200Checks.cs','tests/TweakTabChecks.cs','tests/RamPopupChecks.cs')) {
        if ($entryNames -notcontains $required) { throw ('2.0 source archive is missing ' + $required) }
    }
    foreach ($required in @('VERSION','LICENSE','prepare-dependencies.ps1','THIRD-PARTY-NOTICES.txt','src/BoostModes.cs','src/BackgroundProcesses.cs','src/BackgroundResourceTweaks.cs','src/AutomaticPolicy.cs','src/AppPolicies.cs','src/RamOptimization.cs','src/PerformanceSessions.cs','src/PresentMonCapture.cs','src/ResourceRecording.cs','src/BundledRecorder.cs','src/ElevatedFrameRecorder.cs','src/AppPerformance.cs','src/OnScreenNotifications.cs','tests/ModeChecks.cs','tests/BackgroundResourceChecks.cs','tests/Quality195Checks.cs','tests/Recording195Checks.cs','tests/RamChecks.cs','tests/RecordingChecks.cs','tests/PerformanceChecks.cs','tests/PerformanceUiChecks.cs','.github/workflows/windows-ci.yml','.github/workflows/draft-release.yml','PUBLISHING.md')) {
        if ($entryNames -notcontains $required) { throw ('Source archive is missing ' + $required) }
    }
    foreach ($name in $entryNames) {
        if ($name.Contains('\') -or $name -match '(^|/)(\.\.|Data|artifacts|ui-data|dist|release|\.git)(/|$)' -or $name -match '\.(exe|log|pfx|key|p12)$') { throw ('Unsafe or private source archive entry: ' + $name) }
    }
    if (($entryNames | Sort-Object -Unique).Count -ne $entryNames.Count) { throw 'Source archive contains duplicate entries.' }
} finally { $source.Dispose() }
$probe = Join-Path $projectRoot ('installer\artifacts\release-probe-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $probe -Force | Out-Null
$setup = Join-Path $probe 'LawmurfTweaks-Setup.exe'
Copy-Item -LiteralPath (Join-Path $dist ('LawmurfTweaks-Setup-' + $version + '.exe')) -Destination $setup
$extracted = Join-Path $probe 'payload'
$process = Start-Process -FilePath $setup -ArgumentList ('--extract-payload "' + $extracted + '"') -WindowStyle Hidden -Wait -PassThru
if ($process.ExitCode -ne 0) { throw 'Standalone installer payload verification failed.' }
foreach ($name in @('LawmurfTweaks.exe','LawmurfTweaks.exe.config','README.md','FEATURES-2.0.0.md','PresentMon.exe','PresentMon-LICENSE.txt','THIRD-PARTY-NOTICES.txt','LICENSE')) {
    if ((Get-FileHash -LiteralPath (Join-Path $dist $name) -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath (Join-Path $extracted $name) -Algorithm SHA256).Hash) { throw ('Installer payload differs from the tested build: ' + $name) }
}
Write-Output 'Verified final hashes, versions, portable ZIP, private-data exclusions and standalone installer payload. No host installation changes performed.'
