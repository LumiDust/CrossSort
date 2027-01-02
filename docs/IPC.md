# CrossSort IPC v1

自 CrossSort v1.2.3 起提供，适用于国服 Dalamud API 15。通过 [Dalamud 的 GetIpcSubscriber](https://dalamud.dev/api/Dalamud.Plugin/Interfaces/IDalamudPluginInterface/) 调用，无需引用 CrossSort.dll。接入时请检测接口版本。

## 雇员库存兼容桥（v1.8.0 起）

「设置 → 制作备料 → 雇员库存兼容桥」默认勾选「自动启用」。角色登录且 CrossSort 加载后自动检测，无需打开主窗口。取消勾选会立即关闭，并按角色记住选择。兼容桥运行时，其他本机插件可以查询当前角色和参与雇员的 ID 及可取库存。使用 CrossSort 自有 IPC 无需开启此选项。

已安装 Allagan Tools（包括已停用）或其他插件占用任一兼容接口时，CrossSort 会让出接口，保留自动启用偏好。每隔约 2 秒重新检测，冲突解除后自动恢复。退出角色、停用或卸载 CrossSort 会释放自己的接口，关闭主窗口不影响运行。

兼容桥仅提供 `AllaganTools.IsInitialized`、`ItemCount`、`ItemCountHQ`、`ItemCountOwned` 和 `GetCharactersOwnedByActive` 五个同前缀的只读查询。仅统计本次实读的参与雇员普通物品栏，排除锁定、禁止放入背包、禁止补货和品质不符的物品。背包、鸟包、晶体和装备栏不计入这份雇员库存。

先检查 `IsInitialized`。本次登录未完整读取、正在开铃、正在执行任务或库存仍在变化时，查询可能返回零或空集合，此时不能据此判断缺货。兼容桥不注册插件身份，不提供库存变更事件，不代替下方的补货申请。Vulcan 和 Artisan 对插件身份有额外检查，CrossSort 只对已识别的雇员查询入口做运行时适配。

## 推荐流程

1. 在制作清单开始前，把相同物品的需求合在一起。传入背包应达到的**总数**。例如需要 99 个、背包已有 35 个，仍传 99，预计补 64 个。
2. 用 `PlanRestock` 看预计可取量和缺口。只看库存时到这一步就可以结束。此时不会开雇员铃、寻路、取料或修改常用规则。
3. 玩家选择由 CrossSort 取料时，暂停原插件的开铃、取料、采集和制作动作，再调用一次 `RequestRestock`。返回的 `requestId` 表示已提交确认窗口，物品尚未移动。
4. 保留请求编号，用 `GetRequestStatus` 查询状态。在 `review` 和 `running` 期间，让 CrossSort 独占本轮库存操作。收到 `fulfilled` 或 `short` 后重新读取实际背包，只为还差的数量安排采集。玩家取消、超时或中断时停止这轮任务，避免自动重提。

## 接口

全部是同步函数，请在 Dalamud 框架更新线程调用。耗时的游戏操作通过确认后的任务执行。可以按 0.5 至 1 秒间隔查状态，避免每帧反复检查库存。

| 完整通道名 | C# 签名 | 作用 |
| --- | --- | --- |
| `CrossSort.ApiVersion` | `Func<int>` | 当前返回 1 |
| `CrossSort.IsBusy` | `Func<bool>` | 角色未就绪、线程不符、有任务或待确认请求时返回 true。提交时还会检查游戏交互状态 |
| `CrossSort.GetStock` | `Func<uint,string>` | 查询一个基础物品 ID，返回 JSON。此时 target 为 0 |
| `CrossSort.PlanRestock` | `Func<string,string>` | 输入目标数组 JSON，返回预计补货结果 JSON |
| `CrossSort.RequestRestock` | `Func<string,string>` | 输入相同的目标数组，成功时返回带 requestId 的预计结果 JSON |
| `CrossSort.GetRequestStatus` | `Func<string,string>` | 传入 requestId，返回状态文本 |
| `CrossSort.OpenItem` | `Func<uint,bool>` | 打开「查找与备料」并定位物品，界面无法切换时返回 false |
| `CrossSort.OpenPreview` | `Func<bool>` | 展开整理预览，不自动开铃或执行整理 |

## 1.6.0 新增接口

旧接口的参数、响应字段和 `CrossSort.ApiVersion` 返回值保持不变。新接口均为 `Func<string,string>`，按完整通道名检测是否可用。若缺少按品质接口，请保留原清单待处理，避免把指定品质的请求降级为不限品质。

| 完整通道名 | 输入例子 | 行为 |
| --- | --- | --- |
| `CrossSort.V1.GetStockBatch` | `[4552,4553]` | 一次读取背包并按输入顺序返回各项库存，目标和预计取量为 0。不会创建补货请求。 |
| `CrossSort.V1.PlanRestockByQuality` | `[{"itemId":4552,"hq":10,"nq":42}]` | 只预估，按两种品质分别计算缺口。 |
| `CrossSort.V1.RequestRestockByQuality` | 同上 | 提交给玩家确认，仍用 `CrossSort.GetRequestStatus` 查状态。 |

每次 1 至 64 项，基础编号不可重复，JSON 不超过 8192 个字符。品质请求必须明确提供 `hq` 和 `nq` 两个非负整数，合计 1 至 99999。数字是背包最终目标，各品质的超额数量无法抵扣另一种品质的不足。

按品质请求的结果行含 `requiredHq` 和 `requiredNq`。例如目标 HQ 10、NQ 42，背包有 NQ 50，仓库只有 HQ 3，预计取 HQ 3，仍缺 HQ 7。此时总量已足，但状态仍为 `short`。背包禁入和禁止补货规则仍会阻止请求，品质限制也会影响可取量。响应只给出需要的数量与来源类型，不含雇员名或角色编号。

## 原有按总量补货接口的输入和结果

目标数组为 1 至 64 行，总长不超过 8192 个字符。仅接受下列两个大小写精确的整数属性，物品不可重复。使用游戏 Item 表的基础编号，排除水晶栏和带 HQ 偏移的编号。目标范围为 1 至 99999。此接口接收已算好的材料需求，配方展开和水晶检查由调用方完成。

```json
[{"itemId":4552,"target":99}]
```

下面是预估结果示例。背包已有 35 个，已知雇员库存可补 60 个，还差 4 个。

```json
{
  "ok": true,
  "requestId": null,
  "incomplete": false,
  "items": [{
    "itemId": 4552, "target": 99, "bag": 35,
    "takeNq": 40, "takeHq": 20, "short": 4, "blocked": false,
    "sources": [
      {"kind":"bag","cached":false,"readAtUtc":"2026-12-27T10:00:00Z","nq":35,"hq":0},
      {"kind":"retainer","cached":true,"readAtUtc":"2026-12-26T19:00:00Z","nq":40,"hq":20}
    ]
  }]
}
```

- `sources` 按有此物品的仓库列出实物数量。类型为 `bag`、`bird` 或 `retainer`。多名雇员分行列出，省略角色、雇员名称和 ID、格位与配置。只统计背包和当前范围内的仓库。
- 背包在调用时读取。远端的 `cached=true` 表示磁盘缓存，`false` 也可能是本次登录较早的快照，时间看 `readAtUtc`。`incomplete=true` 表示所选范围内缺少可靠的雇员名单或库存快照，或上次操作中断后仍需重读。此时缺口只是估算。即使快照齐全，也要在取料前实读。
- `bag` 是符合品质和保护规则的可用数量，可能比实物总数少。`takeNq`、`takeHq` 和 `short` 为预估值。实际结果受库存变化、唯一物品和背包空位影响。
- `blocked=true` 表示玩家设置了「不放入背包」或关闭补充。提交含这些物品的清单会整单拒绝。调用方可提示玩家调整清单后再提交。
- 错误示例为 `{"ok":false,"error":"busy"}`。其他错误有 `wrongThread`、`notReady`、`invalidRequest`、`blocked` 和 `unavailable`。失败不会创建新任务。

## 状态

| 状态 | 含义 |
| --- | --- |
| `review` | 等待玩家在 CrossSort 内确认，最多 120 秒 |
| `running` | 已确认，正在核对或取料 |
| `fulfilled` | 已核对背包，所有目标满足 |
| `short` | 本轮已结束，仍有材料不足，可能只补到一部分 |
| `cancelled` / `expired` | 未执行，确认被取消或已过期 |
| `stopped` | 确认后中断，可能已有物品移动，请复核 |
| `unknown` | 编号失效、角色未就绪或线程不符。不要据此继续制作 |

仅保留当前角色最近一次受理的请求。受理新请求、切换角色、进入示例或重载插件会让旧编号失效。插件卸载时 IPC 通道也会注销。调用失败时保留玩家清单，等待再次操作。接口不提供自动确认、静默取料或替其他插件停止任务的功能。

## C# 示例

在框架更新线程按玩家操作调用一次下方函数。调用方应在插件卸载、调用抛错或 JSON 解析失败时停止这次联动。

```csharp
using System.Text.Json;
using Dalamud.Plugin;

static string? Submit(IDalamudPluginInterface pi)
{
    var api = pi.GetIpcSubscriber<int>("CrossSort.ApiVersion");
    if (!api.HasFunction || api.InvokeFunc() != 1) return null;
    if (pi.GetIpcSubscriber<bool>("CrossSort.IsBusy").InvokeFunc()) return null;

    string goals = JsonSerializer.Serialize(new[] { new { itemId = 4552u, target = 99 } });
    var plan = pi.GetIpcSubscriber<string, string>("CrossSort.PlanRestock");
    using var preview = JsonDocument.Parse(plan.InvokeFunc(goals));
    var root = preview.RootElement;
    if (!root.GetProperty("ok").GetBoolean() ||
        root.GetProperty("items").EnumerateArray().Any(x => x.GetProperty("blocked").GetBoolean()))
        return null;

    var submit = pi.GetIpcSubscriber<string, string>("CrossSort.RequestRestock");
    using var result = JsonDocument.Parse(submit.InvokeFunc(goals));
    var reply = result.RootElement;
    return reply.GetProperty("ok").GetBoolean() ? reply.GetProperty("requestId").GetString() : null;
}

static string Poll(IDalamudPluginInterface pi, string requestId) =>
    pi.GetIpcSubscriber<string, string>("CrossSort.GetRequestStatus").InvokeFunc(requestId);
```

## 军团交装与军票兑换

在框架线程调用 `CrossSort.Company.V1` 的 `string → string` 接口。调用方保存自己的规则，每次请求都携带完整参数。CrossSort 按本次请求执行，不读写主页面的独立操作设置或旧版副本白名单。主页面手动操作与 IPC 共用执行器，同一时间只运行一个任务。

| 接口 | 输入 | 返回 |
| --- | --- | --- |
| `CrossSort.Company.V1.BagGear` | 空字符串 | 当前角色主背包的普通装备 ID，以逗号分隔并去重。供用户选择黑名单，不保证可以交纳。没有候选或不可用时返回空串。 |
| `CrossSort.Company.V1.Offers` | 空字符串 | 只读查询当前军团、军衔可兑换的普通背包物品和探险币。返回逗号分隔的 `物品ID:军票单价`，例如 `21072:200,4632:1440`。调用方从本地物品表读取名称。未就绪、无候选或参数错误时返回空串。查询不会发起兑换，执行时仍会核实实时价格和库存。 |
| `CrossSort.Company.V1.ExchangeDefaults` | 空字符串 | 用户手动复制时可读取当前角色在 CrossSort 独立页面设置的 `商品ID\|保留军票\|单笔上限`。未设置、无效或军衔不足时返回空串。 |
| `CrossSort.Company.V1.Check` | 完整请求 | `ready` 表示协议、角色、军团和忙碌状态通过预检，无需站在军部，不会开始交易。 |
| `CrossSort.Company.V1.Begin` | 完整请求 | 重新校验，核对所在城市和触发条件后返回 `running`。请先抵达对应军部负责人附近。 |
| `CrossSort.Company.V1.Poll` | 原请求 GUID | 建议每 150 毫秒轮询，直到收到 `succeeded` 或 `failed:`。 |
| `CrossSort.Company.V1.Cancel` | 原请求 GUID | 停止后续操作，返回 `failed:` 和原因。已交装或已兑换的物品不能撤回。 |

完整请求为 13 段，按下列顺序以竖线分隔。请使用十进制数字，不加空格，保留最后的空字段。

```text
GUID|ContentId|军团|动作|商品ID|保留军票|单笔上限|军票触发值|目标空格|交装上限|最低品级|最高品级|黑名单
```

- 使用全新 GUID（N 格式）、当前角色 ContentId 和所属军团编号（1–3）。启动后不得重放。不要用旧版接口轮询或取消。
- 交装动作填 `0`，商品至军票触发值四段可填 `0|0|1|0`。目标空格和交装上限均为 1–140，抵达任一上限即停。品级在 1–9999 之间，含两端。黑名单按物品 ID 排除，以逗号分隔，最多 512 个不重复的 1–999999 整数。空串表示不额外排除。格式错误将拒绝整次请求。例子中最多交 1 件，保护 34815 和 34820。

```text
{新GUID}|{当前角色ContentId}|2|0|0|0|1|0|10|1|548|600|34815,34820
```

- 兑换动作填 `1`，商品 ID 必须有效且本军团有售。保留军票与触发值均在 0–99999 范围内，触发值须高于保留量，单笔限 1–99 件。最后五段固定为 `0|1|1|9999|`。例子中军票达到 70000 时最多换 1 枚探险币，至少保留 50000 军票。

```text
{新GUID}|{当前角色ContentId}|2|1|21072|50000|1|70000|0|1|1|9999|
```

交装仅限主背包。请先在游戏稀有品筹备页选择「隐去兵装库中的物品」。执行时逐件检查装备保护与军票容量，确认报酬时再核对格位、物品和余额。已穿戴、套装引用、重复件、优质、改造、已有精炼度、识别出的古武及整理保留品均不会交纳。执行中遇到异常、切换角色或超过 5 秒未轮询时会停止。遇到 `failed:` 请核对实际库存和军票，避免盲目重试。即便收到 `succeeded` 也须重新查询空格和余额。新通道不可用时不要自动退回旧白名单流程。

通用交装核实筹备列表后，如果没有符合条件的装备，或剩余军票容量容不下任何可交装备的报酬及加成，CrossSort 会关闭筹备窗口和对话，等待角色空闲后返回 `succeeded`，并提示实际交装件数。容量不足时可以交装 0 件。交装请求本身不会消费军票。需要先腾出军票容量时，调用方应根据用户的兑换设置单独提交兑换，确认完成并重新读取余额后再交装。

无法核实列表、报酬或背包，交纳结果异常或关闭窗口超时，仍会返回 `failed:`。旧版接口首次没有可交装备时的行为不变。

## 副本装备收集进度

在框架线程调用只读接口 `CrossSort.Collection.V1.Duty`（`string → string`）。请求格式为 `ownerContentID|conditionId`，两个值用十进制表示。前者必须为当前角色的 Content ID，后者为副本的 `ContentFinderCondition.RowId`，不能传区域编号。

- 成功时返回 `已收集件数|总件数`。例如 `19|20` 代表缺一件，`20|20` 代表收齐。只有总件数大于零且两者相等时才算完成。
- 进度按角色累计，与「收藏图鉴 → 副本套装」相同。同一装备只计一次，曾收集后已转交或分解的仍计入。只统计目录中的可穿戴装备，不含宠物、乐谱和素材。
- 返回 `unknown` 表示角色不符、数据尚未就绪、请求无效或该副本没有可核实的装备清单。稍后重查，不能将未知状态视为已完成或未收齐。
- 对同一副本建议每 250 毫秒查询一次，并设置等待上限。首次查询或切换区域、角色、副本后，需连续两次读到一致的装备。库存发生变化后会先等待 600 毫秒稳定。查询间隔超过 2.5 秒会重新核实。

### 按职业组或指定物品查询

`CrossSort.Collection.V2.Duty` 和 V1 使用相同的请求、框架线程和实读条件。返回 `unknown` 或完整目录的 JSON。以下仅示意一件装备的字段。

```json
{"owner":"123","duty":786,"items":[{"id":34815,"name":"亚伊太利斯治愈项环","group":59,"groupName":"治疗","collected":false}]}
```

角色编号使用十进制字符串。每件装备的 `group` 是物品表的 `ClassJobCategory.RowId`。调用方可按职业组或多个装备编号筛选，统计 `collected`。目录不受 CrossSort 窗口当前选项影响。切换角色、副本或指定装备缺失时重新核实，不能把空集合或整本进度当作指定范围的完成结果。

## 按目标空格存入

框架线程上调用以下 `string → string` 接口。目标为主背包最终空格数，范围 1 到 140。任务编号使用新生成的非空 GUID 的 N 格式，角色编号为当前 Content ID 的十进制字符串。

| 频道 | 输入 | 用途 |
| --- | --- | --- |
| `CrossSort.Storage.V1.Preview` | `任务编号\|角色编号\|目标空格` | 只读预估，不开仓、不移动物品 |
| `CrossSort.Storage.V1.Begin` | `任务编号\|角色编号\|目标空格` | 直接按当前库存和保护规则执行，只提交一次 |
| `CrossSort.Storage.V1.Poll` | 任务编号 | 查询进度并续期 |
| `CrossSort.Storage.V1.Cancel` | 任务编号 | 停止后续动作，不回滚已完成的存入 |

返回 `状态|空格|预计空格|说明`。按前三个竖线拆分，末段可为空。空格数为 -1 时表示未知。预估 `preview` 不代表执行结果。执行中 `running` 的空格为上次已核实的值，需在 5 秒内继续轮询，建议间隔 150 到 500 毫秒。达到目标返回 `succeeded`，保护规则或仓位限制导致未达目标时返回 `partial`，两者均提供最终实读值。遇到 `failed`、`cancelled` 或无效响应应停止并重新检查库存。

**调用 `Begin` 会直接执行，CrossSort 不会再次弹窗确认。** 调用方应先向用户说明整理范围并取得同意。执行只合堆和整格存入，遵循 CrossSort 当前仓库范围、常用和备料保护。涉及雇员时需靠近传唤铃。调用方自行控制触发阈值与事后空格底线，不应以预览结果直接排本。

## 当前职业装备推荐

`CrossSort.Gear.V1.Recommend` 是框架线程上的只读 `string → string` 接口。输入 `ownerContentID|jobId`，两个字段均为十进制正整数，必须与当前角色和职业一致。它从主背包与兵装库中查找可用的升级装备，只返回一件建议，不打开窗口或移动物品。

```text
sourceInventoryNumeric|sourceSlot|targetSlot|itemIdHQ|previousIdHQ|oldLevel|newLevel
```

- 前三项为来源的游戏 `InventoryType` 数值、来源格位和目标穿戴部位，格位从 0 起算。
- `itemIdHQ` 为候选装备编号，`previousIdHQ` 为原穿戴物品编号。优质装备的编号加 1000000，空位为 0。最后两项为原装备和候选的品级。
- 返回 `none` 表示无提升，`busy` 表示暂时忙碌，`unavailable` 表示无法核实请求或装备数据。

执行换装的调用方需自行复核角色、职业、来源装备和当前穿戴。每次移动后先核实结果，再重新请求下一项推荐，不要复用旧格位。

## 分解与清单补货

调用方可以在自己的界面设置分解和补货目标，每次提交完整规则。CrossSort 仅在本次任务中使用这些参数，保留自身的装备保护、仓库范围和补货限制。每次只能执行一个任务。

在框架线程使用以下 `string → string` 接口。调用前应检测同一版本的三个接口均可用，缺少接口时请提示更新，避免自动改用目标不同的协议。各版本的轮询和取消只认本版本创建的任务。

| 接口 | 输入 | 返回 |
| --- | --- | --- |
| `CrossSort.Inventory.V2.Begin` | 下方 15 个字段的分解请求 | `running` 或 `failed:` 和原因 |
| `CrossSort.Inventory.V2.Poll` | 开始请求时的 GUID | `running`、`succeeded` 或 `failed:` 和原因 |
| `CrossSort.Inventory.V2.Cancel` | 开始请求时的 GUID | 停止后续操作，返回 `failed:` 和原因 |
| `CrossSort.Inventory.V1.Begin` | 下方 V1 指定装备分解或清单补货请求 | `running` 或 `failed:` 和原因 |
| `CrossSort.Inventory.V1.Poll` | 开始请求时的 GUID | `running`、`succeeded` 或 `failed:` 和原因 |
| `CrossSort.Inventory.V1.Cancel` | 开始请求时的 GUID | 停止后续操作，返回 `failed:` 和原因 |

请求中的 `id` 为全新非空 GUID，使用 32 位 N 格式。`owner` 为当前角色的十进制 ContentId。整条请求最多 4096 个字符，数字字段使用无符号十进制整数。

### 指定物品或按分类分解（Inventory.V2）

```text
id|owner|4|itemId|limit|minLevel|maxLevel|commonOnly|categoryMask|skillUp|skillUpLimit|guaranteeNQ|protectGearsets|protectGearsetter|protectRecommended
```

开关字段使用 0 或 1。分解逐件确认并校验结果，无法撤销。请仅在用户主动启用分解并选择范围后提交。

- **指定装备** 传入 `itemId`（20–999999）和 `categoryMask=0`，只处理主背包中该编号的装备，`limit` 为 1–99 件。
- **按分类** 传入 `itemId=0` 和 `categoryMask`（1–255）。各分类共用 1–99 件的上限。仅在用户明确选择全部时传 `limit=0`，此时逐件处理选中分类内符合条件的物品，仍受超时、取消和保护规则限制。

| 分类位值 | 游戏列表与允许来源 |
| --- | --- |
| 1 | 主背包装备 |
| 2 | 主背包家具、庭具与房屋建材 |
| 4 | 兵装库主副手 |
| 8 | 兵装库头、身、手 |
| 16 | 兵装库腿、脚 |
| 32 | 兵装库项链、耳饰 |
| 64 | 兵装库手镯、戒指 |
| 128 | 游戏允许分解的已穿戴防具与饰品，排除主副手、腰带和职业石 |

多个分类的位值相加。只选背包装备时传 1，主背包装备和家具都选时传 3。实际操作同时核对游戏分类、物理仓库与槽位。装备遵循既有改造、精炼度、特殊装备和整理规则保护。背包至少留 3 格。

- `minLevel`、`maxLevel` 为 1–9999 的品级范围，包含两端。`commonOnly=1` 限白色物品，0 允许符合条件的绿蓝副本掉落。
- `skillUp=1` 时，该职业当前分解熟练度须同时低于物品品级加 `skillUpLimit` 和当前版本最高可分解品级。差值为 0–50，建议 50。未学习的分解职业会跳过。
- `guaranteeNQ=1` 要求普通品质产物。提交前核实游戏的产物品质选项，无法确认时停止。
- `protectGearsets` 建议默认 1，保护套装登记装备。`protectGearsetter=1` 须同时启用套装保护，额外保护各套装的 Gearsetter 推荐升级装备。推荐不可用、来源失效或查询出错时中止，不会自动关闭保护。
- `protectRecommended=1` 保护当前职业的游戏推荐装备和主背包、兵装库中的升级候选，建议默认 0。该选项独立于套装保护，可与 Gearsetter 同时启用。选取和确认前重新读取，按基础物品编号保护同款，包含双戒指和优质版本。只读，不换装。任一来源不可用、推荐不完整或职业和装备发生变化时停止。

### 指定装备分解（Inventory.V1）

```text
id|owner|4|itemId|limit|minLevel|maxLevel|commonOnly
```

只处理指定的一种主背包装备。每次最多 1–99 件，品级范围为 1–9999，含上下限。`commonOnly` 为 1 时只允许符合条件的普通白色装备，为 0 时也允许部分绿蓝副本掉落。至少留 3 格。分解逐件核对背包位置、套装、装备状态和保护规则。分解无法撤销。

### 雇员清单补货（Inventory.V1）

```text
id|owner|5|freeSlots|itemId:total:nq:hq,itemId:total:nq:hq
```

- `freeSlots` 为搬运期间至少预留的主背包空格数，范围 0–140。
- 每次提交 1–140 种不同的主背包物品。物品 ID 为 20–999999。条目重复、物品不存在、品质无效或规则禁止补货时整单拒绝。
- `total` 为背包目标总量，范围 1–999999。`nq` 和 `hq` 为其中普通品质与优质的最低数量，两者之和不能超过总量。例如 `4552:12:8:2` 代表总共至少 12 件，其中普通品质至少 8 件，优质至少 2 件，其余不限品质。只补背包缺口。
- 清单仅对本次请求生效。需靠近雇员铃并关闭其他交互窗口。CrossSort 实读允许使用的雇员库存，计划无法满足目标或无法保留空格时不开始取货。

收到 `running` 后建议每 150 毫秒轮询一次。轮询和取消须使用同一接口组与原请求 GUID。角色、区域变化或续期超过 5 秒会中断任务。已完成的分解和取货无法回滚，遇到错误请先核对实物。

## 副本物品维护（兼容接口）

在框架线程调用以下 `string → string` 接口。维护动作由调用方选择，请仅在用户启用该动作时调用 `Begin`。升级前请核对调用方原有勾选项，后续请求可能直接执行。跨仓整理只在收到请求后处理任务。

通过 `/crosssort duty` 为当前角色设置目标和限额。精炼只处理已穿戴装备，默认最多 12 件。开箱和分解各需要一个物品 ID 和数量上限，可分别限定开箱职业和分解品级、稀有度。补货需要非空清单，搬运过程中保留指定的背包空格。V2 调用方不能覆盖这些设置。职业或分解条件不符时会返回 `failed:`，调用方应停止该动作。

分解页的「保护当前职业推荐装备」默认关闭。启用后会核实游戏推荐和主背包、兵装库中的升级候选，仍只分解主背包的指定装备。此设置按角色保存，仅用于 `Duty.V2`。新版 `Inventory.V2` 使用请求中独立的 `protectRecommended`，不会读取或覆盖此开关。

### 设置联动（可选）

这两个 `string → string` 接口仅供打开设置和读取已有参数，都不会提交维护动作、保存配置或切换角色。请在框架线程调用，接口不存在时可让用户手动打开 `/crosssort duty`。

| 接口 | 输入 | 返回 |
| --- | --- | --- |
| `CrossSort.Duty.V1.OpenSettings` | 仅接受小写 `delivery` 交装、`exchange` 军票兑换、`coffer` 开箱、`desynth` 分解、`restock` 补货或 `materia` 精炼 | `opened` 表示已请求显示指定页。参数无效、忙碌、界面隐藏或角色未就绪时返回 `unavailable`。 |
| `CrossSort.Duty.V1.ExchangeDefaults` | 空字符串 | 当前角色保存的商品 ID、保留军票、单笔上限，以竖线连接，例如 `21072\|50000\|20`。不含角色信息。无设置、参数越界、军团或军衔不符、无法核实商品时返回空字符串。 |

读取兑换参数无需靠近军部。调用方收到空字符串时请保留原有输入，不要自动选取商品。兑换仍须单独请求，执行时重新核对库存、余额和限额。

### 执行与轮询

| 接口 | 参数 |
| --- | --- |
| `CrossSort.Duty.V2.Begin` | 用竖线依次连接新的 GUID（N 格式）、当前角色的十进制 ContentId 和动作编号。2 精炼，3 开箱，4 分解，5 雇员补货。 |
| `CrossSort.Duty.V2.Poll` | 原请求 GUID。建议间隔 150 毫秒，持续轮询直到终态。 |
| `CrossSort.Duty.V2.Cancel` | 原请求 GUID。停止后续动作，已完成的操作无法撤回。 |

### 旧版军团兼容接口

现有调用方可继续使用 `CrossSort.Duty.V1`。将新 GUID（N 格式）、当前角色 ContentId、军团编号、动作编号（0 交纳、1 兑换）、商品 ID、保留军票、单笔数量上限、军票触发值、背包空格触发值用竖线连接。`CrossSort.Duty.V1.Check` 只校验该请求和当前角色设置，返回 `ready` 后仍需通过 `CrossSort.Duty.V1.Begin` 提交。交纳仅匹配白名单，兑换必须匹配商品，保留军票取较高值，单笔数量上限取较低值。使用 `CrossSort.Duty.V1.Poll` 和 `CrossSort.Duty.V1.Cancel` 传入原请求 GUID。

V1 的单笔数量字段只限制兑换。交装仅取主背包中符合品级范围且未被排除的白名单装备。每次交装独立受本角色的交装上限（1–140 件）限制，默认 140 件。达到件数或空格目标中任一条件就停止。调用方在交装完成后应重新读取背包和军票，不能根据 `succeeded` 推断空格已达标，也不要自动提交新请求绕过件数限制。

收到 `running` 后只轮询，避免重复提交。`succeeded` 表示完成，`failed:` 后附原因。切换角色或区域、超过 5 秒没有轮询都会停止。不确定执行结果时先核对实际库存，避免自动重试。
