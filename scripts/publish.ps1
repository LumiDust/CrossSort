#requires -Version 7.0
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-StrictMode -Version Latest
$tag = $env:GITHUB_REF_NAME
$repo = 'LumiDust/CrossSort'
if ($env:GITHUB_REPOSITORY -cne $repo -or $env:GITHUB_EVENT_NAME -cne 'push' -or
    $env:GITHUB_REF_TYPE -cne 'tag' -or $tag -cnotmatch '^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') {
    throw 'Publishing requires a stable version tag pushed to LumiDust/CrossSort'
}
$files = @(Get-ChildItem dist -File -Recurse -Filter pluginmaster.json)
if ($files.Count -ne 1) { throw 'Expected one package' }
$package = $files[0].DirectoryName
& "$PSScriptRoot/check-package.ps1" -Package $package -Tag $tag
git fetch origin main
git merge-base --is-ancestor HEAD origin/main
if ($LASTEXITCODE -or (git rev-parse "refs/tags/$tag^{commit}") -ne (git rev-parse HEAD)) {
    throw 'Tag must point to a commit on main'
}
$version = [version]($tag.Substring(1) + '.0')
$previous = (git show origin/main:pluginmaster.json | Out-String | ConvertFrom-Json)[0]
if ($version -le [version]$previous.AssemblyVersion) { throw 'Never overwrite or downgrade a published feed' }
# The feed may have advanced while this tag was building.
$null = & "$PSScriptRoot/version-policy.ps1" -PublishedVersion $previous.AssemblyVersion -ReleaseTag $tag
$names = @('latest.zip', 'pluginmaster.json', 'SHA256SUMS.txt')
$releases = @(gh api "repos/$repo/releases?per_page=100" | ConvertFrom-Json)
foreach ($r in $releases) {
    if (!$r.draft -and !$r.prerelease -and $r.tag_name -cmatch '^v[0-9]+\.[0-9]+\.[0-9]+$' -and
        [version]($r.tag_name.Substring(1)+'.0') -gt $version) { throw 'A newer release exists' }
}
$current = @($releases | Where-Object tag_name -CEQ $tag)
if (!$current.Count -or $current[0].draft) {
    if (!$current.Count) {
        $notes = "docs/releases/$tag.md"
        $noteArgs = @('--generate-notes')
        if (Test-Path -LiteralPath $notes -PathType Leaf) { $noteArgs = @('--notes-file', $notes) }
        gh release create $tag --verify-tag --draft --title "跨仓整理 $($tag.Substring(1))" @noteArgs
    }
    $paths = @($names | ForEach-Object { Join-Path $package $_ })
    gh release upload $tag @paths --clobber
    $assets = gh api "repos/$repo/releases?per_page=100" | ConvertFrom-Json | Where-Object tag_name -CEQ $tag
    foreach ($name in $names) {
        $remote = @($assets.assets | Where-Object name -CEQ $name)
        if ($remote.Count -ne 1 -or $remote[0].digest -ne "sha256:$((Get-FileHash "$package/$name").Hash)") {
            throw "Upload verification failed: $name"
        }
    }
    gh release edit $tag --draft=false --latest
} elseif ($current[0].prerelease) { throw 'Unexpected prerelease' }

# Re-read public assets before advancing main. A retry after publication uses
# the original bytes, never replacements from a later build of the same tag.
$verified = New-Item -ItemType Directory -Path (Join-Path $env:RUNNER_TEMP ([guid]::NewGuid().ToString()))
foreach ($name in $names) {
    $url = "https://github.com/$repo/releases/download/$tag/$name"
    Invoke-WebRequest -Uri $url -OutFile "$verified/$name" -MaximumRetryCount 4 -RetryIntervalSec 5
}
& "$PSScriptRoot/check-package.ps1" -Package $verified.FullName -Tag $tag
git switch --detach origin/main
Copy-Item -LiteralPath "$verified/pluginmaster.json" -Destination pluginmaster.json
git add -- pluginmaster.json
git -c user.name=github-actions[bot] -c user.email=41898282+github-actions[bot]@users.noreply.github.com commit -m "Update Dalamud feed for $tag" -- pluginmaster.json
git push origin HEAD:refs/heads/main
