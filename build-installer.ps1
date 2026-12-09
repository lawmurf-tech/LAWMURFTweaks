param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$dist = Join-Path $projectRoot 'dist'
$artifacts = Join-Path $projectRoot 'installer\artifacts'
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
$version = (Get-Content -LiteralPath (Join-Path $projectRoot 'VERSION') -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid VERSION.' }
$names = @('LawmurfTweaks.exe', 'LawmurfTweaks.exe.config', 'README.md', 'FEATURES-2.0.0.md', 'PresentMon.exe', 'PresentMon-LICENSE.txt', 'THIRD-PARTY-NOTICES.txt', 'LICENSE')
$files = @($names | ForEach-Object { Join-Path $dist $_ })
foreach ($file in $files) { if (-not (Test-Path -LiteralPath $file)) { throw ('Build the application before the installer. Missing: ' + $file) } }
$appVersion = (Get-Item -LiteralPath $files[0]).VersionInfo.FileVersion
if ($appVersion -ne ($version + '.0')) { throw ('Installer ' + $version + ' requires matching application version; found ' + $appVersion) }
$manifest = [ordered]@{ ProductId = 'LawmurfTweaks.PerUser'; Version = $version; Files = @() }
foreach ($file in $files) {
    $item = Get-Item -LiteralPath $file
    $manifest.Files += [ordered]@{ Name = $item.Name; Length = $item.Length; Sha256 = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash }
}
$manifestPath = Join-Path $artifacts 'PayloadManifest.json'
[System.IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 6), (New-Object System.Text.UTF8Encoding($false)))
$payloadPath = Join-Path $artifacts 'Payload.zip'
Compress-Archive -LiteralPath $files -DestinationPath $payloadPath -Force
$references = @('System.dll','System.Core.dll','System.Web.Extensions.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll','System.Xaml.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')
$common = @('/nologo', '/optimize+', '/platform:x64', '/utf8output')
foreach ($reference in $references) { $common += '/reference:' + (Join-Path $framework $reference) }
$output = Join-Path $dist ('LawmurfTweaks-Setup-' + $version + '.exe')
$arguments = $common + @('/target:winexe', ('/out:' + $output), ('/win32manifest:' + (Join-Path $projectRoot 'app.manifest')), ('/resource:' + $payloadPath + ',Payload.zip'), ('/resource:' + $manifestPath + ',PayloadManifest.json'))
$icon = Join-Path $projectRoot 'assets\Lawmurf.ico'
if (Test-Path -LiteralPath $icon) { $arguments += '/win32icon:' + $icon; $arguments += '/resource:' + $icon + ',Lawmurf.ico' }
$sources = @('InstallerCore.cs', 'WindowsIntegration.cs', 'SetupProgram.cs') | ForEach-Object { Join-Path $projectRoot ('installer\' + $_) }
& $compiler @arguments @sources
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
Copy-Item -LiteralPath (Join-Path $projectRoot 'app.config') -Destination ($output + '.config') -Force
if (-not $SkipTests) {
    $testOutput = Join-Path $artifacts 'InstallerTests.exe'
    $testArguments = $common + @('/target:exe', '/main:InstallerTests', ('/out:' + $testOutput))
    $testSources = $sources + @(Join-Path $projectRoot 'installer\tests\InstallerTests.cs')
    & $compiler @testArguments @testSources
    if ($LASTEXITCODE -ne 0) { throw 'Installer test compilation failed.' }
    # Keep staging paths short enough for the installer's .NET Framework file APIs.
    & $testOutput $dist
    if ($LASTEXITCODE -ne 0) { throw 'Installer tests failed.' }
}
$verifyReport = Join-Path $artifacts 'bundle-verification.txt'
$verifyArguments = '--verify --report "' + $verifyReport + '"'
$verification = Start-Process -FilePath $output -ArgumentList $verifyArguments -Wait -PassThru -WindowStyle Hidden
if ($verification.ExitCode -ne 0) { throw ('Installer payload verification failed. See ' + $verifyReport) }
Write-Output ('Built and verified installer: ' + $output)
Get-Content -LiteralPath $verifyReport
