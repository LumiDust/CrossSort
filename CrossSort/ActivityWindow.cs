using Dalamud.Bindings.ImGui;
using System.Numerics;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private string activityNotice="",activityFilter="";
    private (InventoryJournal Journal,int Version,string Search,int Mode,int Limit)? activitySource;
    private (InventoryJournal Journal,int Version,StockIndex Stock,DateTime Day,bool TopUp)? usageSource;
    private Dictionary<uint,StockTrend> trends=[];
    private readonly HashSet<StockChoice> pendingAdvice=[];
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

    private void PlanReturn(StockEvent row)=>OpenQuickPickup(row.Id,row.Hq,row.Count);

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
        var now=DateTime.UtcNow;
        var token=(book,book.Revision,stockIndex,now.ToLocalTime().Date,settings.KitTopUp);
        if(usageSource!=token)
        {
            trends=StockTrends.Read(book,now,scope.Select(s=>s.Key).ToHashSet());
            usageSource=token;
            adviceRows=null;stockNeeds=null;
        }
        string[] tabs=["补货与超储","消耗预测","仓库优化","闲置与清理"];
        for(int i=0;i<tabs.Length;i++)
        {
            if(i!=0)Flow(tabs[i]);
            if(ViewTab(tabs[i],adviceTab==i) && adviceTab!=i)
            {
                adviceTab=i;activityNotice="";pendingAdvice.Clear();suggestedPicks.Clear();cleanupPicks.Clear();
            }
        }
        Flow(194*Scale);ImGui.SetNextItemWidth(188*Scale);
        ImGui.InputTextWithHint("##adviceFilter","物品名或 ID",ref activityFilter,60);
        if(activityNotice!="")ImGui.TextWrapped(activityNotice);
        if(MissingScope || requiresRead || scope.Any(s=>s.Cached))
            ImGui.TextColored(Amber,MissingScope || requiresRead?"部分仓库未核实，补货和容量按已读库存估算。":"含缓存库存，执行前会核对实物。");
        switch(adviceTab)
        {
            case 0: DrawBandAdvice();break;
            case 1: case 2: DrawLearnedAdvice(scope,book);break;
            case 3: DrawCleanup(scope,book);break;
        }
    }
    private bool AdviceMatch(uint id)=>activityFilter=="" || id.ToString().Contains(activityFilter) ||
        Name(id).Contains(activityFilter,StringComparison.OrdinalIgnoreCase);
}
