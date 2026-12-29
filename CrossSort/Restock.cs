namespace CrossSort;

// Quick pickup is an increment of one grade. Convert it once to a fixed
// destination total, so retries cannot add the requested quantity twice.
internal sealed record QuickQuote(uint Id,bool Hq,int Before,int Available,int Room,string Sources,bool Cached)
{
    internal int Maximum=>Math.Min(Available,Room);
    internal string Grade=>Hq?"HQ":"NQ";
    internal int Count(Store bag)=>bag.Slots.OfType<Stack>().Where(x=>!x.Locked && x.Id==Id && x.Hq==Hq).Sum(x=>x.Count);
    internal StockIpc.Goal Goal(int quantity)
    {
        if(quantity<1 || quantity>Maximum)throw new ArgumentOutOfRangeException(nameof(quantity));
        int target=checked(Before+quantity);
        return new(Id,target){Exact=new(Hq?target:0,Hq?0:target,0,0)};
    }
    internal static QuickQuote Read(Stack item,Store bag,IEnumerable<Store> included,Options options)
    {
        var rule=options.Rules.GetValueOrDefault(item.Id)??new();
        bool Match(Stack x)=>!x.Locked && Transfer.SameKind(x,item);
        var sources=included.Where(s=>s.Key!="bag").Select(s=>(s.Name,s.Cached,
            Count:s.Slots.OfType<Stack>().Where(Match).Sum(x=>x.Count))).Where(s=>s.Count>0).ToArray();
        int before=bag.Slots.OfType<Stack>().Where(Match).Sum(x=>x.Count);
        int room=0;
        if(options.CanRefill(item.Id) && StockIndex.Allowed(item,rule.Quality) && !item.Locked &&
           !bag.Cached && bag.Key=="bag" && !(item.Unique && bag.Slots.Any(x=>x?.Id==item.Id)))
        {
            var pins=options.Rules.Values.Where(r=>r.Pin>=0).Select(r=>r.Pin).ToHashSet();
            for(int i=0;i<bag.Slots.Length;i++)
            {
                if(bag.Slots[i] is {} x)
                {
                    if(Match(x))room+=Math.Max(0,item.Limit-x.Count);
                }
                else if(i==rule.Pin || !pins.Contains(i))room+=item.Limit;
            }
            if(item.Unique)room=Math.Min(room,1);
        }
        return new(item.Id,item.Hq,before,sources.Sum(s=>s.Count),room,
            string.Join("　",sources.Select(s=>$"{(s.Name=="陆行鸟鞍囊"?"鸟包":s.Name)} ×{s.Count}")),sources.Any(s=>s.Cached));
    }
}

internal sealed class QuickPickup(QuickQuote nq,QuickQuote hq,bool preferHq,bool returnClosed)
{
    internal readonly QuickQuote Nq=nq,Hq=hq;
    internal int? HistoryLimit {get;private init;}
    internal static QuickPickup? FromHistory(QuickQuote quote,int amount,bool closed)
    {
        if(amount<=0 || quote.Maximum<=0)return null;
        var capped=quote with{Room=Math.Min(quote.Room,amount)};
        var other=quote with{Hq=!quote.Hq,Room=0,Available=0};
        return new(quote.Hq?other:capped,quote.Hq?capped:other,quote.Hq,closed)
            {Quantity=capped.Maximum,HistoryLimit=amount};
    }
    internal readonly bool ReturnClosed=returnClosed;
    internal bool High=preferHq?hq.Maximum>0:nq.Maximum==0 && hq.Maximum>0;
    internal QuickQuote Selected=>High?Hq:Nq;
    internal int Quantity=1;
}

internal readonly record struct MaterialMix(int RequiredHQ,int RequiredNQ,int PreferHQ,int PreferNQ)
{
    internal int AnyFloor {get;init;}
}
internal static class Restock
{
    internal readonly record struct Demand(int Bag,int Nq,int Hq,int Short)
    {
        public int Take=>Nq+Hq;
    }

    internal static Demand Count(StockIndex stock,Options options,uint id,int quantity,MaterialMix? mix=null)
    {
        var rule=options.Rules.GetValueOrDefault(id)??new();
        int bag=stock.Stock(id,rule,true);
        if(mix is {} quality)
        {
            int Available(bool hq,bool local)=>stock.Find(id).Where(x=>x.Included && !x.Item.Locked && x.Item.Hq==hq &&
                (x.Store.Key=="bag")==local && StockIndex.Allowed(x.Item,rule.Quality)).Sum(x=>x.Item.Count);
            int h=Available(true,true),n=Available(false,true);
            int needH=Math.Max(0,quality.RequiredHQ-h),needN=Math.Max(0,quality.RequiredNQ-n);
            int limit=!options.CanRefill(id)?0:stock.Find(id).Any(x=>x.Item.Unique)
                ?stock.Find(id).Any(x=>x.Store.Key=="bag")?0:1:int.MaxValue;
            int remoteH=Math.Min(limit,Available(true,false)),remoteN=Math.Min(limit,Available(false,false));
            int takeH=Math.Min(remoteH,needH),takeN=Math.Min(Math.Min(remoteN,limit-takeH),needN);
            int flexible=Math.Max(0,Math.Max(quantity-bag-needH-needN,quality.AnyFloor-bag-takeH-takeN));
            int extra=Math.Min(flexible,limit-takeH-takeN);
            int prefer=rule.Quality==Quality.HqFirst?extra:rule.Quality==Quality.NqFirst?0:
                Math.Clamp(quality.PreferHQ-Math.Max(0,h-quality.RequiredHQ),0,extra);
            int addH=Math.Min(remoteH-takeH,prefer);
            int addN=Math.Min(remoteN-takeN,extra-addH);
            takeH+=Math.Min(remoteH-takeH,extra-addN);takeN+=addN;
            int missingGrade=Math.Max(0,needH-takeH)+Math.Max(0,needN-takeN);
            return new(bag,takeN,takeH,Math.Max(missingGrade,quantity-bag-takeH-takeN));
        }
        int left=Math.Max(0,quantity-bag);
        if(left==0 || !options.CanRefill(id))return new(bag,0,0,left);
        var rows=stock.Find(id).ToArray();
        bool unique=rows.Any(x=>x.Item.Unique);
        int budget=unique?(rows.Any(x=>x.Store.Key=="bag")?0:1):left;
        bool first=rule.Quality is Quality.HqFirst or Quality.HqOnly ||
            rule.Quality==Quality.Any && rows.FirstOrDefault(x=>x.Store.Key=="bag" && !x.Item.Locked)?.Item.Hq==true;
        int Take(bool hq)
        {
            int n=Math.Min(budget,rows.Where(x=>x.Included && x.Store.Key!="bag" && x.Item.Hq==hq &&
                !x.Item.Locked && StockIndex.Allowed(x.Item,rule.Quality)).Sum(x=>x.Item.Count));
            budget-=n;left-=n;return n;
        }
        int a=Take(first),b=Take(!first);
        return new(bag,first?b:a,first?a:b,left);
    }

    // The only output from a cache lookup is a set of warehouse IDs. No
    // cached slot, count or distribution is copied into an executable plan.
    internal static HashSet<string> CheckSources(RecipeBatch batch,Options options,
        Store bag,IEnumerable<Store> hints,IReadOnlyDictionary<string,Store> verified,
        HashSet<string> available,Dictionary<uint,int>? initialShort=null)
    {
        verified=InventoryScope.VerifiedSources(verified,available);
        var candidates=hints.Where(s=>available.Contains(s.Key) && !verified.ContainsKey(s.Key)).ToList();
        var known=new StockIndex(verified.Values.Concat(candidates).Prepend(bag),_=>true);
        var request=new Dictionary<(uint Id,bool Hq),int>();
        bool shortfall=false,unexpected=false;
        foreach(var (id,n) in batch.DirectNeeds().Needs)
        {
            var demand=Count(known,options,id,n,batch.Mix?.GetValueOrDefault(id));
            if(verified.Count==0)initialShort?.TryAdd(id,demand.Short);
            if(demand.Short>0 && options.CanRefill(id))
            {
                shortfall=true;
                if(demand.Short>(initialShort?.GetValueOrDefault(id)??0))unexpected=true;
            }
            if(demand.Hq>0)request[(id,true)]=demand.Hq;
            if(demand.Nq>0)request[(id,false)]=demand.Nq;
        }
        var check=new HashSet<string>();
        void Cover(Store s)
        {
            foreach(var x in s.Slots.OfType<Stack>().Where(x=>!x.Locked))
            {
                var key=(x.Id,x.Hq);
                if(!request.TryGetValue(key,out int count))continue;
                if(count<=x.Count)request.Remove(key);else request[key]=count-x.Count;
            }
        }
        foreach(var s in verified.Values)Cover(s);
        while(request.Count>0 && candidates.Count>0)
        {
            var best=BestSource(candidates,request,batch.Withdrawal!=null);
            if(best==null)break;
            check.Add(best.Key);Cover(best);candidates.Remove(best);
        }
        if(shortfall)
        {
            // Check unknown stores for a gap. When a previously indicated
            // source comes up short, revisit the remaining hints at most once.
            var unseen=available.Where(k=>!verified.ContainsKey(k)).ToList();
            check.UnionWith(unseen.Where(k=>candidates.All(c=>c.Key!=k)));
            if(check.Count==0 && (unexpected || verified.Count==0))check.UnionWith(unseen);
        }
        return check;
    }

    private static Store? BestSource(IEnumerable<Store> stores,Dictionary<(uint Id,bool Hq),int> requests,bool quick)=>
        stores.Select(s=>(Store:s,Matches:s.Slots.OfType<Stack>()
            .Where(x=>!x.Locked && requests.ContainsKey((x.Id,x.Hq))).GroupBy(x=>(x.Id,x.Hq)).ToList()))
            .Where(s=>s.Matches.Count>0).OrderByDescending(s=>s.Matches.Count)
            .ThenByDescending(s=>s.Matches.Sum(g=>Math.Min(requests[g.Key],g.Sum(x=>x.Count))))
            .ThenByDescending(s=>quick && s.Store.Key=="bird")
            .Select(s=>s.Store).FirstOrDefault();

    internal static Plan Build(List<Store> scope,Options options,SupplyTree tree,Func<uint,string> name,
        int? previewWithReserve=null)
    {
        if(previewWithReserve==null && scope.Any(s=>s.Cached))throw new InvalidOperationException("补货前需要实读雇员库存。");
        return Allocate(scope,options,tree,name,previewWithReserve);
    }

    // Only the optional top-up after bag sorting accepts a partial pick.
    private static Plan Allocate(List<Store> scope,Options options,SupplyTree tree,Func<uint,string> name,
        int? previewWithReserve)
    {
        var before=scope.ToDictionary(x=>x.Key,x=>x.Slots);
        Plan Abort(string message)=>new(before,["预览未应用，"+message]);
        if(tree.Error!="")return Abort(tree.Error);
        if(tree.Withdrawal is {} pick && pick.Count(scope.Single(s=>s.Key=="bag"))<pick.Before)
            return Abort("背包中该品质的物品已减少，为避免超量取货，请重新选择数量。");
        var result=Schedule.Copy(before);
        var bag=result["bag"];
        List<string> warnings=[];
        var stock=new StockIndex(scope,_=>true);
        var requests=new Dictionary<(uint Id,bool Hq),int>();
        foreach(var (id,quantity) in tree.Needs)
        {
            var demand=Count(stock,options,id,quantity,tree.Mix?.GetValueOrDefault(id));
            if(demand.Hq>0)requests[(id,true)]=demand.Hq;
            if(demand.Nq>0)requests[(id,false)]=demand.Nq;
            if(demand.Short>0)warnings.Add($"{name(id)} 仍缺 {demand.Short} 个");
        }
        // Prefer one store covering many outstanding ingredients. Leave every
        // unrelated slot as read, including empty slots and fixed positions.
        if(tree.Approval is {} approved && !approved.Allows(scope,requests))
            return Abort("仓库范围、品质或取货数量超出试算，请重新核对清单。");
        var pins=options.Rules.Where(x=>x.Value.Pin>=0).Select(x=>x.Value.Pin).ToHashSet();
        var stores=scope.Where(s=>s.Key!="bag").ToList();
        while(stores.Count>0 && requests.Count>0)
        {
            var store=BestSource(stores,requests,tree.Withdrawal!=null);
            if(store==null)break;
            stores.Remove(store);
            var remote=result[store.Key];
            foreach(var group in store.Slots.OfType<Stack>().Where(x=>!x.Locked &&
                requests.ContainsKey((x.Id,x.Hq))).GroupBy(x=>(x.Id,x.Hq)))
            {
                int left=requests[group.Key];
                foreach(int i in Enumerable.Range(0,remote.Length).Where(i=>remote[i] is {Locked:false} x &&
                    (x.Id,x.Hq)==group.Key).OrderByDescending(i=>remote[i]!.Count==left).ThenByDescending(i=>remote[i]!.Count))
                {
                    var item=remote[i]!;
                    int take=Math.Min(item.Count,left),remaining=take;
                    int pin=options.Rules.GetValueOrDefault(item.Id)?.Pin??-1;
                    var slots=Enumerable.Range(0,bag.Length).Where(j=>bag[j] is {Locked:false} x &&
                        Transfer.SameKind(item,x) && x.Count<x.Limit)
                        .Concat(Enumerable.Range(0,bag.Length).Where(j=>bag[j]==null && (!pins.Contains(j) || j==pin))
                        .OrderByDescending(j=>j==pin));
                    foreach(int j in slots)
                    {
                        if(previewWithReserve is {} reserve && bag[j]==null && bag.Count(x=>x==null)<=reserve)break;
                        int old=bag[j]?.Count??0;
                        int add=Math.Min(remaining,item.Limit-old);
                        bag[j]=item with{Count=old+add};
                        remaining-=add;
                        if(remaining==0)break;
                    }
                    if(previewWithReserve!=null)take-=remaining;
                    else if(remaining!=0)return Abort(!before["bag"].Contains(null)
                        ?"背包已满，请先腾出空格再取货。":"背包可用空位不足，请先腾出空格或检查固定格位。");
                    remote[i]=take==item.Count?null:item with{Count=item.Count-take};
                    left-=take;
                    if(left==0)break;
                }
                if(left==0)requests.Remove(group.Key);else requests[group.Key]=left;
            }
        }
        if(tree.Approval is {Reserve:>0} approval && bag.Count(x=>x==null)<approval.Reserve)
            return Abort("补齐后达不到组合预留空格，请先整理背包。");
        if(requests.Count>0 && previewWithReserve==null)return Abort("库存不足以完成取料计划。");
        foreach(var (kind,n) in requests)warnings.Add($"{name(kind.Id)} 空格不足，暂缓补充 {n} 个。");
        return new(result,warnings);
    }

    internal static void Validate(Schedule path,HashSet<uint> allowed)
    {
        if(path.Visits.SelectMany(v=>v.Moves).Any(m=>!allowed.Contains(m.Item.Id) ||
            m.Other!=null && !allowed.Contains(m.Other.Id)))
            throw new InvalidOperationException("取料需要移动清单外的物品，请先腾出背包中转格。");
    }

    // Preview and live pickups have the same source selection, rehearsal and item fence.
    // A forecast may use prepared caches, but its steps never authorize a live move.
    private static Schedule Route(List<Store> scope,Plan plan,SupplyTree tree,bool forecast)
    {
        if(plan.Warnings.FirstOrDefault() is {} issue && issue.StartsWith("预览未应用"))
            throw new InvalidOperationException(issue);
        var visits=scope.Where(s=>s.Key=="bag" || !s.Slots.SequenceEqual(plan.Result[s.Key])).ToList();
        var target=new Plan(visits.ToDictionary(s=>s.Key,s=>plan.Result[s.Key]),plan.Warnings);
        var path=forecast?TransferPlanner.Forecast(visits,target):TransferPlanner.Build(visits,target);
        Validate(path,tree.Needs.Keys.ToHashSet());
        return path;
    }

    internal static (Plan Plan,int? Peak,string Issue) Rehearse(List<Store> scope,Options options,
        SupplyTree tree,Func<uint,string> name,int reserve=0)
    {
        var plan=Allocate(scope,options,tree,name,null);
        int free=scope.Single(s=>s.Key=="bag").Slots.Count(x=>x==null);
        // A rejected stage cannot contribute stock, reduce its shortfall or
        // consume slots. Earlier successful stages remain in the input scope.
        (Plan,int?,string) Blocked(string reason,int? peak=null)=>
            (new(scope.ToDictionary(s=>s.Key,s=>s.Slots),[reason]),peak,reason);
        try
        {
            var path=Route(scope,plan,tree,true);
            int after=plan.Result["bag"].Count(x=>x==null);
            if(after<reserve)
                return Blocked($"组合要求预留 {reserve} 格，按计划将只剩 {after} 格，请再腾出 {reserve-after} 格或调整预留。",free-path.MinimumFree);
            return (plan,free-path.MinimumFree,"");
        }
        catch(TransferPlanner.TransitSpaceException ex)
        {
            // Probe scratch cells only for the message. Keep the real bag and the
            // requested final layout intact, even when a larger trial succeeds.
            int room=140-free;
            for(int extra=1;extra<=room;extra=Math.Min(room,extra*2))
            {
                Stack?[] Pad(Stack?[] cells)=>[..cells,..new Stack?[extra]];
                var probe=scope.Select(s=>s.Key=="bag"?s with{Slots=Pad(s.Slots)}:s).ToList();
                var target=new Dictionary<string,Stack?[]>(plan.Result){["bag"]=Pad(plan.Result["bag"])};
                try
                {
                    var path=Route(probe,plan with{Result=target},tree,true);
                    int peak=free+extra-path.MinimumFree;
                    if(peak<=free)break;
                    return Blocked($"中转需要 {peak} 格，当前空 {free} 格，请再腾出 {peak-free} 格。",peak);
                }
                catch(TransferPlanner.TransitSpaceException) when(extra<room){continue;}
                catch(InvalidOperationException){break;}
            }
            return Blocked(ex.Message);
        }
        catch(InvalidOperationException ex){return Blocked(ex.Message);}
    }

    // Grade minima may overlap a separate any-grade floor. A blocked
    // withdrawal cannot simply be added back to the remaining grade deficit.
    internal static Dictionary<uint,int> ProjectedGaps(Plan plan,Options options,SupplyTree tree)
    {
        var bag=new StockIndex([new Store("bag","背包",plan.Result["bag"],default)],_=>true);
        return tree.Needs.ToDictionary(p=>p.Key,p=>Count(bag,options,p.Key,p.Value,
            tree.Mix?.GetValueOrDefault(p.Key)).Short);
    }

    internal static Schedule ForNotebook(List<Store> scope,Options options,RecipeBatch batch,
        Func<uint,string> name,out List<string> warnings)
    {
        var tree=batch.DirectNeeds();
        var plan=Build(scope,options,tree,name);
        warnings=plan.Warnings;
        return Route(scope,plan,tree,false);
    }
}
