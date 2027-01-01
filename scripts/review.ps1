#requires -Version 7.4
[CmdletBinding()]
param([string]$Base)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-StrictMode -Version Latest

# Compare the checked-out PR merge result to its base, or review local tracked changes.
# The summary contains only fixed text and counts, never PR-supplied strings.
Push-Location (Split-Path $PSScriptRoot)
try {
    $notes = [Collections.Generic.List[string]]::new()
    $problems = [Collections.Generic.List[string]]::new()
    foreach ($file in Get-ChildItem -LiteralPath scripts -File -Filter '*.ps1') {
        $errors = $null
        [void][Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref]$null, [ref]$errors)
        if ($errors.Count) { $problems.Add('PowerShell 脚本语法错误，请检查 scripts 目录。') }
    }

    $manifest = Get-Content CrossSort/CrossSort.json -Raw -Encoding utf8 | ConvertFrom-Json
    $project = [xml](Get-Content CrossSort/CrossSort.csproj -Raw -Encoding utf8)
    $version = $project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
    if ($manifest.AssemblyVersion -cne "$version.0") {
        $problems.Add('CrossSort.csproj 与 CrossSort.json 的源版本不一致。')
    }

    if ($Base) {
        $commit = git rev-parse --verify --end-of-options "$Base^{commit}"
        $paths = @(git -c core.quotePath=false diff --no-ext-diff --no-renames --name-only $commit --)
        $notes.Add("变更涉及 $($paths.Count) 个文件。以下提示按文件路径生成。")
        if ($paths -contains 'pluginmaster.json') {
            $problems.Add('根目录 pluginmaster.json 由正式发布流程生成，请从本次变更移除。')
        }
        $added = @(git -c core.quotePath=false diff --no-ext-diff --no-renames --diff-filter=A --name-only $commit --)
        if ($added -match '(^|/)(\.env($|\.)|pluginConfigs/|dalamud\.log$)|\.(pfx|p12|key|dll|exe|pdb|log|zip|7z)$') {
            $problems.Add('发现新增的本机配置、密钥文件、日志或构建产物，请检查待提交文件。')
        }
        if ($paths -match '^CrossSort/(Planner|Transfer|Distribution|Shuttle|Recovery|RecoverExecution|DisplayOrder|Transit|Merge|Deposit|Visit|Settings|Armory|Kits|Supplies|Inventory)') {
            $notes.Add('库存与转移 · 核对数量守恒、HQ/NQ、固定格、满仓中转和中断恢复。')
        }
        if ($paths -match '^CrossSort/(Company|Loop|Desynth|Dresser|Coffer|Gear|Cabinet|Leve|Listing|Repair)') {
            $notes.Add('物品操作 · 核对套装与保护规则、确认范围、执行前实读，回执不明时避免重复操作。')
        }
        if ($paths -match '^CrossSort/(Bell|Retainer|.*Ipc|Artisan|Vulcan|Bridge|Craft|Production|.*Travel|.*Navigation)') {
            $notes.Add('插件配合 · 核对依赖缺失、版本不匹配、任务占用、超时和取消。')
        }
        if ($paths -match '^(\.github/workflows/|scripts/|NuGet\.Config|CrossSort/(packages\.lock\.json|CrossSort\.(csproj|json)))') {
            $notes.Add('构建与发布 · 核对工作流权限、依赖和版本标签。PR 与手动预演不得发布或改写库链。')
        }
        if (($paths -match '^CrossSort/.*\.cs$') -and !($paths -match '^tools/CrossSortCheck/')) {
            $notes.Add('本次修改了插件代码，未改动回归用例。请确认现有覆盖或补充实测说明。')
        }
    }

    $report = @('### CrossSort 仓库检查', '')
    if (!$problems.Count) { $report += '- 脚本语法和源版本检查通过。' }
    $report += @($problems | ForEach-Object { "- **需要修正** $_" })
    $report += @($notes | ForEach-Object { "- $_" })
    $report | Write-Output
    if ($env:GITHUB_STEP_SUMMARY) {
        $report | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Encoding utf8
    }
    if ($problems.Count) { throw 'Repository checks failed' }
} finally { Pop-Location }
