# Compare against the last published index, including any failed or skipped pushes.
$ErrorActionPreference='Stop'
$base=git log -1 --format=%H -- pluginmaster.json
if (!$base) { throw 'Missing release baseline' }
$paths=git -c core.quotePath=false diff --ignore-cr-at-eol --no-renames --name-only $base HEAD --
if ($LASTEXITCODE) { throw 'Cannot inspect changes' }
$published=(Get-Content pluginmaster.json -Raw | ConvertFrom-Json).InternalName
foreach ($name in (& "$PSScriptRoot/catalog.ps1")) {
    if ($name -notin $published) { $name; continue }
    if ($name -eq 'DeepHoardEmbedded') {
        $pin = "$PSScriptRoot/.github/embedded-source.txt"
        if (!(Test-Path $pin)) { $name; continue }
        $previous = (Get-Content $pin -Raw).Trim()
        if ($previous -notmatch '^[a-f0-9]{40}$') { throw 'Invalid embedded source pin' }
        $diff = git diff --ignore-cr-at-eol --no-renames --name-only $previous refs/remotes/origin/codex/deephoard-embedded -- DeepHoard/
        if ($LASTEXITCODE) { throw 'Cannot inspect embedded branch' }
        if ($diff -match '^DeepHoard/(?!WatchTests/).+\.(cs|csproj|props|targets|resx|json|ps1|py)$') { $name }
        continue
    }
    if ($name -eq 'GlamAtlas' -and $paths -match '^GlamAtlas\.Browser/.+\.(cs|csproj|props|targets|js|txt)$') { $name; continue }
    if ($name -eq 'DeepHoard' -and $paths -contains 'DeepHoard/build.ps1') { $name; continue }
    if ($paths -match "^$name/(.+\.(cs|csproj|props|targets|resx)|$name\.json)$") { $name }
}
