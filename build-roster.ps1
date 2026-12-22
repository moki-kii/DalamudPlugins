$ErrorActionPreference = 'Stop'
$localSdk = Join-Path $PSScriptRoot '.tools\dotnet\dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { (Get-Command dotnet).Source }
$project = Join-Path $PSScriptRoot 'EventRoster\EventRoster.csproj'
$tests = Join-Path $PSScriptRoot 'EventRoster.Tests\EventRoster.Tests.csproj'

& $dotnet build $project -c Release
if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed' }
& $dotnet run --project $tests -c Release
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }

$source = Join-Path $PSScriptRoot 'EventRoster\bin\Release\net10.0-windows'
$dist = Join-Path $PSScriptRoot 'dist'
$plugin = Join-Path $dist 'EventRoster'
New-Item -ItemType Directory -Path $plugin -Force | Out-Null
foreach ($file in 'EventRoster.dll', 'EventRoster.json') {
    Copy-Item -LiteralPath (Join-Path $source $file) -Destination $plugin -Force
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'EventRoster\README.md') -Destination $plugin -Force
$files = @('EventRoster.dll', 'EventRoster.json', 'README.md') | ForEach-Object { Join-Path $plugin $_ }
Compress-Archive -LiteralPath $files -DestinationPath (Join-Path $dist 'EventRoster.zip') -Force
Write-Output "Plugin: $plugin\EventRoster.dll"

