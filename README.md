# 跨仓整理 · CrossSort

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
