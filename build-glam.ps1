param([switch]$Versioned)
$ErrorActionPreference = 'Stop'
$localSdk = Join-Path $PSScriptRoot '.tools\dotnet\dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { (Get-Command dotnet).Source }
$project = Join-Path $PSScriptRoot 'GlamAtlas\GlamAtlas.csproj'
$tests = Join-Path $PSScriptRoot 'GlamAtlas.Tests\GlamAtlas.Tests.csproj'

& $dotnet build $project -c Release
if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed' }
& $dotnet run --project $tests -c Release
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }

$source = Join-Path $PSScriptRoot 'GlamAtlas\bin\Release\net10.0-windows'
$dist = Join-Path $PSScriptRoot 'dist'
$name = if ($Versioned) { 'GlamAtlas-' + (Get-Content (Join-Path $PSScriptRoot 'GlamAtlas/GlamAtlas.json') -Raw | ConvertFrom-Json).AssemblyVersion } else { 'GlamAtlas' }
$plugin = Join-Path $dist $name
New-Item -ItemType Directory -Path $plugin -Force | Out-Null
foreach ($file in 'GlamAtlas.dll', 'GlamAtlas.json') {
    Copy-Item -LiteralPath (Join-Path $source $file) -Destination $plugin -Force
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'GlamAtlas\README.md') -Destination $plugin -Force
$browser = Join-Path $plugin 'Browser'
& $dotnet publish (Join-Path $PSScriptRoot 'GlamAtlas.Browser/GlamAtlas.Browser.csproj') -c Release -o $browser -p:DebugType=None -p:PublishDocumentationFiles=false
if ($LASTEXITCODE -ne 0) { throw 'Browser build failed' }
$files = @('GlamAtlas.dll', 'GlamAtlas.json', 'README.md','Browser') | ForEach-Object { Join-Path $plugin $_ }
Compress-Archive -LiteralPath $files -DestinationPath (Join-Path $dist "$name.zip") -Force
Write-Output "Plugin: $plugin\GlamAtlas.dll"


