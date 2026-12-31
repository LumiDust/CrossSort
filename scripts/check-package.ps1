#requires -Version 7.0
param([Parameter(Mandatory)][string]$Package, [string]$Tag)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$Package = (Resolve-Path -LiteralPath $Package).Path
$archivePath = Join-Path $Package 'latest.zip'
$feed = Get-Content "$Package/pluginmaster.json" -Raw -Encoding utf8 | ConvertFrom-Json -NoEnumerate
if ($feed -isnot [array] -or $feed.Count -ne 1) { throw 'Expected a single-plugin array' }
$m = $feed[0]
if (!$Tag) { $Tag = 'v' + ([version]$m.AssemblyVersion).ToString(3) }
if ($Tag -cnotmatch '^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') { throw 'Invalid version tag' }
$url = "https://github.com/LumiDust/CrossSort/releases/download/$Tag/latest.zip"
if ($m.InternalName -cne 'CrossSort' -or $m.AssemblyVersion -cne ($Tag.Substring(1) + '.0') -or
    $m.DownloadLinkInstall -cne $url -or $m.DownloadLinkUpdate -cne $url -or
    $m.DalamudApiLevel -ne 15 -or $m.IsTestingExclusive -or $m.IsHide) { throw 'Invalid plugin feed' }
$hash = (Get-FileHash $archivePath -Algorithm SHA256).Hash
if ((Get-Content "$Package/SHA256SUMS.txt" -Raw).Trim() -ne "$hash  latest.zip") { throw 'ZIP hash mismatch' }
$archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
try {
    if (($archive.Entries.FullName | Sort-Object) -join ',' -cne 'CrossSort.dll,CrossSort.json,TinyPinyin.dll,TinyPinyin.LICENSE.txt') {
        throw 'Unexpected package contents'
    }
    if (!$archive.GetEntry('TinyPinyin.dll').Length -or !$archive.GetEntry('TinyPinyin.LICENSE.txt').Length) {
        throw 'Missing TinyPinyin runtime or license'
    }
    $reader = [IO.StreamReader]::new($archive.GetEntry('CrossSort.json').Open())
    try { $local = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    if ($local.AssemblyVersion -cne $m.AssemblyVersion -or $local.InternalName -cne $m.InternalName -or
        $local.DalamudApiLevel -ne $m.DalamudApiLevel) { throw 'Plugin and feed disagree' }
} finally { $archive.Dispose() }
Write-Host "Checked $Tag / $hash"
