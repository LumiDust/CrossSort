using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed record Cleanup(uint Id,int Count,int Slots,StockAge Age,decimal? Value,int Saved,bool Cabinet,bool Gear,string Reasons);
    private Cleanup[] cleanupRows=[];
    private (StockIndex,InventoryJournal,int,int,Plan?,string)? cleanupKey;
    private long cleanupNext;
    private int cleanupFilter;
    private readonly HashSet<uint> cleanupPicks=[];

    private void DrawCleanup(List<Store> scope,InventoryJournal book)
    {
        string[] modes=["全部","长期未变","占格多","低周转"];
        for(int i=0;i<modes.Length;i++)
        {
            if(i!=0)Flow(modes[i]);
            if(ViewTab(modes[i],cleanupFilter==i))cleanupFilter=i;
        }
        int days=settings.IdleDays;
        Flow(190*Scale);ImGui.SetNextItemWidth(78*Scale);
        if(ImGui.InputInt("天未变算闲置",ref days,0))
        {days=settings.IdleDays=Math.Clamp(days,1,365);SavePreferences();}
        var key=(stockIndex,book,book.Revision,settings.IdleDays,plan,mergeDefault);
        if(cleanupKey!=key || Environment.TickCount64>=cleanupNext)
        {
            cleanupRows=BuildCleanup(scope,book).OrderByDescending(x=>x.Saved)
                .ThenByDescending(x=>x.Slots).ThenByDescending(x=>x.Age.Days).ThenByDescending(x=>x.Value).ToArray();
            cleanupKey=key;cleanupNext=Environment.TickCount64+5000;
        }
        var visible=cleanupRows.Where(x=>AdviceMatch(x.Id) && (cleanupFilter switch
            {1=>x.Age.Idle,2=>x.Age.Bulky,3=>x.Age.Slow,_=>true})).ToArray();
        if(cleanupFilter==1)visible=visible.OrderByDescending(x=>x.Age.Days).ToArray();
        if(cleanupFilter>=2)visible=visible.OrderByDescending(x=>x.Slots).ToArray();
        Hint($"共 {visible.Length} 种 · 占 {visible.Sum(x=>x.Slots)} 格    合堆预计省 {visible.Sum(x=>x.Saved)} 格    可核对收纳 {visible.Count(x=>x.Cabinet)} 种");
        ImGui.TextWrapped("占格多指至少 3 格。低周转指至少 2 格且近 14 天仅 0 至 1 天观察到取用。未变天数截至上次实读，期间仍可能有存取。");
        var available=StockAdvice.FilterCleanup(cleanupPicks,visible.Where(r=>r.Saved>0).Select(r=>r.Id));
        if(visible.Length==0){Hint("暂无匹配的建议。未建立观察记录的物品不会标为闲置。");return;}
        if(available.Count>0)
        {
            if(Button("全选可合堆"))cleanupPicks.UnionWith(available);
            Same();ImGui.BeginDisabled(cleanupPicks.Count==0);
            if(Button("清空"))cleanupPicks.Clear();
            Same();bool review=Primary($"核对所选合堆 {cleanupPicks.Count}");ImGui.EndDisabled();
            Flow(300*Scale);ImGui.TextDisabled("仅合并同品质物品，保留已选的合堆去向。");
            if(review && cleanupPicks.Count>0 && mergeTrial?.Merge is {} trial)
            {
                var targets=StockAdvice.MergeTargets(trial,cleanupPicks,mergePicks,mergeDefault);
                if(targets.Count>0)
                    PrepareSort(MergePlanner.Build(scope,targets,settings,supplyTree,deposits.Keys,Name));
                return;
            }
        }
        if(!AdviceTable("##cleanup",[("物品",196),("占格",52),("数量",68),("未变天数",76),
            ("取用天数",76),("估值",104),("建议与依据",215),("查看",143)],1,2,3,4,5))return;
        try
        {
            foreach(var row in visible)
            {
                ImGui.TableNextRow();ImGui.TableNextColumn();ImGui.PushID((int)row.Id);
                if(row.Saved>0)
                {
                    bool picked=cleanupPicks.Contains(row.Id);
                    if(ImGui.Checkbox("##merge",ref picked)){if(picked)cleanupPicks.Add(row.Id);else cleanupPicks.Remove(row.Id);}
                    Same();
                }
                AdviceItem(row.Id);
                ImGui.TableNextColumn();NumericCell(row.Slots.ToString(),row.Age.Bulky?Gold:null);
                ImGui.TableNextColumn();NumericCell($"{row.Count:N0}");
                ImGui.TableNextColumn();NumericCell(row.Age.Days>0?row.Age.Days.ToString():"—");
                ImGui.TableNextColumn();NumericCell(row.Age.ActiveDays?.ToString()??"—");
                if(ImGui.IsItemHovered())ImGui.SetTooltip("按背包减少或参与仓库出库的日期去重。连续持有不足 14 天或快照较旧时显示 —。");
                ImGui.TableNextColumn();NumericCell(Coins(row.Value));
                ImGui.TableNextColumn();ImGui.TextWrapped(row.Reasons);
                ImGui.TableNextColumn();
                if(row.Saved>0)
                {
                    if(ImGui.SmallButton("分仓")){activityPage=0;valuePage=compareSpacePlan=false;spaceFilter=row.Id.ToString();}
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
        var kit=settings.Kits.SelectMany(k=>k.Items.Keys).ToHashSet();
        var now=DateTime.UtcNow;
        var sheet=data.GetExcelSheet<Item>();
        foreach(var (id,locations) in stockIndex.ById)
        {
            var active=locations.Where(x=>x.Included && SortsStore(x.Store.Key)).ToArray();
            if(active.Length==0)continue;
            int count=active.Sum(x=>x.Item.Count);
            int saved=savings.GetValueOrDefault(id);
            var reasons=new List<string>();
            if(saved>0)reasons.Add($"合堆省 {saved} 格");
            bool protect=settings.GearProtected(id) || settings.Rules.ContainsKey(id) || settings.Targets.ContainsKey(id) ||
                kit.Contains(id) || supplyTree.Needs.GetValueOrDefault(id)>0 || supplyTree.Required.GetValueOrDefault(id)>0 ||
                active.Any(x=>x.Item.Locked) || deposits.Values.Any(p=>p.Item.Id==id);
            var age=StockAge.Read(book,id,active,trends.GetValueOrDefault(id),now,settings.IdleDays,
                protect || settings.StockBands.ContainsKey(id));
            bool cabinet=false;
            var a=gear.GetValueOrDefault(id);
            decimal? value=0;
            foreach(var x in active)value+=(decimal?)Estimate(id,x.Item.Hq)*x.Item.Count;
            if(!protect)
            {
                if(age.Idle)reasons.Add(value>=100000?"高值长期未变":"长期未变");
                if(age.Bulky)reasons.Add("占格多");
                if(age.Slow)reasons.Add("低周转");
                if(settings.StockBands.TryGetValue(id,out var band) && stockIndex.Stock(id,null,true)>band.High)
                    reasons.Add(value!=null && value/count<=100?"低价超储":"背包超储");
                if(a!=null && !ReservedGear(id))
                {
                    cabinet=!a.Box && a.Uses.Any(u=>u.Cabinet!=null && KnownCabinet(u)==false);
                    if(cabinet)reasons.Add("未收录");
                    if(count>1)reasons.Add(a.Box?"重复装备箱":"重复装备");
                    if(!a.Box && !cabinet && (age.Idle || count>1) && sheet.GetRowOrDefault(id) is {} item)
                    {
                        if(item.Desynth>0)reasons.Add("可查分解");
                        if(item.Rarity>=2 && !item.IsIndisposable)reasons.Add("核对军票资格");
                    }
                }
            }
            if(reasons.Count>0)yield return new(id,count,active.Length,age,value,saved,cabinet,a!=null,string.Join(" · ",reasons));
        }
    }
}
