$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$localSdk = Join-Path $root '.tools\dotnet\dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { (Get-Command dotnet).Source }
$project = Join-Path $PSScriptRoot 'KnockbackGuard.csproj'
$tests = Join-Path $root 'KnockbackGuard.Tests\KnockbackGuard.Tests.csproj'

& $dotnet build $project -c Release
if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed' }
& $dotnet run --project $tests -c Release
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }

$source = Join-Path $PSScriptRoot 'bin\Release\net10.0-windows'
$dist = Join-Path $root 'dist'
$plugin = Join-Path $dist 'KnockbackGuard'
$dll = Join-Path $source 'KnockbackGuard.dll'
$manifest = Get-Content -LiteralPath (Join-Path $source 'KnockbackGuard.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$assembly = [Reflection.AssemblyName]::GetAssemblyName($dll)
if ($assembly.Name -ne $manifest.InternalName -or $assembly.Version.ToString() -ne $manifest.AssemblyVersion) {
    throw 'Manifest and DLL do not match'
}
New-Item -ItemType Directory -Path $plugin -Force | Out-Null
$files = 'KnockbackGuard.dll', 'KnockbackGuard.json', 'KnockbackGuard.deps.json', 'README.md' | ForEach-Object {
    $folder = if ($_ -eq 'README.md') { $PSScriptRoot } else { $source }
    $target = Join-Path $plugin $_
    Copy-Item -LiteralPath (Join-Path $folder $_) -Destination $target -Force
    $target
}
$archive = Join-Path $dist 'KnockbackGuard.zip'
Compress-Archive -LiteralPath $files -DestinationPath $archive -Force
Write-Output "Plugin: $plugin\KnockbackGuard.dll"
Write-Output "Package: $archive"
