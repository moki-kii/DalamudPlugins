# Only called from the main-branch release workflow.
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$tag="v$env:GITHUB_RUN_ID.$env:GITHUB_RUN_ATTEMPT"
$dir="dist/releases/$tag"
$pending=$env:PENDING.Split(',')
$index=Get-Content pluginmaster.json -Raw | ConvertFrom-Json
$files=@("$dir/SHA256SUMS.txt")
$versions=foreach ($name in $pending) {
    $entry=$index | Where-Object InternalName -eq $name
    $files+="$dir/$name-$($entry.AssemblyVersion).zip"
    if ($name -eq 'DeepHoardEmbedded') {
        git add -- .github/embedded-source.txt
    } else {
        git add -- "$name/$name.json" "$name/$name.csproj"
    }
    "$name $($entry.AssemblyVersion)"
}
$title=$versions -join ', '
git add -- pluginmaster.json
'' | git -c user.name='github-actions[bot]' -c user.email='41898282+github-actions[bot]@users.noreply.github.com' commit --allow-empty-message --cleanup=strip -F -
git fetch origin main
if ((git rev-parse HEAD~1) -ne (git rev-parse origin/main)) { throw 'main advanced. The next run will include pending changes.' }
git tag $tag
git push origin "refs/tags/$tag"
gh release create $tag @files --verify-tag --draft --title $title --notes "国服卫月 API 15 · 本次更新 $title"
$assets=gh api "repos/$env:GITHUB_REPOSITORY/releases?per_page=100" | ConvertFrom-Json | Where-Object tag_name -eq $tag
foreach ($file in $files) {
    $asset=$assets.assets | Where-Object name -eq (Split-Path $file -Leaf)
    if ($asset.digest -ne "sha256:$((Get-FileHash $file).Hash)") { throw "Upload mismatch $file" }
}
gh release edit $tag --draft=false
# Never overwrite a concurrent push. Retain older downloads for unchanged plugins.
git push origin HEAD:main
