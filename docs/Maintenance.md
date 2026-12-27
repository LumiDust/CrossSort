# CrossSort 维护与回归

## 数据从哪里来

| 环节 | 主要入口 | 必须满足的条件 |
| --- | --- | --- |
| 雇员名单 | `RetainerRoster`、`RetainerNavigation`、`RetainerTour` | 遍历所有位置，以雇员 ID 关联库存。交互前从界面名称核对实际行号，读物品时核对当前雇员和排序表归属。 |
| 鸟包 | `SaddleInventory`、`SaddleLayout`、`GameOrder` | 当前角色状态已加载，每个容器有 35 格。每个页签有自己的排序表，各自从 0 编号。 |
| 实读和缓存 | `ManualInventory`、`ManualWatch`、`BellScan`、`RetainerCache` | 连续两次完整结果一致才发布。按角色隔离，实读优先。核实过的空名单会屏蔽历史雇员。 |
| 预览和执行 | `Planner`、`QuickStorage`、`Transfers`、`Execute` | 缓存可以估算。执行前核对范围、实际库存和格位。计划涉及鸟包时，在其他仓库执行也要检查鸟包容量。 |
| 补货与联动 | `RecipePanel`、`StockIpcProvider`、`ArtisanIntegration`、`VulcanIntegration` | 自动取料遵守禁止补充和不放入背包。IPC 请求的过期检查独立于绘制。清单接入失败时保留原插件操作。 |
| 装备处理 | `CabinetTracking`、`CabinetBatch`、`GearRun` | 先检查解锁职业和切换所需套装。核对箱子和产物后才能继续，不能用过期缓存代替任务授权。 |

## 鸟包适配依据

参考 [AetherBags 的角色权限判断](https://github.com/Zeffuro/AetherBags/blob/368bd4677b16594d9d4624efc8269ada7408d4f5/AetherBags/Inventory/State/SaddleBagState.cs) 和 [SortaKinda 的排序表与页号映射](https://github.com/MidoriKami/SortaKinda/blob/62f1d76f2a012048e637a59538ae185646174c06/SortaKinda/Extensions/InventoryTypeExtensions.cs)。当前国服 SDK 提供以下组合。

| 页签 | 容器 | 排序表 | 插件内格位，从 1 开始 |
| --- | --- | --- | --- |
| 普通 | `SaddleBag1`、`SaddleBag2` | `SaddleBagSorter` | 1 至 70 |
| 扩展 | `PremiumSaddleBag1`、`PremiumSaddleBag2` | `PremiumSaddleBagSorter` | 71 至 140 |

读取扩展需要当前角色的 `HasPremiumSaddlebag`。扩展页为空也有 70 格。鸟包缓存 v2 对应 70 格，v3 对应 140 格。未知版本、重复下标、容量不符或排序坐标不完整时，禁止用这份数据推算空位。新增扩展需要核实权限、容器标识和独立排序表，再扩展容量校验、缓存格式、位置标签及测试。不要推算相邻的容器编号。

## 发版前的回归顺序

1. 在根目录运行 `./scripts/build.ps1`。指定 `-GameDirectory` 可核对国服物品表。重点看 `CacheTests`、`RetainerRosterTests`、`LargeInventoryTests`、`WorkspaceTests` 和 `StockIpcTests`。模拟测试包含十名满仓雇员、背包只借五格、扩展页末格取料、权限变化和失效名单。
2. 普通角色打开鸟包，确认显示 70 格。试用示例的「整理前」在扩展首格和末格均有物品。返回角色后，查找和预览均应只显示自己的库存。
3. 使用已开通扩展的角色只读核验。比较两页占用合计，核对每页第一格和最后一格的物品、品质及数量。手动改变扩展页现有物品的位置后检查同步，重新登录核对缓存。加载中断时检查旧缓存未被半页覆盖。
4. 用有多名雇员的角色核对游戏顺序、暂停合同和更名。先验证预览，再在独立测试角色上授权少量普通物品的往返测试。任何未核对的步骤都不得以成功计数。
5. 检查 Artisan 和 Vulcan 的本地接口测试。若游戏内接入失败，在「设置 → 制作备料」查看原因。排除重复加载后可重新检测。重新检测不会自动启动清单。

## 后续优先级

1. 先补扩展角色实机回归，记录匿名的格位数、排序表是否完整和读取阶段。用它区分权限变化、窗口未就绪与实际库存改变。
2. 把预览、备料和装备取件的库存快照校验集中在同一入口。任何新功能都应复用同一套名单与容量判断。
3. 对接第三方插件时优先使用有版本约定的 IPC，保留兼容性检查。AI 继续生成可选择的建议，展示与手动规则的冲突，实际移动仍经过预览和确认。
