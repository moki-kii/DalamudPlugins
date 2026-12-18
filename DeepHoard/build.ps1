#requires -Version 7.0
param([string]$UpstreamZip, [string]$Destination)
$ErrorActionPreference = 'Stop'
if ($env:DalamudLibPath) { $env:DALAMUD_HOME = $env:DalamudLibPath }
$sdk = Join-Path $PSScriptRoot '../.tools/dotnet/dotnet.exe'
if (!(Test-Path $sdk)) { $sdk = (Get-Command dotnet).Source }
$deps = New-Item -ItemType Directory -Force "$PSScriptRoot/deps"
$version = '0.7.55.27'
if (!$UpstreamZip) {
    $UpstreamZip = "$deps/NewFolder3-$version.zip"
    if (!(Test-Path $UpstreamZip)) {
        Invoke-WebRequest "https://github.com/transparent-duck/NewFolder3/releases/download/v$version/NewFolder3.zip" -OutFile $UpstreamZip
    }
}
if ((Get-FileHash -LiteralPath $UpstreamZip -Algorithm SHA256).Hash -ne '83D8BF0EC1B6B42CA7F4734145EF428632799561B880B68C2FFC935E09D0B44A') {
    throw 'Unexpected upstream archive. Check the v0.7.55.27 release.'
}
$libraries = 'FFXIVClientStructs.Expansion.dll','GuerrillaNtp.dll','OmenTools.dll','PreEcho.dll','TinyPinyin.dll'
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $UpstreamZip).Path)
try {
    foreach ($file in $libraries) {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($file), "$deps/$file", $true)
    }
} finally { $zip.Dispose() }

& $sdk build "$PSScriptRoot/DeepHoard.csproj" -c Release -p:NuGetAudit=false "-p:RestoreSources=$deps"
if ($LASTEXITCODE) { throw 'Build failed' }
& $sdk run --project "$PSScriptRoot/WatchTests/WatchTests.csproj" -c Release -p:NuGetAudit=false "-p:RestoreSources=$deps"
if ($LASTEXITCODE) { throw 'Watch tests failed' }

$bin = "$PSScriptRoot/artifacts/bin/DeepHoard/release"
$names = @('DeepHoard.dll','DeepHoard.json','DeepDungeon.Fsd.Core.dll','DeepDungeon.Fsd.Runtime.dll','DeepDungeon.Fsd.Dalamud.dll','Gameplay.Dalamud.dll') + $libraries
$files = @($names | ForEach-Object { "$bin/$_" })
$files += "$PSScriptRoot/LICENSE","$PSScriptRoot/README.md","$PSScriptRoot/shared/DeepDungeon.Fsd/MechanicRuntime/LICENSE.BossModReborn"
$dest = if ($Destination) { $Destination } else { "$PSScriptRoot/artifacts/DeepHoard.zip" }
Copy-Item "$PSScriptRoot/shared/DeepDungeon.Fsd/Native/LICENSE" "$PSScriptRoot/artifacts/LICENSE.Native" -Force
$files += "$PSScriptRoot/artifacts/LICENSE.Native"
Compress-Archive -LiteralPath $files -DestinationPath $dest -Force
Get-FileHash -LiteralPath $dest | Format-List Path,Hash
