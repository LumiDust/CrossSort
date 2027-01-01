# 参与 CrossSort

## 提交反馈

先[搜索已有问题](https://github.com/LumiDust/CrossSort/issues)，再选择[问题反馈](https://github.com/LumiDust/CrossSort/issues/new?template=01-bug.yml)或[功能建议](https://github.com/LumiDust/CrossSort/issues/new?template=02-feature.yml)。

出现物品数量不符时，请先用 `/crosssort stop` 停止后续动作。记录出错时间、预览去向和实际库存即可。请勿为了复现重复执行交易、分解或交纳。公开截图和日志请遮盖身份信息、本机路径和密钥。

## 提交改动

从最新 `main` 建分支，尽量让一个 PR 解决一个问题。标题直接说明用户能观察到的变化。正文写出复现条件、验证结果和仍待实机测试的部分。修改插件接口时请同步 [IPC 说明](docs/IPC.md)，修改行为时可在 `tools/CrossSortCheck` 增加回归用例。

在 Windows、PowerShell 7.4+ 和 .NET 10 SDK 环境中，从仓库根目录运行下列命令。没有国服 Dalamud 开发依赖时先运行 `./scripts/install-dalamud.ps1`。

```powershell
./scripts/review.ps1 -Base HEAD
./scripts/build.ps1
$version = (Get-Content CrossSort/CrossSort.json -Raw | ConvertFrom-Json).AssemblyVersion
./scripts/check-package.ps1 -Package "dist/v$(([version]$version).ToString(3))"
```

`-Base HEAD` 对比当前提交和已跟踪的工作区文件，新文件需要先暂存。检查整条功能分支时可运行 `./scripts/review.ps1 -Base (git merge-base origin/main HEAD)`。只运行 `./scripts/review.ps1` 会检查脚本语法和源版本。

## PR 检查与发布

- [CrossSort CI](https://github.com/LumiDust/CrossSort/actions/workflows/release.yml) 会在运行摘要里列出需要复核的模块，校验源版本、构建插件、从解压后的包运行离线检查并校验附件。向同一 PR 追加提交后会取消过时的构建。
- 变更提示按文件路径生成。重点核对库存守恒、物品保护、执行前复核和中断恢复，详见 [审查规则](AGENTS.md)。涉及游戏内操作时请单独说明实机测试结果。
- PR 不应包含本机配置、原始日志、游戏数据、构建产物或根目录的 `pluginmaster.json`。Dependabot 每月只检查 GitHub Actions 依赖，更新由维护者审查后合并。
- 合并到 `main` 和手动预演只运行检查。只有主仓库推送正式版本标签才会发布，详见[维护者发布](README.md#维护者发布)。发布任务会将核验后的库链直接写回 `main`，修改分支规则时需保留该权限。
- 开发与测试沿用当前版本。准备正式发布时按[版本规则](README.md#版本规则)选择版本。运行 `./scripts/version-policy.ps1` 查看默认建议，运行 `./scripts/test-version-policy.ps1` 离线验证规则。
