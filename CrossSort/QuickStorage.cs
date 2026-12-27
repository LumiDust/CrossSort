namespace CrossSort;

// One-way deposits only. Never borrow space from an unrelated item, withdraw
// a shortfall or run the full packer during a quick pass.
internal static class QuickStorage
{
    internal static Plan Build(List<Store> scope,Options rules,Func<uint,string> name,
        Dictionary<string,Stack?[]> state,List<Transfer> moves,HashSet<Cell> held,
        Dictionary<uint,List<Formula>>? recipes,Func<uint,ItemFacts>? facts)
    {
        var notes=new List<string>();
        var bag=state["bag"];
        var supplies=rules.Targets.Count==0?new SupplyTree():
            SupplyTree.Calculate(new StockIndex(scope,_=>true),rules,recipes??new());
        if(supplies.Error!="")return new(scope.ToDictionary(s=>s.Key,s=>s.Slots),["预览未应用，"+supplies.Error]);
        var amounts=Movable(bag,rules,held,supplies);
        var keeps=bag.Select((x,i)=>(x,i)).Where(p=>p.x is {Locked:false} item && amounts[p.i]<item.Count &&
            (rules.Rules.ContainsKey(item.Id) || supplies.Needs.ContainsKey(item.Id)))
            .Select(p=>(p.x!.Id,p.x.Hq)).ToHashSet();
        return DepositAll(scope,rules,name,state,moves,held,facts,notes,supplies,amounts) with {BagKeeps=keeps};
    }

    internal static int[] Movable(Stack?[] bag,Options rules,HashSet<Cell> held,SupplyTree supplies)
    {
        var amounts=new int[bag.Length];
        foreach(var group in Enumerable.Range(0,bag.Length).Where(i=>bag[i] is {Locked:false}).GroupBy(i=>bag[i]!.Id))
        {
            uint id=group.Key;
            bool away=rules.NoBag.Contains(id);
            var keep=rules.Rules.GetValueOrDefault(id);
            if(!away && keep?.Amount==0)continue;
            var quality=keep?.Quality??Quality.Any;
            int need=away?0:Math.Max(keep?.Amount??0,supplies.Needs.GetValueOrDefault(id));
            bool hqFirst=quality==Quality.HqFirst || quality==Quality.Any && bag[group.First()]!.Hq;
            // Protecting a slot must not consume the quota ahead of the requested grade.
            bool preferGrade=quality is Quality.HqFirst or Quality.NqFirst;
            foreach(int i in group.OrderByDescending(i=>preferGrade && bag[i]!.Hq==hqFirst)
                .ThenByDescending(i=>held.Contains(new("bag",i)) || keep?.Pin==i)
                .ThenByDescending(i=>bag[i]!.Hq==hqFirst).ThenByDescending(i=>bag[i]!.Count))
            {
                var item=bag[i]!;
                int retained=StockIndex.Allowed(item,quality)?Math.Min(item.Count,need):0;
                need-=retained;
                if(held.Contains(new("bag",i)))continue;
                if(keep?.Pin==i && retained==0)continue;
                amounts[i]=item.Count-retained;
            }
        }
        return amounts;
    }

    private static Plan DepositAll(List<Store> scope,Options rules,Func<uint,string> name,
        Dictionary<string,Stack?[]> state,List<Transfer> moves,HashSet<Cell> held,
        Func<uint,ItemFacts>? facts,List<string> notes,SupplyTree supplies,int[] amounts)
    {
        var bag=state["bag"];
        static int Rank(int index)=>index<0?int.MaxValue:index;
        var ordered=Enumerable.Range(0,bag.Length).Where(i=>amounts[i]>0)
            .OrderByDescending(i=>rules.NoBag.Contains(bag[i]!.Id))
            .ThenBy(i=>Rank(rules.Priority.IndexOf(bag[i]!.Group)))
            .ThenBy(i=>amounts[i]<bag[i]!.Count).ToArray();
        var routing=new DestinationOrder(rules,scope.ToDictionary(s=>s.Key,s=>s.Slots),state,facts);
        foreach(int i in ordered)routing.Request(bag[i]!,amounts[i]);
        var retry=new List<int>();
        void Deposit(int i,bool last)
        {
            var item=bag[i]!;
            int left=amounts[i];
            bool away=rules.NoBag.Contains(item.Id);
            var targets=routing.For(item).ToList();
            var home=rules.ItemHomes.GetValueOrDefault(item.Id);
            if(!away && home!=null)targets.Insert(0,home);
            bool surplus=rules.Rules.ContainsKey(item.Id) || supplies.Needs.ContainsKey(item.Id);
            bool stopAtBag=!away && !surplus && targets.Contains("bag");
            if(stopAtBag)
            {
                targets=targets.TakeWhile(k=>k!="bag").ToList();
                if(targets.Count==0)return;
            }
            if(away && rules.NoBagTargets.TryGetValue(item.Id,out var specific))targets.Insert(0,specific);
            bool automatic=home==null && targets.Count==0 && !away && !surplus;
            if(!away && rules.Destinations(item.Group).Any() && !targets.Any(state.ContainsKey))
            {
                notes.Add($"{name(item.Id)} 指定仓库未参与，留在背包。");return;
            }
            bool Same(Stack? x)=>x is {Locked:false,Unique:false} && Transfer.SameKind(item,x);
            var candidates=scope.Where(s=>s.Key!="bag" && rules.Accepts(item,s.Key,facts?.Invoke(item.Id)) &&
                    (!item.Unique || !state[s.Key].Any(x=>x?.Id==item.Id)))
                .Where(s=>!stopAtBag || targets.Contains(s.Key))
                .Where(s=>!automatic || state[s.Key].Any(Same))
                .OrderBy(s=>Rank(targets.IndexOf(s.Key)))
                .ThenByDescending(s=>state[s.Key].Any(x=>Same(x) && x!.Count<item.Limit))
                .ThenByDescending(s=>state[s.Key].Any(Same)).ThenBy(s=>s.Key=="bird");
            bool scratchNeeded=false;
            foreach(var store in candidates)
            {
                var slots=state[store.Key];
                var choices=Enumerable.Range(0,slots.Length)
                    .Where(j=>!held.Contains(new(store.Key,j)) &&
                        (slots[j]==null && !automatic || !item.Unique && Same(slots[j]) && slots[j]!.Count<item.Limit))
                    .OrderBy(j=>slots[j]==null?2:slots[j]!.Count+left<=item.Limit?0:1).ToArray();
                foreach(int j in choices)
                {
                    var from=new Cell("bag",i);
                    int amount=Math.Min(left,item.Limit-(slots[j]?.Count??0));
                    if(amount<bag[i]!.Count)
                    {
                        int empty=Array.IndexOf(bag,null);
                        if(empty<0){scratchNeeded=true;continue;}
                        var split=new Transfer(from,new("bag",empty),bag[i]!,null,amount);
                        split.Apply(state);moves.Add(split);from=split.To;
                    }
                    var move=new Transfer(from,new(store.Key,j),bag[from.Slot]!,slots[j]);
                    move.Apply(state);moves.Add(move);
                    left-=amount;
                    if(left==0)return;
                }
            }
            if(scratchNeeded && !last){amounts[i]=left;retry.Add(i);return;}
            if(!automatic)notes.Add($"{name(item.Id)} {item.Grade} ×{left} 留在背包，"+
                (scratchNeeded?"拆分需要 1 个空格。":"没有可用仓位或已有唯一物品。"));
        }
        foreach(int i in ordered)Deposit(i,false);
        foreach(int i in retry)Deposit(i,true);
        return new(state,notes){Inbound=moves};
    }

    // Keep splits next to their delivery. A previously freed slot may be a
    // later split's scratch cell, so only accept a reordered path after replay.
    internal static Schedule ScheduleInbound(Dictionary<string,Stack?[]> before,Plan plan)
    {
        var moves=plan.Inbound!;
        List<Batch> visits=[];
        for(int i=0;i<moves.Count;i++)
        {
            var m=moves[i];
            if(m.From.Key!="bag" || (m.Split>0
                ? m.To.Key!="bag" || i+1>=moves.Count || moves[i+1].From!=m.To || moves[i+1].Remote==null
                : m.To.Key=="bag" || m.Other!=null && !m.Merging))
                throw new InvalidOperationException("仅存背包余量模式包含非存入步骤。");
            var key=m.Remote??moves[i+1].Remote!;
            if(visits.Count==0 || visits[^1].Key!=key)visits.Add(new(key,[]));
            visits[^1].Moves.Add(m);
        }
        Schedule Replay(List<Batch> route)
        {
            var copy=Schedule.Copy(before);
            int free=copy["bag"].Count(x=>x==null);
            foreach(var visit in route)
            foreach(var step in visit.Moves)
            {
                step.Apply(copy);
                if(step.Split>0)free=Math.Min(free,copy["bag"].Count(x=>x==null));
            }
            if(copy.Any(p=>!p.Value.SequenceEqual(plan.Result[p.Key])))
                throw new InvalidOperationException("入库路径与预览不符。");
            return new(Schedule.Copy(before),copy,route,free)
                {Quick=true,HasDeposits=moves.Any(m=>m.Pick!=null)};
        }
        var combined=visits.GroupBy(v=>v.Key).Select(g=>new Batch(g.Key,g.SelectMany(v=>v.Moves).ToList())).ToList();
        if(combined.Count<visits.Count)
        {
            try{return Replay(combined);}
            catch(InvalidOperationException){ /* Interdependent splits require original order. */ }
        }
        return Replay(visits);
    }
}

internal sealed record SpaceRow(uint Id,bool Hq,int Before,int Minimum,int After,string[] Locations)
{
    internal int Potential=>Before-Minimum;
    internal int Saved=>Before-After;
}
internal static class SpaceAnalysis
{
    internal static SpaceRow[] Analyze(List<Store> scope,Plan plan)
    {
        bool CountStore(string key)=>key!="bag" || plan.Transit==null;
        var after=plan.Result.Where(p=>CountStore(p.Key)).SelectMany(p=>p.Value).OfType<Stack>().CountBy(x=>(x.Id,x.Hq)).ToDictionary();
        return scope.Where(s=>CountStore(s.Key)).SelectMany(s=>s.Slots.OfType<Stack>().Select(x=>(s.Key,Item:x)))
            .GroupBy(p=>(p.Item.Id,p.Item.Hq)).Select(g=>{
                var first=g.First().Item;
                int total=g.Count();
                int min=first.Unique || first.Limit<=1?total:(int)((g.Sum(p=>(long)p.Item.Count)+first.Limit-1)/first.Limit);
                return new SpaceRow(first.Id,first.Hq,total,min,after.GetValueOrDefault(g.Key),
                    g.Select(p=>p.Key).Distinct().ToArray());
            }).Where(x=>x.Potential>0 || x.Saved!=0)
            .OrderByDescending(x=>x.Saved).ThenByDescending(x=>x.Potential).ThenBy(x=>x.Id).ToArray();
    }
}
