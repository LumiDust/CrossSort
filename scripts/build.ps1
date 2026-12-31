#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Tag,
    [string]$GameDirectory,
    [string]$OutputRoot = 'dist'
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-StrictMode -Version Latest
Push-Location (Split-Path $PSScriptRoot)
try {
    if (!$env:DALAMUD_HOME) { $env:DALAMUD_HOME = Join-Path $env:APPDATA 'XIVLauncherCN/addon/Hooks/dev' }
    $env:DALAMUD_HOME = (Resolve-Path $env:DALAMUD_HOME).Path
    foreach ($dll in 'Dalamud.dll','0Harmony.dll','FFXIVClientStructs.dll','Lumina.dll') {
        if (!(Test-Path "$env:DALAMUD_HOME/$dll")) { throw "Missing dependency: $dll" }
    }
    $source = Get-Content CrossSort/CrossSort.json -Raw -Encoding utf8 | ConvertFrom-Json
    if (!$Tag) { $Tag = 'v' + ([version]$source.AssemblyVersion).ToString(3) }
    if ($Tag -cnotmatch '^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') {
        throw 'Expected tag vMAJOR.MINOR.PATCH'
    }
    $version = $Tag.Substring(1)
    $project = 'CrossSort/CrossSort.csproj'
    dotnet restore $project --locked-mode
    if ($LASTEXITCODE) { throw 'Restore failed' }
    dotnet build $project -c Release --no-restore "-p:Version=$version" -v:q
    if ($LASTEXITCODE) { throw 'Build failed' }

    $bin = (Resolve-Path 'CrossSort/bin/Release').Path
    $assembly = [Reflection.AssemblyName]::GetAssemblyName("$bin/CrossSort.dll")
    if ($source.InternalName -cne 'CrossSort' -or $source.InternalName -cne $assembly.Name -or
        $assembly.Version.ToString() -cne "$version.0" -or $source.IsTestingExclusive -or $source.IsHide -or
        $source.RepoUrl -cne 'https://github.com/LumiDust/CrossSort') { throw 'Manifest or assembly mismatch' }
    if ($source.AssemblyVersion -ne "$version.0") {
        $source.Changelog = "跨仓整理 $version · $($source.RepoUrl)/releases/tag/$Tag"
    }
    $source.AssemblyVersion = "$version.0"
    $source | ConvertTo-Json -Depth 10 | Set-Content "$bin/CrossSort.json" -Encoding utf8NoBOM
    $dest = (New-Item -ItemType Directory -Force (Join-Path $OutputRoot $Tag)).FullName
    $zip = "$dest/latest.zip"
    $archive = [IO.Compression.ZipArchive]::new([IO.File]::Create($zip),[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in 'CrossSort.dll','CrossSort.json','TinyPinyin.dll','TinyPinyin.LICENSE.txt') {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,"$bin/$name",$name)
        }
    } finally { $archive.Dispose() }

    # Test the extracted package, not a DLL from an earlier build.
    $check = Join-Path ([IO.Path]::GetTempPath()) ('crosssort-' + [guid]::NewGuid())
    Expand-Archive -LiteralPath $zip -DestinationPath $check
    $env:CROSSSORT_TEST_DIR = $check
    $gameArgs = @()
    if ($GameDirectory) { $gameArgs += (Resolve-Path $GameDirectory).Path }
    dotnet run --project tools/CrossSortCheck/CrossSortCheck.csproj -c Release -- @gameArgs
    if ($LASTEXITCODE) { throw 'CrossSortCheck failed' }
    $url = "$($source.RepoUrl)/releases/download/$Tag/latest.zip"
    $source | Add-Member -NotePropertyMembers @{
        DownloadLinkInstall = $url
        DownloadLinkUpdate = $url
        LastUpdate = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
        DownloadCount = 0
    }
    ConvertTo-Json -InputObject @($source) -Depth 10 | Set-Content "$dest/pluginmaster.json" -Encoding utf8NoBOM
    $hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  latest.zip" | Set-Content "$dest/SHA256SUMS.txt" -Encoding ascii
    Write-Host "Verified $Tag, SHA256 $hash"
} finally { Pop-Location }
