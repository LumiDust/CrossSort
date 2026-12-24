#requires -Version 7.0
# This snapshot contains CN Dalamud 15.0.4.3. Update the URL and hash together.
$ErrorActionPreference = 'Stop'
$expected = 'DA8D3778F34EDF7100C1785F049BB2873C19B7526229B843CB2E72565E7BAA68'
$url = 'https://dalamud-dis.atmoomen.top/26-12-24-01/latest.7z'
$cache = Join-Path ([IO.Path]::GetTempPath()) "dalamud-$expected.7z"
if (!(Test-Path $cache) -or (Get-FileHash $cache).Hash -ne $expected) {
    curl.exe --proto '=https' --fail --silent --show-error --location --retry 3 --connect-timeout 25 --max-time 360 --output $cache $url
    if ($LASTEXITCODE) { throw 'Failed to download CN Dalamud' }
}
if ((Get-FileHash $cache).Hash -ne $expected) { throw 'CN Dalamud SHA256 mismatch' }
$dir = New-Item -ItemType Directory -Force -Path (Join-Path (Split-Path $PSScriptRoot) '.dalamud')
tar.exe -xf $cache -C $dir.FullName
if ($LASTEXITCODE -or !(Test-Path "$dir/Dalamud.dll")) { throw 'Failed to extract CN Dalamud' }
$env:DALAMUD_HOME = $dir.FullName
Write-Host "CN Dalamud: $([Diagnostics.FileVersionInfo]::GetVersionInfo("$dir/Dalamud.dll").FileVersion)"
