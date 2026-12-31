namespace CrossSort;

// A loop authorizes one list, never the union of the active kits, recipes,
// food, stock bands or profile. Keep the original quantities across both tours.
internal sealed class LoopRestockPlan
{
    internal readonly Guid Id;
    internal readonly RecipeBatch Batch;
    private readonly Dictionary<uint,KitAmount> items;
    private readonly Dictionary<uint,(Quality Quality,bool CanRefill)> policy;
    private readonly HashSet<string> excluded;
    private readonly int reserve;

    internal LoopRestockPlan(SupplyKit kit,Options settings,int reserve=0)
    {
        if(reserve is <0 or >140)throw new InvalidOperationException("补货预留空格必须为 0–140。");
        this.reserve=reserve;
        if(kit.Id==Guid.Empty || kit.Items.Count==0 || kit.Items.Any(p=>p.Key<=19 ||
            p.Value.Total is <=0 or >999999 || p.Value.Hq<0 || p.Value.Nq<0 ||
            (long)p.Value.Hq+p.Value.Nq>p.Value.Total))
            throw new InvalidOperationException("物资清单为空或数量无效。");
        Id=kit.Id;
        items=new(kit.Items);
        excluded=new(settings.Exclude);
        policy=items.Keys.ToDictionary(id=>id,id=>Policy(id,settings));
        Batch=new(new(0,0,1,[]),1)
        {
            External=true,FromKit=true,
            Pickup=items.ToDictionary(p=>p.Key,p=>p.Value.Total),
            Mix=items.ToDictionary(p=>p.Key,p=>p.Value.ForQuality(policy[p.Key].Quality).Mix)
        };
    }

    private static (Quality,bool) Policy(uint id,Options settings)=>
        (settings.Rules.GetValueOrDefault(id)?.Quality??Quality.Any,settings.CanRefill(id));

    internal bool Matches(SupplyKit kit,Options settings)=>kit.Id==Id && kit.Items.Count==items.Count &&
        excluded.SetEquals(settings.Exclude) && items.All(p=>kit.Items.GetValueOrDefault(p.Key)==p.Value &&
            policy[p.Key]==Policy(p.Key,settings));

    internal int Missing(Store bag,Options settings)=>Batch.ShortKinds(new([bag],_=>true),settings);

    internal Schedule Build(List<Store> source,Options settings,Func<uint,string> name)
    {
        if(source.Any(s=>s.Cached || s.Key!="bag" &&
            (!ulong.TryParse(s.Key,out var id) || id==0 || excluded.Contains(s.Key) || settings.NoRetainers)))
            throw new InvalidOperationException("雇员库存未实读或不在清单补货范围。");
        var path=Restock.ForNotebook(source,settings,Batch,name,out var warnings);
        // Do not start a partial trip. Restock also validates the identities
        // of both sides of every move, including temporary stack splits.
        if(warnings.Count>0)throw new InvalidOperationException(warnings[0]);
        if(path.Count>0 && path.MinimumFree<reserve)
            throw new InvalidOperationException($"补货期间背包至少需留 {reserve} 格，预计最少只剩 {path.MinimumFree} 格，未开始取货。");
        if(path.Visits.SelectMany(v=>v.Moves).Any(m=>!Allowed(m.Item) || m.Other!=null && !Allowed(m.Other)))
            throw new InvalidOperationException("取货需要移动清单外品质的物品。");
        return path;
    }

    private bool Allowed(Stack item)=>items.TryGetValue(item.Id,out var amount) && amount.Includes(item.Hq) &&
        policy[item.Id].CanRefill && StockIndex.Allowed(item,policy[item.Id].Quality);
}
