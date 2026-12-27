#requires -Version 7.0
param(
    [Parameter(Mandatory)][string[]]$Plugin,
    [ValidatePattern('^v[0-9]+(\.[0-9]+)+$')][string]$Tag='v0.0',
    [switch]$PrepareRelease
)
$ErrorActionPreference='Stop'
$repo='https://github.com/moki-kii/DalamudPlugins'
$sdk="$PSScriptRoot/.tools/dotnet/dotnet.exe"
if (!(Test-Path $sdk)) { $sdk=(Get-Command dotnet).Source }
$out=New-Item -ItemType Directory -Force "$PSScriptRoot/dist/releases/$Tag"
$checks=@()
$catalog=@(& "$PSScriptRoot/catalog.ps1")
$index=@(Get-Content "$PSScriptRoot/pluginmaster.json" -Raw | ConvertFrom-Json -AsHashtable |
    Where-Object { $_.InternalName -cin $catalog })
foreach ($name in ($Plugin | Sort-Object -Unique)) {
    if ($name -cnotin $catalog) { throw "Unknown plugin $name" }
    $project="$PSScriptRoot/$name"
    $tests=if ($name -eq 'AutoLogos') {'Tests'} else {"$name.Tests"}
    if ($name -eq 'DeepReadDuo') { $tests='DeepReadDuo/tests/DeepReadDuo.Tests' }
    $pos=[array]::IndexOf($index.InternalName,$name)
    $old=if ($pos -lt 0) { [version]'0.0.0.0' } else { [version]$index[$pos].AssemblyVersion }
    $csproj="$project/$name.csproj"
    $manifest="$project/$name.json"
    $embedded = $name -eq 'DeepHoardEmbedded'
    if ($embedded) {
        # Always build an immutable branch snapshot outside the normal plugin directory.
        $sha = git -C $PSScriptRoot rev-parse --verify refs/remotes/origin/codex/deephoard-embedded
        if ($LASTEXITCODE -or $sha -notmatch '^[a-f0-9]{40}$') { throw 'Fetch codex/deephoard-embedded first' }
        $snapshot = New-Item -ItemType Directory -Force "$PSScriptRoot/.tools/e-$($sha.Substring(0,10))"
        git -C $PSScriptRoot archive -o "$snapshot/source.zip" $sha -- DeepHoard
        if ($LASTEXITCODE) { throw 'Cannot export embedded source' }
        [IO.Compression.ZipFile]::ExtractToDirectory("$snapshot/source.zip",$snapshot.FullName,$true)
        $project = "$snapshot/DeepHoard"
        $csproj = "$project/DeepHoard.csproj"
        $manifest = "$project/DeepHoard.json"
    }
    if ($PrepareRelease) {
        $xml=Get-Content $csproj -Raw
        $source=Get-Content $manifest -Raw
        $csVersion=[version]([xml]$xml).Project.PropertyGroup.Version
        $jsonVersion=[version]($source | ConvertFrom-Json).AssemblyVersion
        if ($embedded) {
            # Only the subscription tracks automatic bumps for this read-only snapshot.
            if ($csVersion -lt $old) { $csVersion = $old }
            if ($jsonVersion -lt $old) { $jsonVersion = $old }
        }
        if ($csVersion -lt $old -or $jsonVersion -lt $old) { throw "$name version regression" }
        if ($csVersion -gt $old -and $jsonVersion -gt $old -and $csVersion -ne $jsonVersion) { throw "$name conflicting versions" }
        $next=if ($csVersion -gt $old) { $csVersion } elseif ($jsonVersion -gt $old) { $jsonVersion } else {
            [version]::new($old.Major,$old.Minor,($old.Build+1),0)
        }
        if ($next.Revision -lt 0) { $next=[version]"$next.0" }
        ($xml -replace '<Version>[0-9.]+</Version>',"<Version>$next</Version>") | Set-Content $csproj -NoNewline
        ($source -replace '("AssemblyVersion"\s*:\s*")[0-9.]+',('${1}'+$next)) | Set-Content $manifest -NoNewline
        Write-Host "$name $old -> $next"
    }
    if ($embedded -or $name -eq 'DeepHoard') {
        $version=(Get-Content $manifest -Raw | ConvertFrom-Json).AssemblyVersion
        & "$project/build.ps1" -Destination "$out/$name-$version.zip" | Out-Host
        $bin="$project/artifacts/bin/DeepHoard/release"
    } else {
        & $sdk build $project -c Release -p:NuGetAudit=false -p:DebugType=None | Out-Host
        if ($LASTEXITCODE) { throw "$name build failed" }
        if ((Test-Path "$PSScriptRoot/$tests") -or $name -notin 'AutoErrand','SpeedUp','PvPEx') {
            & $sdk run --project "$PSScriptRoot/$tests" -c Release -p:NuGetAudit=false | Out-Host
            if ($LASTEXITCODE) { throw "$name tests failed" }
        }
        $bin="$project/bin/Release/net10.0-windows"
    }
    $browser="$null"
    if ($name -eq 'GlamAtlas') {
        # The wardrobe runs in a companion WebView2 process; ship its published files beside the plugin DLL.
        $browser="$out/staging-$name/Browser"
        if (Test-Path "$out/staging-$name") { Remove-Item "$out/staging-$name" -Recurse -Force }
        & $sdk publish "$PSScriptRoot/GlamAtlas.Browser/GlamAtlas.Browser.csproj" -c Release -o $browser -p:DebugType=None -p:PublishDocumentationFiles=false | Out-Host
        if ($LASTEXITCODE) { throw "$name browser publish failed" }
    }
    $dll="$bin/$name.dll"
    $json="$bin/$name.json"
    $m=Get-Content $json -Raw | ConvertFrom-Json -AsHashtable
    $assembly=[Reflection.AssemblyName]::GetAssemblyName($dll)
    if ($m.Author -cne 'moki-kii' -or $assembly.Name -cne $name -or $m.InternalName -cne $name -or
        $assembly.Version.ToString() -ne $m.AssemblyVersion -or $m.DalamudApiLevel -ne 15 -or
        ($PrepareRelease -and $assembly.Version -ne $next)) {
        throw "$name manifest mismatch"
    }
    $zip="$name-$($m.AssemblyVersion).zip"
    if (!$embedded -and $name -ne 'DeepHoard') {
        if ($name -eq 'GlamAtlas') {
            $stage="$out/staging-$name"
            Copy-Item -LiteralPath $dll,$json -Destination $stage -Force
            Copy-Item -LiteralPath "$project/README.md" -Destination $stage -Force
            if (Test-Path "$out/$zip") { Remove-Item "$out/$zip" -Force }
            [IO.Compression.ZipFile]::CreateFromDirectory($stage, "$out/$zip", [IO.Compression.ZipArchiveMode]::Create, $false)
            Remove-Item $stage -Recurse -Force
        } else {
            $contents=@($dll,$json)
            if ($name -eq 'AutoGATE') { $contents+=@("$project/Saucy-LICENCE.txt","$project/README.md") }
            if (Test-Path "$project/THIRD-PARTY-NOTICES.txt") { $contents+="$project/THIRD-PARTY-NOTICES.txt" }
            if ($name -eq 'DeepReadDuo') {
                $extras=@('README.md','THIRD-PARTY-NOTICES.md','lib/DeepHoard.RotationCore.dll','lib/ECommons.dll',
                    'lib/RebornMaterial.dll','lib/TerraFX.Interop.Windows.dll','lib/BossModReborn.LICENSE',
                    'lib/ECommons.LICENSE.md','lib/LICENSE','lib/LICENSE.DeepHoard-Native','lib/RebornMaterial.LICENSE.md',
                    'lib/RSR.COPYING','lib/RSR.COPYING.LESSER','lib/TerraFX.LICENSE.md')
                $contents+=@($extras | ForEach-Object { "$project/$_" })
            }
            Compress-Archive -LiteralPath $contents -DestinationPath "$out/$zip" -Force
        }
    }
    # Verify the manifest that Dalamud will actually install.
    $archive=[IO.Compression.ZipFile]::OpenRead("$out/$zip")
    try {
        $entries=@($archive.Entries | Where-Object FullName -eq "$name.json")
        if ($entries.Count -ne 1) { throw "$name missing or duplicate packaged manifest" }
        $stream=$entries[0].Open()
        try { $packedHash=(Get-FileHash -InputStream $stream).Hash }
        finally { $stream.Dispose() }
        if ($packedHash -ne (Get-FileHash -LiteralPath $json).Hash) {
            throw "$name packaged manifest differs from validated build"
        }
        if ($name -eq 'DeepReadDuo') {
            foreach ($file in $contents) {
                $entry=$archive.GetEntry([IO.Path]::GetFileName($file))
                if (!$entry -or $entry.Length -ne (Get-Item -LiteralPath $file).Length) { throw "Missing or incomplete $file" }
            }
        }
        if ($name -eq 'GlamAtlas') {
            $names=@($archive.Entries | ForEach-Object { $_.FullName -replace '\\','/' })
            foreach ($required in 'GlamAtlas.dll','GlamAtlas.json','README.md','Browser/GlamAtlas.Browser.exe','Browser/GlamAtlas.Browser.dll','Browser/runtimes/win-x64/native/WebView2Loader.dll') {
                if ($required -cnotin $names) { throw "$name package is missing $required" }
            }
        }
    } finally { $archive.Dispose() }
    $checks+="$((Get-FileHash "$out/$zip").Hash.ToLowerInvariant())  $zip"
    $m.RepoUrl="$repo/tree/main/$name"
    if ($embedded) {
        $m.RepoUrl="$repo/tree/$sha/DeepHoard"
        if ($PrepareRelease) { Set-Content "$PSScriptRoot/.github/embedded-source.txt" $sha -Encoding ascii }
    }
    $m.DownloadLinkInstall="$repo/releases/download/$Tag/$zip"
    $m.DownloadLinkUpdate=$m.DownloadLinkInstall
    $m.DownloadLinkTesting=$m.DownloadLinkInstall
    $m.LastUpdate=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds().ToString()
    if ($pos -lt 0) { $index+=$m } else { $index[$pos]=$m }
}
$checks | Set-Content "$out/SHA256SUMS.txt" -Encoding ascii
if ($PrepareRelease) {
    if ($index.Count -ne $catalog.Count -or (Compare-Object $catalog $index.InternalName -CaseSensitive)) {
        throw 'Incomplete subscription. Include all new plugins in the release.'
    }
    ConvertTo-Json -InputObject $index -Depth 8 | Set-Content "$PSScriptRoot/pluginmaster.json" -Encoding utf8NoBOM
}
Write-Host "Packages: $out"
