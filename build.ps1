param([switch]$Test)
$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework compiler was not found. Install .NET Framework 4.8.' }
$output = Join-Path $projectRoot 'dist'
& (Join-Path $projectRoot 'assets\build-icon.ps1')
New-Item -ItemType Directory -Force -Path $output | Out-Null
& (Join-Path $projectRoot 'prepare-dependencies.ps1')
Copy-Item -LiteralPath (Join-Path $projectRoot 'app.config') -Destination (Join-Path $output 'LawmurfTweaks.exe.config') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md') -Destination (Join-Path $output 'README.md') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'FEATURES-2.0.0.md') -Destination (Join-Path $output 'FEATURES-2.0.0.md') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'LICENSE') -Destination (Join-Path $output 'LICENSE') -Force
$references = @('System.dll','System.Core.dll','System.Web.Extensions.dll','System.Xaml.dll','WPF\UIAutomationProvider.dll','WPF\UIAutomationTypes.dll','System.Management.dll','System.ServiceProcess.dll','System.Windows.Forms.dll','System.Drawing.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')
$arguments = @('/nologo','/optimize+','/target:winexe','/platform:x64','/utf8output',('/out:' + (Join-Path $output 'LawmurfTweaks.exe')),('/win32manifest:' + (Join-Path $projectRoot 'app.manifest')),('/win32icon:' + (Join-Path $projectRoot 'assets\Lawmurf.ico')),('/resource:' + (Join-Path $projectRoot 'assets\Lawmurf.ico') + ',Lawmurf.ico'),('/resource:' + (Join-Path $projectRoot 'src\Shell.xaml') + ',Shell.xaml'))
foreach ($reference in $references) { $arguments += '/reference:' + (Join-Path $framework $reference) }
$sources = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src') -Filter '*.cs' | ForEach-Object { $_.FullName })
& $compiler @arguments @sources
if ($LASTEXITCODE -ne 0) { throw 'Application compilation failed.' }
Write-Output ('Built ' + (Join-Path $output 'LawmurfTweaks.exe'))
if ($Test) {
    $testOutput = Join-Path $projectRoot 'tests\LawmurfTweaks.Tests.exe'
    $testArguments = @('/nologo','/optimize+','/target:exe','/platform:x64',('/out:' + $testOutput))
    foreach ($reference in $references) { $testArguments += '/reference:' + (Join-Path $framework $reference) }
    $core = @('Models.cs','RecoverySummary.cs','BoostRecovery.cs','Storage.cs','SystemServices.cs','BoostService.cs','ServiceTargets.cs','GpuPreferences.cs','WindowsTweaks.cs','WindowsSettingsCatalog.cs','WindowsSettingsTweaks.cs','InputTweakRules.cs','GameProcessTweaks.cs','GamingProcessPolicies.cs','GamingPowerCatalog.cs','PerformanceScope.cs','BackgroundProcesses.cs','BackgroundResourceTweaks.cs','BoostModes.cs','AutomaticPolicy.cs','GameLibrary.cs','TweakCatalog.cs','WindowsKeyFilter.cs','GameProfiles.cs','GameDetector.cs','GameProfileSession.cs','RamOptimization.cs','PerformanceSessions.cs','PresentMonCapture.cs','ResourceRecording.cs','BundledRecorder.cs','ElevatedFrameRecorder.cs','AppRuntime.cs') | ForEach-Object { Join-Path $projectRoot ('src\' + $_) }
    $testSources = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'tests') -Filter '*.cs' | ForEach-Object { $_.FullName })
    & $compiler @testArguments @core @testSources
    if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
    & $testOutput
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}
