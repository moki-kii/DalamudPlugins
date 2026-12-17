#requires -Version 7.0
param([Parameter(Mandatory)][ValidatePattern('^v[0-9]+(\.[0-9]+)+$')][string]$Tag)
$ErrorActionPreference='Stop'
$repo='https://github.com/moki-kii/DalamudPlugins'
$sdk="$PSScriptRoot/.tools/dotnet/dotnet.exe"
if (!(Test-Path $sdk)) { $sdk=(Get-Command dotnet).Source }
$out=New-Item -ItemType Directory -Force "$PSScriptRoot/dist/releases/$Tag"
$checks=@()
$index=foreach ($name in 'AutoInspect','AutoLogos','BagBatch','KnockbackGuard','MarketOwner','ScoutBA') {
    $project="$PSScriptRoot/$name"
    $tests=if ($name -eq 'AutoLogos') {'Tests'} else {"$name.Tests"}
    & $sdk build $project -c Release -p:NuGetAudit=false -p:DebugType=None | Out-Host
    if ($LASTEXITCODE) { throw "$name build failed" }
    & $sdk run --project "$PSScriptRoot/$tests" -c Release -p:NuGetAudit=false | Out-Host
    if ($LASTEXITCODE) { throw "$name tests failed" }
    $bin="$project/bin/Release/net10.0-windows"
    $dll="$bin/$name.dll"
    $json="$bin/$name.json"
    $m=Get-Content $json -Raw | ConvertFrom-Json -AsHashtable
    $assembly=[Reflection.AssemblyName]::GetAssemblyName($dll)
    if ($assembly.Name -cne $name -or $m.InternalName -cne $name -or
        $assembly.Version.ToString() -ne $m.AssemblyVersion -or $m.DalamudApiLevel -ne 15) {
        throw "$name manifest mismatch"
    }
    $zip="$name-$($m.AssemblyVersion).zip"
    Compress-Archive -LiteralPath $dll,$json -DestinationPath "$out/$zip" -Force
    $checks+="$( (Get-FileHash "$out/$zip").Hash.ToLowerInvariant() )  $zip"
    $m.RepoUrl="$repo/tree/main/$name"
    $m.DownloadLinkInstall="$repo/releases/download/$Tag/$zip"
    $m.DownloadLinkUpdate=$m.DownloadLinkInstall
    $m.DownloadLinkTesting=$m.DownloadLinkInstall
    $m.LastUpdate=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds().ToString()
    $m
}
$checks | Set-Content "$out/SHA256SUMS.txt" -Encoding ascii
ConvertTo-Json -InputObject $index -Depth 8 | Set-Content "$PSScriptRoot/pluginmaster.json" -Encoding utf8NoBOM
Write-Host "Packages: $out"
