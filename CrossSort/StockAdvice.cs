namespace CrossSort;

internal sealed record StockChoice(uint Id,StockBand? Band=null,string? Home=null);
internal sealed record StockNeed(uint Id,string Source,StockBand? Band,KitAmount Goal,Restock.Demand Demand,
    bool Blocked,bool Excess)
{
    internal QuickGoal ReturnGoal(Options rules)
    {
        var q=rules.Rules.GetValueOrDefault(Id)?.Quality;
        int n=Demand.Bag;
        return new(Returns:new Dictionary<uint,KitAmount>{{Id,new(n,q==Quality.HqOnly?n:0,q==Quality.NqOnly?n:0)}});
    }
    internal bool Refill=>!Blocked && (Demand.Take>0 || Demand.Short>0);
}

internal static class StockAdvice
{
    // Thresholds trigger a refill, not an unconditional top-up. Active kits and
    // common rules have their own floors, even between the two thresholds.
    internal static IEnumerable<StockNeed> Needs(Options rules,StockIndex stock,SupplyTree supply,Func<uint,ItemFacts>? facts=null)
    {
        var kits=rules.KitQuantities(supply,facts);
        foreach(uint id in rules.StockBands.Keys.Union(kits.Keys).Union(rules.Rules.Keys))
        {
            var rule=rules.Rules.GetValueOrDefault(id);
            var band=rules.StockBands.GetValueOrDefault(id);
            var kit=kits.GetValueOrDefault(id);
            int common=rule?.Amount??0;
            if(band==null && kit==null && common==0)continue;
            int held=stock.Stock(id,rule,true);
            int floor=common;
            bool below=band!=null && held<band.Low;
            if(below)
                floor=Math.Max(floor,Math.Max(band?.High??0,supply.Needs.GetValueOrDefault(id)));
            var goal=kit??new KitAmount(0);
            if(floor>0)
                goal=goal.Union(new(floor,rule?.Quality==Quality.HqOnly?floor:0,rule?.Quality==Quality.NqOnly?floor:0));
            var demand=Restock.Count(stock,rules,id,goal.Total,goal.Mix);
            bool excess=band!=null && held>Math.Max(band.High,Math.Max(goal.Total,supply.Needs.GetValueOrDefault(id))) &&
                rule?.Amount!=0 && !rules.TransitOnly;
            string source=string.Join(" · ",new[]{band!=null?"上下限":null,rule!=null?"常用":null,kit!=null?"清单":null}.OfType<string>());
            yield return new(id,source,band,goal,demand,!rules.CanRefill(id),excess);
        }
    }

    internal static HashSet<uint> FilterCleanup(HashSet<uint> selected,IEnumerable<uint> visibleSavings)
    {
        var available=visibleSavings.ToHashSet();
        selected.IntersectWith(available);
        return available;
    }

    internal static Dictionary<MergeKey,string> MergeTargets(MergePlan trial,IReadOnlySet<uint> selected,
        IReadOnlyDictionary<MergeKey,string> manual,string fallback)=>trial.Savings
        .Where(p=>p.Value>0 && selected.Contains(p.Key.Id))
        .ToDictionary(p=>p.Key,p=>manual.GetValueOrDefault(p.Key,fallback));

    // The rehearsal can contain just one item from a much larger active kit.
    // Do not consume unselected targets to manufacture a selected one.
    internal static bool ReservedIngredient(RecipeBatch batch,uint id,Options rules)=>
        batch.Pickup!.ContainsKey(id) || batch.FromAdvice && (rules.GearProtected(id) ||
        rules.StockBands.ContainsKey(id) || rules.NoBag.Contains(id) || rules.Targets.ContainsKey(id) ||
        rules.Kits.Any(k=>rules.Enabled(k) && k.Items.ContainsKey(id)));

    internal static RecipeBatch? Refill(IEnumerable<StockNeed> needs,IReadOnlySet<uint> selected)
    {
        var chosen=needs.Where(row=>row.Refill && selected.Contains(row.Id)).ToArray();
        if(chosen.Length==0)return null;
        return new(new(0,0,1,[]),1)
        {
            External=true,FromKit=true,FromAdvice=true,Pickup=chosen.ToDictionary(r=>r.Id,r=>r.Goal.Total),
            Mix=chosen.ToDictionary(r=>r.Id,r=>r.Goal.Mix)
        };
    }
}

internal sealed class StockPolicy(Options rules,StockIndex stock,IReadOnlyList<Store> scope,SupplyTree supply,
    Func<uint,ItemFacts> facts,IReadOnlySet<uint> protectedItems)
{
    internal string Protection(uint id)
    {
        if(rules.NoBag.Contains(id) || rules.NoBagTargets.ContainsKey(id))return "不放入背包";
        if(rules.Rules.ContainsKey(id))return "已有常用规则";
        if(rules.StockBands.ContainsKey(id))return "已有上下限";
        if(rules.Kits.Any(k=>k.Items.ContainsKey(id)))return "已有物资清单";
        if(rules.Handy.Contains(id) || rules.ItemHomes.ContainsKey(id) || rules.ItemGroups.ContainsKey(id))return "已有存放偏好";
        if(rules.Targets.ContainsKey(id) || supply.Needs.GetValueOrDefault(id)>0 || supply.Required.GetValueOrDefault(id)>0)
            return "已用于备料";
        if(rules.GearProtected(id) || protectedItems.Contains(id) || stock.Find(id).Any(x=>x.Item.Locked))return "已保护";
        var info=facts(id);
        if(id is <=19 or >=1000000 || info.Id!=id || info.Icon==0 || info.Equippable || info.Unique || info.GearBox)
            return "特殊物品";
        foreach(bool hq in new[]{false,true})
        {
            int group=rules.Classify(info,hq);
            if(group>=1000 || rules.Destinations(group).Any() ||
               rules.SupplementGroups(new(id,hq,1,info.Limit,group),info).Any())return "已有分类规则";
        }
        return "";
    }

    private bool Fits(uint id,string target,Dictionary<string,int> reserved,out int slots)
    {
        slots=0;
        var store=scope.FirstOrDefault(s=>s.Key==target);
        if(store==null || target is "" or "auto" or "bag" || rules.Exclude.Contains(target) ||
           target!="bird" && rules.NoRetainers)return false;
        var info=facts(id);
        if(info.Limit<1)return false;
        foreach(bool hq in new[]{false,true})
        {
            var item=new Stack(id,hq,1,info.Limit,rules.Classify(info,hq));
            if(!rules.Accepts(item,target,info))return false;
            int incoming=0,room=0;
            foreach(var x in stock.Find(id).Where(x=>x.Included && x.Item.Hq==hq))
            {
                if(x.Store.Key==target)room+=Math.Max(0,x.Item.Limit-x.Item.Count);
                else if(!rules.TransitOnly || x.Store.Key!="bag")incoming+=x.Item.Count;
            }
            if(incoming>room)slots+=1+(incoming-room-1)/info.Limit;
        }
        return store.Slots.Count(x=>x==null)>=slots+reserved.GetValueOrDefault(target);
    }

    internal string? Recommend(StockTrend trend)
    {
        uint id=trend.Id;
        if(trend.Picks<3 && trend.Destination==null || Protection(id)!="")return null;
        var current=stock.Find(id).Where(x=>x.Included && (!rules.TransitOnly || x.Store.Key!="bag")).ToArray();
        if(current.Length==0)return null;
        // A frequently used stack in the saddlebag saves a bell visit.
        if(trend.Picks>=3 && current.Any(x=>x.Store.Key!="bird") && Fits(id,"bird",[],out _))return "bird";
        if(trend.Frequent is {} key && current.Any(x=>x.Store.Key!=key) && Fits(id,key,[],out _))return key;
        return trend.Destination is {} home && Fits(id,home,[],out _)?home:null;
    }

    // Selection stores the actual proposed values. A changed proposal needs a new click.
    internal int Apply(IEnumerable<StockChoice> selected,IReadOnlyDictionary<uint,StockTrend> trends)
    {
        int count=0;
        var reserved=new Dictionary<string,int>();
        foreach(var choice in selected)
        {
            uint id=choice.Id;
            if(!trends.TryGetValue(id,out var trend) || trend.Id!=id || Protection(id)!="")continue;
            if(choice.Band is {Valid:true} band && choice.Home==null && !rules.TransitOnly &&
               trend.Suggest(facts(id).Limit)==band && rules.StockBands.TryAdd(id,band))count++;
            else if(choice.Band==null && choice.Home is {} key && Recommend(trend)==key &&
                    Fits(id,key,reserved,out int slots) && rules.ItemHomes.TryAdd(id,key))
            {
                reserved[key]=reserved.GetValueOrDefault(key)+slots;
                count++;
            }
        }
        return count;
    }
}
