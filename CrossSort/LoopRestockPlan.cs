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
        var stock=new StockIndex(source,_=>true);
        var choices=new Dictionary<uint,MaterialMix[]>();
        foreach(var (id,mix) in Batch.Mix!)
        {
            var demand=Restock.Count(stock,settings,id,items[id].Total,mix);
            if(demand.Short!=0 || demand.Take==0 || policy[id].Quality is Quality.HqOnly or Quality.NqOnly)continue;
            var grades=Grades(stock,id,mix,demand);
            if(grades.Length>1)choices[id]=grades;
        }
        if(choices.Count==0)return Plan(Batch);
        var selected=Batch.Mix.ToDictionary();
        // Rehearse the complete trip, including the temporary slots used to split stacks.
        // Keep retries bounded even for a long list of flexible items.
        InvalidOperationException? first=null;
        foreach(var attempt in Attempts())
        {
            try{return Plan(attempt);}
            catch(InvalidOperationException e){first??=e;}
        }
        throw first!;

        Schedule Plan(RecipeBatch batch)
        {
            var path=Restock.ForNotebook(source,settings,batch,name,out var warnings);
            Validate(path,warnings);
            return path;
        }

        IEnumerable<RecipeBatch> Attempts()
        {
            foreach(var (id,grades) in choices)selected[id]=grades[0];
            yield return Batch with {Mix=selected};
            // Try all space-saving choices together before individual alternatives.
            foreach(var (id,grades) in choices)
                if(policy[id].Quality!=Quality.Any)selected[id]=grades[1];
            if(choices.Keys.Any(id=>policy[id].Quality!=Quality.Any))yield return Batch with {Mix=selected};
            int remaining=16;
            foreach(var (id,grades) in choices)
            {
                var saved=selected[id];
                foreach(var grade in grades)
                {
                    if(grade==saved)continue;
                    selected[id]=grade;
                    yield return Batch with {Mix=selected};
                    if(--remaining==0)break;
                }
                selected[id]=saved;
                if(remaining==0)break;
            }
            // Cap only the optional alternatives. Fragmented stacks may
            // still make the original mix the only route that fits.
            yield return Batch;
        }
    }

    // Only narrow the flexible part of a list for this rehearsal. Never replace
    // the original saved kit, relax a grade minimum, or count a locked stack.
    private MaterialMix[] Grades(StockIndex stock,uint id,MaterialMix mix,Restock.Demand demand)
    {
        var rows=stock.Find(id).Where(x=>x.Included && !x.Item.Locked).ToArray();
        var local=rows.Where(x=>x.Store.Key=="bag").Select(x=>x.Item).ToArray();
        int heldH=local.Where(x=>x.Hq).Sum(x=>x.Count),heldN=demand.Bag-heldH;
        int roomH=local.Where(x=>x.Hq).Sum(x=>x.Limit-x.Count),roomN=local.Where(x=>!x.Hq).Sum(x=>x.Limit-x.Count);
        int total=demand.Take;
        var stores=rows.Where(x=>x.Store.Key!="bag").GroupBy(x=>x.Store.Key)
            .Select(g=>(H:g.Where(x=>x.Item.Hq).Sum(x=>x.Item.Count),N:g.Where(x=>!x.Item.Hq).Sum(x=>x.Item.Count))).ToArray();
        int low=Math.Max(Math.Max(0,mix.RequiredHQ-heldH),total-stores.Sum(x=>x.N));
        int high=Math.Min(total-Math.Max(0,mix.RequiredNQ-heldN),stores.Sum(x=>x.H));
        if(low>=high)return [];
        int limit=rows[0].Item.Limit;
        int Slots(int count)=>count<=0?0:1+(count-1)/limit;
        int Stops(int h)
        {
            int n=total-h,visits=0;
            foreach(var s in stores.OrderByDescending(s=>Math.Min(h,s.H)+Math.Min(n,s.N)))
            {
                if(h<=0 && n<=0)break;
                if(h>0 && s.H>0 || n>0 && s.N>0)visits++;
                h=Math.Max(0,h-s.H);n=Math.Max(0,n-s.N);
            }
            return visits;
        }
        var cuts=new[]{low,high,demand.Hq,roomH,total-roomN}.Concat(stores.SelectMany(s=>new[]{s.H,total-s.N}));
        var ranked=cuts.Where(h=>h>=low && h<=high).Distinct()
            .OrderBy(h=>Slots(h-roomH)+Slots(total-h-roomN)).ThenBy(Stops)
            .ThenBy(h=>Math.Max(0,h-roomH)+Math.Max(0,total-h-roomN)).ThenBy(h=>Math.Abs(h-demand.Hq));
        IEnumerable<int> order=policy[id].Quality==Quality.Any?ranked:ranked.Prepend(demand.Hq);
        return order.Distinct().Select(h=>new MaterialMix(heldH+h,heldN+total-h,0,0)).ToArray();
    }

    private void Validate(Schedule path,List<string> warnings)
    {
        // Do not start a partial trip. Restock also validates the identities
        // of both sides of every move, including temporary stack splits.
        if(warnings.Count>0)throw new InvalidOperationException(warnings[0]);
        if(path.Count>0 && path.MinimumFree<reserve)
            throw new InvalidOperationException($"补货期间背包至少需留 {reserve} 格，预计最少只剩 {path.MinimumFree} 格，未开始取货。");
        if(path.Visits.SelectMany(v=>v.Moves).Any(m=>!Allowed(m.Item) || m.Other!=null && !Allowed(m.Other)))
            throw new InvalidOperationException("取货需要移动清单外品质的物品。");
    }

    private bool Allowed(Stack item)=>items.TryGetValue(item.Id,out var amount) && amount.Includes(item.Hq) &&
        policy[item.Id].CanRefill && StockIndex.Allowed(item,policy[item.Id].Quality);
}
