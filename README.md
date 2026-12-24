<img src="CrossSort/images/icon.png" width="96" height="96" alt="跨仓整理" align="right">

# 跨仓整理 · CrossSort

[![构建与测试](https://github.com/LumiDust/CrossSort/actions/workflows/release.yml/badge.svg)](https://github.com/LumiDust/CrossSort/actions/workflows/release.yml)

适用于最终幻想 XIV 国服 Dalamud API 15 的独立插件。支持背包、雇员和陆行鸟鞍囊之间的物品整理、库存查询和配方备料。

## 安装与更新

在 Dalamud 设置的第三方插件仓库中添加以下地址，保存后刷新插件列表，搜索「跨仓整理」并安装。后续版本沿用同一库链。

```text
https://raw.githubusercontent.com/LumiDust/CrossSort/main/pluginmaster.json
```

从开发版迁移时，请先停用同名开发插件，再安装正式版。保留原来的 CrossSort 配置目录。

## 第一次使用

1. 输入 `/crosssort`，在「仓库分配」勾选需要整理的雇员或鸟包。需要访问雇员时请站在雇员铃附近。
2. 读取库存，检查整理前后的格位。右键物品可以设为常用，或选择「不放入背包」并指定长期首选仓库。首选仓满了会把超出部分转存到其他可用仓库。
3. 确认预览后点击「开始整理」。执行中请勿同时手动存取。输入 `/crosssort stop` 可停止任务，已完成的移动不会自动撤销。

库存缓存和角色规则保存在本机。只看整理预览不会移动物品。自动备料、补货和制作联动会实际取用材料，采集任务可能产生传送费用。第三方插件使用风险请自行评估。

## 可选联动

基础整理无需其他插件。1.0.0 的原生清单联动适配 Artisan 5.0.2.0 和 GatherBuddyReborn 7.5.8.1501 中的 Vulcan。其他版本可能无法接入。使用联动前请核对制作清单、仓库范围与采集设置。

[版本记录与安装包](https://github.com/LumiDust/CrossSort/releases) · [反馈问题](https://github.com/LumiDust/CrossSort/issues)

## 源码与本地构建

使用 Windows、PowerShell 7.4 以上和 .NET 10 SDK。在仓库根目录运行以下命令。已有国服 Dalamud 开发环境时可跳过第一行，或通过 `DALAMUD_HOME` 指定依赖目录。

```powershell
./scripts/install-dalamud.ps1
./scripts/build.ps1
```

脚本将构建插件、解压成品并运行 CrossSortCheck。输出位于 `dist/v版本号/`。可选参数 `-GameDirectory` 指向本机含 sqpack 的 game 目录，用于运行额外的国服物品和配方测试。设置 `ARTISAN_CONTRACT_DLL` 和 `VULCAN_CONTRACT_DLL` 为相应插件 DLL 的完整路径，还能运行本地联动接口测试。云端不使用游戏安装目录、第三方插件 DLL 或角色配置。

仓库已包含生成好的分类索引 `CrossSort/preset.bin` 和 `CrossSort/Groups.g.cs`。调整预设、分类算法或国服数据版本时，安装 Node.js，将 `FFXIV_GAME` 设置为本机 game 目录，运行以下命令并检查生成差异。游戏目录导出的原始物品表不会提交。

```powershell
dotnet run --project tools/Catalog -- "$env:FFXIV_GAME" ./design
node ./CrossSort/preset.cjs
./scripts/build.ps1 -GameDirectory "$env:FFXIV_GAME"
```

## 维护者发布

推送 main 或提交 PR 时只构建、测试和归档。可在 Actions 中手动运行并填写目标标签进行预演，手动运行不会发布。正式发布前，先将变更合入 main 并确认 CI 通过。

以 1.0.1 为例，在最新 main 提交上执行以下命令。

```bash
git tag -a v1.0.1 -m "跨仓整理 1.0.1"
git push origin v1.0.1
```

标签必须为递增的 `v主版本.次版本.修订号`。构建脚本将标签写入程序集、打包清单与库清单，例如 `v1.0.1` 对应 `1.0.1.0`。若要在插件管理器展示自定义更新说明，提前同步 `CrossSort/CrossSort.json` 的 AssemblyVersion 和 Changelog。否则会使用该版本的 Release 链接。

只有主仓库的版本标签推送触发正式发布。工作流会校验标签、测试安装包、上传并核对附件，发布 GitHub Release，回下载验证后再更新 main 的 pluginmaster.json。主库链保持不变。[备用库链](https://github.com/LumiDust/CrossSort/releases/latest/download/pluginmaster.json)读取最新正式版中的同名附件。若已经发布但主清单推送失败，可在 Actions 重跑失败任务以同步清单。
