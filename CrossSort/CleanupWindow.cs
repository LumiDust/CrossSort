using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed record Cleanup(uint Id,int Count,int Days,decimal? Value,int Saved,bool Cabinet,bool Gear,string Reasons);
    private Cleanup[] cleanupRows=[];
    private (StockIndex,InventoryJournal,int,int,Plan?)? cleanupKey;
    private long cleanupNext;
    private bool onlyIdle;

    private void DrawCleanup(List<Store> scope,InventoryJournal book)
    {
        int days=settings.IdleDays;
        ImGui.SetNextItemWidth(90*Scale);
        if(ImGui.InputInt("天数量未变",ref days,0))
        {days=settings.IdleDays=Math.Clamp(days,1,365);SavePreferences();}
        Flow(165*Scale);ImGui.Checkbox("仅看长期未变",ref onlyIdle);
        var key=(stockIndex,book,book.Revision,settings.IdleDays,plan);
        if(cleanupKey!=key || Environment.TickCount64>=cleanupNext)
        {
            cleanupRows=BuildCleanup(scope,book).OrderByDescending(x=>x.Saved)
                .ThenByDescending(x=>x.Cabinet).ThenByDescending(x=>x.Value).ThenByDescending(x=>x.Days).ToArray();
            cleanupKey=key;cleanupNext=Environment.TickCount64+5000;
        }
        var visible=cleanupRows.Where(x=>(!onlyIdle || x.Days>=days) && AdviceMatch(x.Id)).ToArray();
        Flow(340*Scale);ImGui.TextColored(Aqua,$"共 {visible.Length} 种    合堆预计省 {visible.Sum(x=>x.Saved)} 格    可核对收纳 {visible.Count(x=>x.Cabinet)} 种");
        ImGui.TextWrapped("按实读快照比较数量，期间可能发生过存取。仅统计可规划的合堆收益，收纳及其他用途需另行确认。");
        if(MissingScope || requiresRead)ImGui.TextColored(Amber,"库存尚未读全，刷新后可核对合堆收益。");
        if(visible.Length==0){Hint("暂无匹配的建议。未建立观察记录的物品不会标为闲置。");return;}
        if(!ImGui.BeginTable("##cleanup",6,ImGuiTableFlags.ScrollX|ImGuiTableFlags.ScrollY|ImGuiTableFlags.RowBg|ImGuiTableFlags.BordersInnerV))return;
        try
        {
            ImGui.TableSetupScrollFreeze(1,1);
            foreach(var (title,width) in new[]{("物品",200),("数量",68),("未变天数",80),("估值",120),("建议与依据",328),("查看",150)})
                ImGui.TableSetupColumn(title,ImGuiTableColumnFlags.WidthFixed,width*Scale);
            LedgerHeaders(6,1,2,3);
            foreach(var row in visible)
            {
                ImGui.TableNextRow();ImGui.TableNextColumn();ImGui.PushID((int)row.Id);
                StockIcon(row.Id);if(ImGui.Selectable(Name(row.Id)))LookUp(row.Id);
                ImGui.TableNextColumn();NumericCell($"{row.Count:N0}");
                ImGui.TableNextColumn();NumericCell(row.Days>0?row.Days.ToString():"—");
                ImGui.TableNextColumn();NumericCell(Coins(row.Value));
                ImGui.TableNextColumn();ImGui.TextWrapped(row.Reasons);
                ImGui.TableNextColumn();
                if(row.Saved>0)
                {
                    if(ImGui.SmallButton("合堆")){activityPage=0;valuePage=compareSpacePlan=false;spaceFilter=row.Id.ToString();}
                    Same();
                }
                if(row.Gear)
                {
                    if(ImGui.SmallButton(row.Cabinet?"收藏柜":"装备用途"))Navigate(row.Cabinet?CabinetPage:GearPage,row.Id);
                }
                else if(ImGui.SmallButton("库存"))LookUp(row.Id);
                ImGui.PopID();
            }
        }
        finally{ImGui.EndTable();}
    }

    private IEnumerable<Cleanup> BuildCleanup(List<Store> scope,InventoryJournal book)
    {
        Dictionary<uint,int> savings=[];
        if(!MissingScope && !requiresRead && analysis.Any(x=>x.Potential>0))
        {
            mergeTrial??=MergePlanner.Build(scope,analysis.Where(x=>x.Potential>0)
                .ToDictionary(r=>new MergeKey(r.Id,r.Hq),_=>mergeDefault),settings,supplyTree,deposits.Keys,Name);
            if(mergeTrial.Merge is {} merged)
                foreach(var (k,n) in merged.Savings)savings[k.Id]=savings.GetValueOrDefault(k.Id)+n;
        }
        RefreshGear(scope);
        var gear=gearRows.ToDictionary(x=>x.Advice.Id,x=>x.Advice);
        var kit=settings.KitGoals();
        var sheet=data.GetExcelSheet<Item>();
        foreach(var (id,locations) in stockIndex.ById)
        {
            var active=locations.Where(x=>x.Included && SortsStore(x.Store.Key)).ToArray();
            if(active.Length==0)continue;
            int count=active.Sum(x=>x.Item.Count);
            int days=active.GroupBy(x=>(x.Store.Key,x.Item.Hq)).Min(g=>book.Days(g.Key.Key,id,g.Key.Hq,g.Sum(x=>x.Item.Count)));
            int saved=savings.GetValueOrDefault(id);
            var reasons=new List<string>();
            if(saved>0)reasons.Add($"合堆省 {saved} 格");
            bool protect=settings.GearProtected(id) || settings.Rules.ContainsKey(id) || settings.Targets.ContainsKey(id) ||
                kit.ContainsKey(id) || supplyTree.Needs.ContainsKey(id) || active.Any(x=>x.Item.Locked);
            bool cabinet=false;
            var a=gear.GetValueOrDefault(id);
            decimal? value=0;
            foreach(var x in active)value+=(decimal?)Estimate(id,x.Item.Hq)*x.Item.Count;
            if(!protect)
            {
                if(days>=settings.IdleDays)reasons.Add(value>=100000?"高值长期未变":"长期未变");
                if(settings.StockBands.TryGetValue(id,out var band) && stockIndex.Stock(id,null,true)>band.High)
                    reasons.Add(value!=null && value/count<=100?"低价超储":"背包超储");
                if(a!=null)
                {
                    cabinet=!a.Box && a.Uses.Any(u=>u.Cabinet!=null && KnownCabinet(u)==false);
                    if(cabinet)reasons.Add("未收录");
                    if(count>1)reasons.Add(a.Box?"重复装备箱":"重复装备");
                    if(!a.Box && !cabinet && (days>=settings.IdleDays || count>1) && sheet.GetRowOrDefault(id) is {} item)
                    {
                        if(item.Desynth>0)reasons.Add("可查分解");
                        if(item.Rarity>=2 && !item.IsIndisposable)reasons.Add("核对军票资格");
                    }
                }
            }
            if(reasons.Count>0)yield return new(id,count,days,value,saved,cabinet,a!=null,string.Join(" · ",reasons));
        }
    }
}
