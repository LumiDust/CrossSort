using Dalamud.Bindings.ImGui;
using System.Numerics;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private string activityNotice="",activityFilter="";
    private (InventoryJournal Journal,int Version,string Search,int Mode,int Limit)? activitySource;
    private (InventoryJournal Journal,int Version,DateTime Day)? usageSource;
    private UsageTip[] usageTips=[];
    private StockEvent[] recentEvents=[];
    private int eventMode,eventLimit=100,bandLow,bandHigh;
    private uint bandEditing;
    private readonly HashSet<uint> suggestedPicks=[];
    private int adviceTab;

    private void DrawStockBand(uint id)
    {
        if(journal!=null)
        {
            var last=journal.Events.LastOrDefault(e=>e.Id==id);
            if(last!=null)
            {
                ImGui.TextDisabled($"最近变化  {last.At.ToLocalTime():MM-dd HH:mm}    {last.Activity}    {SpaceLabel(last.Warehouse)}  {(last.Deposit?"+":"−")}{last.Count}");
                Flow("查看流水");
                if(ImGui.SmallButton("查看流水")){journalSearch=id.ToString();eventMode=0;eventLimit=100;activityPage=1;Navigate(SpacePage);return;}
            }
        }
        var band=settings.StockBands.GetValueOrDefault(id);
        if(bandEditing!=id)
        {
            bandEditing=id;bandLow=band?.Low??1;bandHigh=band?.High??Math.Max(1,settings.Rules.GetValueOrDefault(id)?.Amount??1);
        }
        if(!ImGui.CollapsingHeader((band==null?"背包库存上下限":$"背包库存   低于 {band.Low} 时建议补至 {band.High}")+"###band"+id))return;
        ImGui.TextWrapped("整理时保护上限内的数量，超出部分按原规则入库。常用、备料和清单要求更高时优先保留。");
        ImGui.SetNextItemWidth(92*Scale);ImGui.InputInt("下限",ref bandLow,0);
        Flow(154*Scale);ImGui.SetNextItemWidth(92*Scale);ImGui.InputInt("补至上限",ref bandHigh,0);
        var draftBand=new StockBand(bandLow,bandHigh);
        Flow("保存上下限");ImGui.BeginDisabled(!draftBand.Valid || settings.NoBag.Contains(id));
        if(Button("保存上下限")){settings.StockBands[id]=draftBand;Change();}
        ImGui.EndDisabled();
        if(band!=null){Flow("移除");if(Button("移除##band")){settings.StockBands.Remove(id);Change();}}
        if(!draftBand.Valid)ImGui.TextColored(Amber,"范围为 1 到 99999，上限须不小于下限。");
        if(!settings.CanRefill(id))ImGui.TextColored(Amber,"背包规则禁止补货，已暂停取回建议。");
    }

    private void DrawActivity(List<Store> scope)
    {
        if(journal==null){ImGui.TextDisabled(demo?"示例不写入真实记录。":journalNotice);return;}
        if(activityPage==1)DrawJournal(journal);
        else DrawInventoryAdvice(scope,journal);
    }

    private void DrawJournal(InventoryJournal book)
    {
        ImGui.SetNextItemWidth(192*Scale);
        ImGui.InputTextWithHint("##logs","物品名、ID 或仓库",ref journalSearch,72);
        string[] modes=["全部","已核实","观察变化"];
        for(int i=0;i<modes.Length;i++){Flow(modes[i]);if(ViewTab(modes[i],eventMode==i))eventMode=i;}
        var token=(book,book.Revision,journalSearch,eventMode,eventLimit);
        if(activitySource!=token)
        {
            recentEvents=book.Events.AsEnumerable().Reverse()
                .Where(x=>eventMode==0 || x.Verified==(eventMode==1))
                .Where(x=>journalSearch=="" || Name(x.Id).Contains(journalSearch,StringComparison.OrdinalIgnoreCase) ||
                    x.Id.ToString().Contains(journalSearch) || SpaceLabel(x.Warehouse).Contains(journalSearch,StringComparison.OrdinalIgnoreCase))
                .Take(eventLimit+1).ToArray();
            activitySource=token;
        }
        if(recentEvents.Length>eventLimit){Flow("更多记录");if(Button("更多记录"))eventLimit+=100;}
        ImGui.TextDisabled("观察变化仅表示两次实读的差值，来源未知。保留最近约 6,000 条，取回前需确认。");
        if(recentEvents.Length==0){Hint(book.Events.Count==0?"已开始建立库存基线。下一次观察到变化时会显示在这里。":"没有匹配的记录。");return;}
        if(!ImGui.BeginTable("##journal",6,ImGuiTableFlags.ScrollY|ImGuiTableFlags.ScrollX|ImGuiTableFlags.RowBg|ImGuiTableFlags.BordersInnerV))return;
        try
        {
            ImGui.TableSetupScrollFreeze(1,1);
            foreach(var (label,width) in new[]{("物品",218),("日期与时间",119),("操作",105),("出入库",200),("仓内数量",120),("操作选项",105)})
                ImGui.TableSetupColumn(label,ImGuiTableColumnFlags.WidthFixed,width*Scale);
            LedgerHeaders(6,4);
            int i=0;
            foreach(var row in recentEvents.Take(eventLimit))
            {
                ImGui.TableNextRow();ImGui.TableNextColumn();ImGui.PushID(i++);
                StockIcon(row.Id);ImGui.AlignTextToFramePadding();
                if(ImGui.Selectable($"{Name(row.Id)} {(row.Hq?"HQ":"NQ")}"))LookUp(row.Id);
                ImGui.TableNextColumn();Text(row.At.ToLocalTime().ToString("MM-dd HH:mm:ss"));
                ImGui.TableNextColumn();ImGui.TextColored(row.Verified?Aqua:Rgb(colors.Muted),row.Activity);
                ImGui.TableNextColumn();
                Text(row.Verified?$"{SpaceLabel(row.From)} → {SpaceLabel(row.To)} ×{row.Count}":
                    $"{SpaceLabel(row.Warehouse)}  {(row.Deposit?"+":"−")}{row.Count}");
                ImGui.TableNextColumn();NumericCell($"{row.Before} → {row.After}");
                ImGui.TableNextColumn();
                if(row.Deposit && row.Warehouse!="bag" && settings.CanRefill(row.Id) &&
                   StockIndex.Allowed(new(row.Id,row.Hq,1,1,0),settings.Rules.GetValueOrDefault(row.Id)?.Quality??Quality.Any))
                {
                    if(ImGui.SmallButton("取回方案"))PlanReturn(row);
                    if(ImGui.IsItemHovered())ImGui.SetTooltip("按本条增加的数量和品质，从参与仓库取回。将重新核对库存，不保证取自原仓。");
                }
                ImGui.PopID();
            }
        }
        finally{ImGui.EndTable();}
    }

    private void PlanReturn(StockEvent row)
    {
        if(Read(Bag,140) is not {} bag || !Ordered("bag")){journalNotice="背包尚未就绪。";return;}
        int target=bag.OfType<Stack>().Where(x=>x.Id==row.Id && x.Hq==row.Hq && !x.Locked).Sum(x=>x.Count)+row.Count;
        ReviewLocal([new StockIpc.Goal(row.Id,target){Exact=new(row.Hq?target:0,row.Hq?0:target,0,0)}]);
    }

    private void ReviewLocal(StockIpc.Goal[] goals)
    {
        if(!IpcReady || IpcConflict || ipcRequest?.Active==true || goals.Length==0 ||
           goals.Any(g=>!settings.CanRefill(g.ItemId)) || Read(Bag,140) is not {} bag || !Ordered("bag"))
        {journalNotice="请等待当前任务结束并核对补货限制。";return;}
        var items=LookupStores().Where(s=>s.Key!="bag" && Included(s.Key))
            .Prepend(new Store("bag","背包",bag,DateTime.Now)).ToArray();
        ipcRequest=new(StockIpc.Inspect(goals,settings,items,MissingScope || requiresRead),
            character,client.TerritoryType,Environment.TickCount64){Local=true};
        journalNotice="";
    }

    private void DrawInventoryAdvice(List<Store> scope,InventoryJournal book)
    {
        var token=(book,book.Revision,DateTime.UtcNow.Date);
        if(usageSource!=token){usageTips=book.Learn(DateTime.UtcNow);usageSource=token;}
        string[] tabs=["补货与超储","存放习惯","清理建议"];
        for(int i=0;i<tabs.Length;i++)
        {
            if(i!=0)Flow(tabs[i]);
            if(ViewTab(tabs[i],adviceTab==i)){adviceTab=i;activityNotice="";}
        }
        Flow(210*Scale);ImGui.SetNextItemWidth(200*Scale);
        ImGui.InputTextWithHint("##adviceFilter","物品名或 ID",ref activityFilter,60);
        if(activityNotice!="")ImGui.TextWrapped(activityNotice);
        if(adviceTab==2){DrawCleanup(scope,book);return;}
        if(adviceTab==1)
        {
            ImGui.TextWrapped("近 30 天观察到同仓增加至少 3 次且占比达到 75% 才推荐。按小时合并，排除已核实的插件移动，观察差值可能包含其他操作。");
            int count=0;
            foreach(var tip in usageTips.Where(t=>t.Destination!=null && AdviceMatch(t.Id)))
            {
                var target=tip.Destination!;
                if(!scope.Any(s=>s.Key==target) || settings.HomeFor(tip.Id)!=null || settings.ItemGroups.ContainsKey(tip.Id) ||
                   settings.Rules.ContainsKey(tip.Id) || settings.NoBag.Contains(tip.Id) ||
                   settings.Destinations(settings.Classify(Info(tip.Id),false)).Any() ||
                   stockIndex.Find(tip.Id).Any(x=>!settings.Accepts(x.Item,target,Info(tip.Id))))continue;
                count++;ImGui.PushID((int)tip.Id);StockIcon(tip.Id);
                if(Button(Name(tip.Id)))LookUp(tip.Id);
                Flow(250*Scale);Text($"近 {tip.Samples} 次有 {tip.Deposits} 次存入 {SpaceLabel(target)}");
                Flow("设为首选");if(Button("设为首选")){SaveHome([tip.Id],target);activityNotice="已保存单品偏好，可在存放偏好中撤销。";}
                ImGui.PopID();
            }
            if(count==0)Hint("暂无满足条件的建议。已有手动去向或常用规则会保留。");
            return;
        }
        DrawBandAdvice();
    }
    private bool AdviceMatch(uint id)=>activityFilter=="" || id.ToString().Contains(activityFilter) ||
        Name(id).Contains(activityFilter,StringComparison.OrdinalIgnoreCase);

    private void DrawBandAdvice()
    {
        var goals=new List<StockIpc.Goal>();
        var rows=new List<(uint Id,int Bag,StockBand Band,string Action)>();
        var kits=settings.KitGoals();
        foreach(var (id,band) in settings.StockBands.Where(x=>AdviceMatch(x.Key)))
        {
            var rule=settings.Rules.GetValueOrDefault(id);
            int n=stockIndex.Stock(id,rule,true);
            bool blocked=!settings.CanRefill(id);
            int high=Math.Max(band.High,Math.Max(rule?.Amount??0,Math.Max(supplyTree.Needs.GetValueOrDefault(id),kits.GetValueOrDefault(id)?.Total??0)));
            string action=blocked?"禁止补货":n<band.Low?$"补至 {high}":n>high?"可归还":"正常";
            if(!blocked && n<band.Low)
            {
                var goal=new StockIpc.Goal(id,high);
                if(kits.TryGetValue(id,out var kit))goal=goal with{Exact=new(kit.Hq,kit.Nq,0,0){AnyFloor=high}};
                goals.Add(goal);
            }
            rows.Add((id,n,band,action));
        }
        suggestedPicks.IntersectWith(goals.Select(g=>g.ItemId));
        if(Button("全选不足项"))suggestedPicks.UnionWith(goals.Select(g=>g.ItemId));
        Same();ImGui.BeginDisabled(suggestedPicks.Count==0);
        if(Primary($"核对补货 {suggestedPicks.Count}"))ReviewLocal(goals.Where(g=>suggestedPicks.Contains(g.ItemId)).ToArray());
        ImGui.EndDisabled();
        Flow(310*Scale);ImGui.TextDisabled("在查找与备料的物品页设置背包上下限。");
        if(rows.Count>0 && ImGui.BeginTable("##bandRows",5,ImGuiTableFlags.RowBg|ImGuiTableFlags.BordersInnerV))
        {
            ImGui.TableSetupColumn("物品");ImGui.TableSetupColumn("背包可用");ImGui.TableSetupColumn("下限");ImGui.TableSetupColumn("上限");ImGui.TableSetupColumn("建议");
            LedgerHeaders(5,1,2,3);
            foreach(var (id,bag,band,action) in rows)
            {
                ImGui.PushID((int)id);ImGui.TableNextRow();ImGui.TableNextColumn();
                if(goals.Any(g=>g.ItemId==id))
                {
                    bool picked=suggestedPicks.Contains(id);
                    if(ImGui.Checkbox("##refill",ref picked)){if(picked)suggestedPicks.Add(id);else suggestedPicks.Remove(id);}
                    Same();
                }
                if(ImGui.Selectable(Name(id)))LookUp(id);
                ImGui.TableNextColumn();NumericCell(bag.ToString());
                ImGui.TableNextColumn();NumericCell(band.Low.ToString());ImGui.TableNextColumn();NumericCell(band.High.ToString());
                ImGui.TableNextColumn();
                if(action=="可归还" && !settings.TransitOnly && settings.Rules.GetValueOrDefault(id)?.Amount!=0)
                {
                    if(ImGui.SmallButton("预览归还"))
                    {sortChoice.SelectGoal(new(Returns:new Dictionary<uint,KitAmount>{{id,new(bag)}}));StartReview();}
                }
                else Text(action);
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        ImGui.Separator();
        ImGui.TextWrapped("近 14 天至少 3 天有出库记录时，按有记录日期的出库量中位数建议上限。可用天数按出库速度估算，不能代表实际消耗。");
        foreach(var t in usageTips.Where(x=>x.Suggested>0 && AdviceMatch(x.Id) &&
            !settings.StockBands.ContainsKey(x.Id) && settings.CanRefill(x.Id) && !settings.Rules.ContainsKey(x.Id)))
        {
            double days=stockIndex.Stock(t.Id,null,true)*14d/t.Picked;
            ImGui.PushID((int)t.Id);StockIcon(t.Id);Text($"{Name(t.Id)}    {t.Picks} 天取出 {t.Picked}    背包约 {days:N1} 天    建议保留 {t.Suggested}");
            Flow("采用上下限");if(Button("采用上下限"))
            {settings.StockBands[t.Id]=new(Math.Max(1,t.Suggested/2),t.Suggested);bandEditing=0;Change();}
            ImGui.PopID();
        }
    }
}
