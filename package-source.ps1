$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$sourceRoot = [IO.Path]::GetFullPath($PSScriptRoot)
$version = (Get-Content -LiteralPath (Join-Path $sourceRoot 'VERSION') -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid VERSION.' }
$files = @()
foreach ($name in @('VERSION','LICENSE','.gitignore','.gitattributes','README.md','FEATURES-2.0.0.md','RELEASE-NOTES.md','RELEASE-CHECKLIST.md','CONTRIBUTING.md','SECURITY.md','PUBLISHING.md','THIRD-PARTY-NOTICES.txt','prepare-dependencies.ps1','app.config','app.manifest','build.ps1','build-installer.ps1','package.ps1','package-source.ps1','verify-release.ps1','release.ps1')) {
    $files += Get-Item -LiteralPath (Join-Path $sourceRoot $name)
}
foreach ($directory in @('src','assets','.github')) { $files += Get-ChildItem -LiteralPath (Join-Path $sourceRoot $directory) -File -Recurse }
$files += Get-ChildItem -LiteralPath (Join-Path $sourceRoot 'tests') -Filter '*.cs' -File
$files += Get-ChildItem -LiteralPath (Join-Path $sourceRoot 'installer') -Filter '*.cs' -File
$files += Get-ChildItem -LiteralPath (Join-Path $sourceRoot 'installer\tests') -Filter '*.cs' -File
$dist = Join-Path $sourceRoot 'dist'
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$archivePath = Join-Path $dist ('LawmurfTweaks-v' + $version + '-github-source.zip')
if (Test-Path -LiteralPath $archivePath) { Remove-Item -LiteralPath $archivePath -Force }
$zip = [IO.Compression.ZipFile]::Open($archivePath, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in ($files | Sort-Object FullName -Unique)) {
        if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw ('Source archive refuses linked files: ' + $file.Name) }
        $relative = $file.FullName.Substring($sourceRoot.Length + 1).Replace('\', '/')
        if ($relative -match '(^|/)(Data|artifacts|ui-data|dist|release|\.git)(/|$)' -or $relative -match '\.(exe|log|pfx|key|p12)$') { throw ('Disallowed source archive entry: ' + $relative) }
        if ($file.Extension -ne '.ico') {
            $content = [IO.File]::ReadAllText($file.FullName)
            if ($content -match '(ghp_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{40,}|-----BEGIN (RSA |OPENSSH )?PRIVATE KEY-----)') { throw ('Credential-looking content found in ' + $relative) }
        }
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $relative, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $zip.Dispose() }
Write-Output ('GitHub source package: ' + $archivePath)
