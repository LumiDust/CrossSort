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

## 副本物品维护

在框架线程调用以下 `string → string` 接口。通过 `/crosssort duty` 为当前角色授权，调用方不能指定或覆盖物品、数量和补货清单。军团交纳与兑换沿用独立的 `CrossSort.Duty.V1`，库存查询版本不变。

| 接口 | 参数 |
| --- | --- |
| `CrossSort.Duty.V2.Begin` | 用竖线依次连接新的 GUID（N 格式）、当前角色的十进制 ContentId 和动作编号。2 精炼，3 开箱，4 分解，5 雇员补货。 |
| `CrossSort.Duty.V2.Poll` | 原请求 GUID。建议间隔 150 毫秒，持续轮询直到终态。 |
| `CrossSort.Duty.V2.Cancel` | 原请求 GUID。停止后续动作，已完成的操作无法撤回。 |

收到 `running` 后只轮询，避免重复提交。`succeeded` 表示完成，`failed:` 后附原因。切换角色或区域、撤销授权、超过 5 秒没有轮询都会停止。不确定执行结果时先核对实际库存，避免自动重试。
