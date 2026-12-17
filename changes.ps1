# Compare against the last published index, including any failed or skipped pushes.
$ErrorActionPreference='Stop'
$base=git log -1 --format=%H -- pluginmaster.json
if (!$base) { throw 'Missing release baseline' }
$paths=git -c core.quotePath=false diff --ignore-cr-at-eol --no-renames --name-only $base HEAD --
if ($LASTEXITCODE) { throw 'Cannot inspect changes' }
foreach ($name in (Get-Content pluginmaster.json -Raw | ConvertFrom-Json).InternalName) {
    if ($paths -match "^$name/(.+\.(cs|csproj|props|targets|resx)|$name\.json)$") { $name }
}
