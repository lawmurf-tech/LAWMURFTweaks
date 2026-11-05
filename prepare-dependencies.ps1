$ErrorActionPreference = 'Stop'
$dependencyDir = Join-Path $PSScriptRoot 'third-party\presentmon'
New-Item -ItemType Directory -Path $dependencyDir -Force | Out-Null
$dependencies = @(
    @{ Name = 'PresentMon.exe'; Url = 'https://github.com/GameTechDev/PresentMon/releases/download/v2.6.0/PresentMon-2.6.0-x64.exe'; Hash = 'B2A706BC6AD475749E3B7E3409263AA1E6906D45BDCF993F6DBC0F660188F1AF' },
    @{ Name = 'PresentMon-LICENSE.txt'; Url = 'https://raw.githubusercontent.com/GameTechDev/PresentMon/v2.6.0/LICENSE.txt'; Hash = '4C949341B1893C8C6AD82F7FB4EEDF622CD1FD9C22A9AF8F19B2DAC19D1947B6' }
)
foreach ($dependency in $dependencies) {
    $path = Join-Path $dependencyDir $dependency.Name
    if (-not (Test-Path -LiteralPath $path)) {
        $download = $path + '.download'
        try {
            Invoke-WebRequest -Uri $dependency.Url -OutFile $download
            if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $dependency.Hash) { throw ('Dependency hash mismatch: ' + $dependency.Name) }
            Move-Item -LiteralPath $download -Destination $path
        } finally { if (Test-Path -LiteralPath $download) { Remove-Item -LiteralPath $download -Force } }
    }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $dependency.Hash) { throw ('Dependency hash mismatch: ' + $dependency.Name) }
}
Copy-Item -LiteralPath (Join-Path $dependencyDir 'PresentMon.exe') -Destination (Join-Path $PSScriptRoot 'dist\PresentMon.exe') -Force
Copy-Item -LiteralPath (Join-Path $dependencyDir 'PresentMon-LICENSE.txt') -Destination (Join-Path $PSScriptRoot 'dist\PresentMon-LICENSE.txt') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.txt') -Destination (Join-Path $PSScriptRoot 'dist\THIRD-PARTY-NOTICES.txt') -Force
