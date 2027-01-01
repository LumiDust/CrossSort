#requires -Version 7.4
# Isolated fixture. No git tags, live feeds or GitHub credentials.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$fixture = [IO.Directory]::CreateTempSubdirectory('crosssort-version-')
$root = $fixture.FullName
$policy = Join-Path $PSScriptRoot 'version-policy.ps1'

function Test-CrossSortVersion {
    param([string]$Source, [string]$Tag, [string]$Expected, [string]$Reject,
          [string]$Published='1.9.0.0', [string]$Manifest="$Source.0")
    "<Project><PropertyGroup><Version>$Source</Version></PropertyGroup></Project>" |
        Set-Content "$root/CrossSort/CrossSort.csproj"
    @{AssemblyVersion=$Manifest} | ConvertTo-Json | Set-Content "$root/CrossSort/CrossSort.json"
    try {
        $plan = & $policy -Root $root -ReleaseTag $Tag -PublishedVersion $Published
    } catch {
        if ($Reject -and $_.Exception.Message.Contains($Reject)) { return }
        throw
    }
    if ($Reject -or $plan.Kind -cne $Expected) { throw "Unexpected decision for $Published -> $Source ($Tag)" }
}

try {
    $null = New-Item -ItemType Directory -Path "$root/CrossSort","$root/docs/releases"
    '[{"InternalName":"CrossSort","AssemblyVersion":"1.9.0.0"}]' | Set-Content "$root/pluginmaster.json"
    Test-CrossSortVersion '1.9.0' -Expected '未升版'
    if ((& $policy -Root $root).NextPatch -cne '1.9.1') { throw 'Wrong default release' }
    Test-CrossSortVersion '1.9.0' 'v1.9.0' -Reject '已发布'
    Test-CrossSortVersion '1.9.0' 'v1.10.0' -Reject '不一致'
    Test-CrossSortVersion '1.9.1' 'v1.9.1' -Expected '日常更新'
    Test-CrossSortVersion '1.9.10' 'v1.9.10' -Published '1.9.9.0' -Expected '日常更新'
    Test-CrossSortVersion '1.9.1' 'v1.9.1' -Published '1.9.2.0' -Reject '回退'
    Test-CrossSortVersion '1.9.3' -Reject '跳号'
    Test-CrossSortVersion '1.11.0' -Reject '跳号'
    Test-CrossSortVersion '2.0.1' -Reject '跳号'
    Test-CrossSortVersion '1.9.1' -Manifest '1.9.0.0' -Reject 'AssemblyVersion'
    Test-CrossSortVersion '1.09.1' -Reject 'AssemblyVersion'
    Test-CrossSortVersion '1.10.0' -Reject '说明本次升档'
    ' ' | Set-Content "$root/docs/releases/v2.0.0.md"
    Test-CrossSortVersion '2.0.0' -Reject '说明本次升档'
    '新模块和兼容说明' | Set-Content "$root/docs/releases/v1.10.0.md"
    '不兼容改动与迁移方案' | Set-Content "$root/docs/releases/v2.0.0.md"
    Test-CrossSortVersion '1.10.0' 'v1.10.0' -Expected '功能里程碑'
    Test-CrossSortVersion '2.0.0' 'v2.0.0' -Expected '不兼容更新'
    Write-Host 'CrossSort version policy checks passed'
} finally {
    if ($fixture.Parent.FullName -eq [IO.DirectoryInfo]::new([IO.Path]::GetTempPath()).FullName.TrimEnd('\','/') -and
        $fixture.Name -like 'crosssort-version-*') {
        Remove-Item -LiteralPath $fixture.FullName -Recurse -Force
    }
}
