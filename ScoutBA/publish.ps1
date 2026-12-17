$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$dot=Join-Path $root '.tools/dotnet/dotnet.exe'
if (!(Test-Path $dot)) { $dot=(Get-Command dotnet).Source }
$dist=Join-Path $root 'dist'
$live=Join-Path $dist 'ScoutBA-Live'
& $dot build "$PSScriptRoot/ScoutBA.csproj" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false
if($LASTEXITCODE){throw 'ScoutBA build failed'}
& $dot run --project "$root/ScoutBA.Tests" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false
if($LASTEXITCODE){throw 'ScoutBA tests failed'}
$bin=Join-Path $PSScriptRoot 'bin/Release/net10.0-windows'
$version=[Reflection.AssemblyName]::GetAssemblyName("$bin/ScoutBA.dll").Version
$manifest=Get-Content "$bin/ScoutBA.json" -Raw -Encoding UTF8 | ConvertFrom-Json
if($manifest.InternalName -ne 'ScoutBA' -or $manifest.AssemblyVersion -ne $version.ToString()){throw 'ScoutBA manifest mismatch'}
$out=Join-Path $dist "ScoutBA-$($version.ToString(3))"
New-Item -ItemType Directory -Force -Path $out,$live | Out-Null
Copy-Item "$bin/ScoutBA.dll","$bin/ScoutBA.json","$PSScriptRoot/README.md" -Destination $out -Force
Compress-Archive -LiteralPath "$out/ScoutBA.dll","$out/ScoutBA.json","$out/README.md" -DestinationPath "$out.zip" -Force
$log=Join-Path $env:APPDATA 'XIVLauncherCN/dalamud.log'
$baseline=if(Test-Path $log){(Get-Item $log).Length}else{0}
# Publish the DLL last so the watcher sees the matching manifest.
Copy-Item "$out/ScoutBA.json" -Destination $live -Force
Copy-Item "$out/ScoutBA.dll" -Destination $live -Force
if((Get-FileHash "$live/ScoutBA.dll").Hash -ne (Get-FileHash "$bin/ScoutBA.dll").Hash){throw 'Live DLL mismatch'}
Write-Output "Deployed ScoutBA $version to $live"
for($i=0;$i -lt 24;$i++){
    Start-Sleep -Milliseconds 500
    if(!(Test-Path $log)){break}
    $stream=[IO.File]::Open($log,'Open','Read','ReadWrite, Delete')
    try{
        if($stream.Length -lt $baseline){break}
        $stream.Position=$baseline
        $reader=[IO.StreamReader]::new($stream)
        $chunk=$reader.ReadToEnd()
        $reader.Dispose()
    }finally{$stream.Dispose()}
    if($chunk -match '(?s)完成卸载 ScoutBA.*加载插件 ScoutBA 完成'){
        Write-Output "Dalamud reloaded ScoutBA $version"
        return
    }
}
Write-Warning 'Deployment completed. Live reload was not confirmed in the Dalamud log.'
