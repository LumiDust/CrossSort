namespace CrossSort;

// Compare the two inventories by item and grade. A route is a preference,
// not evidence that the item will move there, especially for split stacks.
internal sealed record PreviewMovement(string Key,string Name,int Capacity,
    (int Slot,int Count)[] Before,(int Slot,int Count)[] After)
{
    internal int Start=>Before.Sum(p=>p.Count);
    internal int End=>After.Sum(p=>p.Count);
    internal int Delta=>End-Start;
    internal bool Changed=>!Before.SequenceEqual(After);
    internal string RetentionReason(Plan plan,IReadOnlyDictionary<string,Store> original,Options rules,
        SupplyTree supplies,Func<uint,ItemFacts>? facts=null)
    {
        if(Key!="bag" || End==0 || Start==0 || End>Start)return "";
        if(plan.Transit!=null)return "背包仅中转，原有物品保留";
        if(plan.Result.Count==1 && plan.Goal==null)return "本次仅整理背包，不跨仓移动";
        var item=plan.Result[Key][After[0].Slot]!;
        if(item.Locked)return "该格受保护";
        if(item.Unique && plan.Result.Any(p=>p.Key!=Key && p.Value.Any(x=>x?.Id==item.Id)))
            return "其他仓库也有同款唯一物品，各自留在原仓";
        if(plan.BagKeeps?.Contains((item.Id,item.Hq))==true)
        {
            List<string> keep=[];
            if(rules.Rules.TryGetValue(item.Id,out var rule))keep.Add(rule.Amount==0?"常用保留现有量":$"常用目标 {rule.Amount}");
            if(rules.KitGoals().ContainsKey(item.Id))keep.Add("已启用物资清单");
            if(supplies.Needs.ContainsKey(item.Id))keep.Add("制作备料");
            if(rules.StockBands.ContainsKey(item.Id))keep.Add("背包库存上下限");
            if(keep.Count>0)return string.Join("、",keep);
        }
        if(plan.Goal?.Allows(item)==false)return "不在本次清单归还范围内";
        if(!rules.NoBag.Contains(item.Id) && rules.HomeFor(item.Id)==null && rules.PrimaryOf(item.Group)=="bag")
            return "该分类首选背包";
        if(!plan.PartialSort && plan.Goal is {FreeSlots:>0} goal && plan.Result[Key].Count(x=>x==null)>=goal.FreeSlots)
            return $"已达到预留 {goal.FreeSlots} 格的目标";
        if(plan.Result.Count==1)return "本次仅整理背包，未参与跨仓分配";

        // Check the *initial* snapshot for a partial plan. Slots freed by
        // independent merges were not available when allocation failed.
        int full=0,restricted=0,available=0;
        string bird="";
        var info=facts?.Invoke(item.Id);
        foreach(var (key,after) in plan.Result)
        {
            if(key==Key)continue;
            var slots=plan.PartialSort && original.TryGetValue(key,out var store)?store.Slots:after;
            bool accepts=rules.Accepts(item,key,info);
            bool room=slots.Any(x=>x==null || !item.Unique && x is {Locked:false,Unique:false} &&
                x.Id==item.Id && x.Hq==item.Hq && x.Count<item.Limit);
            if(key=="bird")
            {
                if(!accepts)bird=rules.Avoids(item.Group,key)?"鸟包已排除此类":"鸟包只收指定组，不接收此类";
                else if(!room)bird="鸟包已满";
                else available++;
            }
            else if(!accepts)restricted++;
            else if(!room)full++;
            else available++;
        }
        List<string> reasons=[];
        if(full>0)reasons.Add($"{full} 名雇员已满");
        if(restricted>0)reasons.Add($"{restricted} 名雇员不接收此类");
        if(bird!="")reasons.Add(bird);
        if(plan.PartialSort)
            return (reasons.Count>0?"整理前 "+string.Join("，",reasons)+"。":"")+
                "可用仓位不足，本次只合堆和仓内排序";
        if(available==0 && reasons.Count>0)return string.Join("，",reasons);
        return "";
    }
    internal static IEnumerable<PreviewMovement> Compare(uint id,bool hq,IEnumerable<Store> stores,Plan plan)
    {
        (int,int)[] Slots(Stack?[] source)
        {
            List<(int,int)>? found=null;
            for(int i=0;i<source.Length;i++)
                if(source[i] is {} x && x.Id==id && x.Hq==hq)(found??=[]).Add((i,x.Count));
            return found?.ToArray()??[];
        }
        foreach(var store in stores)
        {
            if(!plan.Result.TryGetValue(store.Key,out var goal))continue;
            var before=Slots(store.Slots);
            var after=Slots(goal);
            if(before.Length+after.Length!=0)yield return new(store.Key,store.Name,goal.Length,before,after);
        }
    }
    internal string Describe()
    {
        string At(int slot)=>WorkspaceLayout.SlotLabel(Key,Capacity,slot);
        string Place()=>string.Join("，",After.Take(3).Select(p=>At(p.Slot)))+(After.Length>3?$" 等 {After.Length} 格":"");
        if(Delta!=0)
            return $"{Name} · {(Delta>0?"转入":"转出")} {Math.Abs(Delta)} 个   {Start} → {End}"+(End>0?"   "+Place():"");
        if(!Changed)return $"{Name} · 原位保留 ×{End}   {Place()}";
        if(Before.Length==1 && After.Length==1)
            return $"留在{Name} · 仅换位   {At(Before[0].Slot)} → {At(After[0].Slot)}";
        string action=After.Length<Before.Length?"合堆":After.Length>Before.Length?"拆分":"仓内调整";
        return $"留在{Name} · {action}   共 {End} 个   {Place()}";
    }
}

// Logical pixels, before applying Dalamud's UI scale. Keep all six standard
// stores on one line when possible and divide extra rows evenly.
internal static class WorkspaceLayout
{
    internal static int Columns(float width,int count,float minimum,int limit)
    {
        int fit=Math.Clamp((int)((width+7)/(minimum+7)),1,limit);
        if(count<=fit)return Math.Max(1,count);
        int rows=(count+fit-1)/fit;
        return (count+rows-1)/rows;
    }

    internal static bool Fits(float space,float item,float gap)=>space>=item+gap;

    internal static (bool Locations,bool Share,bool Source) Valuation(float width,bool combined)=>
        (combined && width>=895,width>=780,width>=(combined?1060:880));

    // Narrow panes share a column. Reserve useful height for both panes even
    // when the workspace must scroll. Wide windows give both the full height.
    internal static (bool Stacked,float Width,float Height,float Detail) Split(
        float width,float height,float listMin,float listMax,float detailMin,float fraction)
    {
        bool stack=width<listMin+detailMin+7;
        if(!stack)return (false,Math.Clamp(width*fraction,listMin,Math.Min(listMax,width-detailMin-7)),
            Math.Max(290,height),Math.Max(290,height));
        float top=Math.Clamp(height*0.42f,206,370);
        return (true,width,top,Math.Max(240,height-top-6));
    }

    internal static (bool Stacked,float Width,float Height,float Detail) Company(float width,float height)=>
        Split(width,height,430,840,385,0.54f);

    internal static bool SideBySideRules(float width)=>width>=1060;
    internal static bool StackInspector(float width)=>width<713;
    internal static float Sidebar(float width)=>width<895?113:132;
    internal static float Cell(float width,float height)=>
        Math.Clamp(Math.Min((width-(StackInspector(width)?91:403))/10,(height-83)/7),31,56);
    internal static (bool Stacked,float Label,float Control) Preference(float width)
    {
        if(width<558)return (true,width,width);
        float control=Math.Clamp(width*0.39f,244,320);
        return (false,width-control-24,control);
    }

    internal static string CapacityLabel(int before,int? after,int total)=>after==null?"未参与":
        before==after?$"{before} / {total}":$"{before} → {after} / {total}";

    // Location labels must match the tabs in the preview, including search results
    // that point to the last two pages of an expanded saddlebag.
    internal static string PageLabel(string key,int capacity,int page)=>
        key=="bird" && capacity==SaddleLayout.Expanded?
            (page<2?"普通 ":"扩展 ")+(page%2+1):$"第 {page+1} 页";
    internal static string SlotLabel(string key,int capacity,int slot)
    {
        string page=PageLabel(key,capacity,slot/35);
        return key=="bird" && capacity==SaddleLayout.Expanded?
            $"{page} · 第 {slot%35+1} 格":$"{page} {slot%35+1} 格";
    }

    internal static float NavigationRow(float height)=>Math.Clamp((height-135)/11,26,36);
}
