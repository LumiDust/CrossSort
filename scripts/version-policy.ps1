#requires -Version 7.4
# Read-only check. A normal build may stay on the current version. Only a
# real tag push supplies ReleaseTag. Packaging previews don't reserve a number.
[CmdletBinding()]
param(
    [string]$ReleaseTag,
    [string]$Root = (Split-Path $PSScriptRoot),
    [string]$PublishedVersion
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (!$PSBoundParameters.ContainsKey('PublishedVersion')) {
    $feed = Get-Content (Join-Path $Root 'pluginmaster.json') -Raw -Encoding utf8 | ConvertFrom-Json -NoEnumerate
    if ($feed.Count -ne 1 -or $feed[0].InternalName -cne 'CrossSort') { throw 'Invalid CrossSort feed' }
    $PublishedVersion = $feed[0].AssemblyVersion
}
$project = [xml](Get-Content (Join-Path $Root 'CrossSort/CrossSort.csproj') -Raw -Encoding utf8)
$source = $project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
$manifest = Get-Content (Join-Path $Root 'CrossSort/CrossSort.json') -Raw -Encoding utf8 | ConvertFrom-Json
$pattern = '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z'
if ($source -cnotmatch $pattern -or $manifest.AssemblyVersion -cne "$source.0") {
    throw 'CrossSort.csproj 应为 X.Y.Z，CrossSort.json 的 AssemblyVersion 应为同一版本的 X.Y.Z.0。'
}
$base = [version]$PublishedVersion
if ($base.Revision -ne 0 -or $base.ToString() -cne $PublishedVersion) { throw 'Expected a published version X.Y.Z.0' }
$current = $base.ToString(3)
$patch = "$($base.Major).$($base.Minor).$($base.Build + 1)"
$minor = "$($base.Major).$($base.Minor + 1).0"
$major = "$($base.Major + 1).0.0"
$kind = switch ($source) {
    $current { '未升版' }
    $patch   { '日常更新' }
    $minor   { '功能里程碑' }
    $major   { '不兼容更新' }
    default  { throw "库链为 v$current，不能回退或跳号。日常更新请使用 v$patch。" }
}
if ($ReleaseTag) {
    if ($ReleaseTag -cne "v$source") { throw "正式标签 $ReleaseTag 与源码 v$source 不一致。" }
    if ($source -eq $current) { throw "v$current 已发布，请勿重复发布。" }
}
if ($source -in $minor,$major) {
    $notes = Join-Path $Root "docs/releases/v$source.md"
    if (!(Test-Path -LiteralPath $notes -PathType Leaf) -or
        [string]::IsNullOrWhiteSpace((Get-Content -LiteralPath $notes -Raw -Encoding utf8))) {
        throw "请在 docs/releases/v$source.md 说明本次升档的原因与兼容影响。日常更新请使用 v$patch。"
    }
}
[pscustomobject]@{ Published=$current; Source=$source; Kind=$kind; NextPatch=$patch }
