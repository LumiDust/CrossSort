namespace CrossSort;

// Rehearse deposits first. Optional returns to the bag are limited to kit
// shortages. Only the player's own bag can be rearranged.
internal static class QuickStorage
{
    internal static Plan? LocalGoal(Store pack,Options rules,QuickGoal? goal)
    {
        if(goal is not {FreeSlots:>0} || rules.TransitOnly || pack.Key!="bag" || pack.Cached)return null;
        Dictionary<string,Stack?[]> state=new(){{"bag",pack.Slots.ToArray()}};
        List<Transfer> moves=[];
        MergeBag(state,moves,rules,goal.FreeSlots);
        return state["bag"].Count(x=>x==null)>=goal.FreeSlots?new(state,[]){Inbound=moves,Goal=goal}:null;
    }

    internal static Plan Build(List<Store> scope,Options rules,Func<uint,string> name,
        Dictionary<string,Stack?[]> state,List<Transfer> moves,HashSet<Cell> held,
        Dictionary<uint,List<Formula>>? recipes,Func<uint,ItemFacts>? facts,QuickGoal? goal=null)
    {
        if(goal is {OnlySpace:true} && (goal.Arrange || goal.Refill || goal.Returns!=null || held.Count!=0 || moves.Count!=0 || rules.TransitOnly))
            throw new InvalidOperationException("腾空背包不能同时执行其他整理操作。");
        var notes=new List<string>();
        var bag=state["bag"];
        var supplies=rules.Targets.Count==0?new SupplyTree():
            SupplyTree.Calculate(new StockIndex(scope,_=>true),rules,recipes??new());
        if(supplies.Error!="")return new(scope.ToDictionary(s=>s.Key,s=>s.Slots),["预览未应用，"+supplies.Error]);
        if(goal is {Returns:null} && held.Count==0)MergeBag(state,moves,rules,goal.FreeSlots>0?goal.FreeSlots:bag.Length);
        var amounts=ProtectedAmounts(bag,rules,held,supplies,goal,out var keeps);
        var plan=DepositAll(scope,rules,name,state,moves,held,facts,notes,supplies,amounts,goal);
        if(goal is {FreeSlots:>0} && bag.Count(x=>x==null)<goal.FreeSlots)
            notes.Insert(0,$"目标 {goal.FreeSlots} 格，预计可留 {bag.Count(x=>x==null)} 格。其余物品受保护或没有合适的仓位。");
        if(goal is {Returns:null})
        {
            HashSet<uint> allowed=[];
            if(goal.Refill)
            {
                var wanted=rules.KitBatch(supplies,facts).DirectNeeds();
                // Explicit deposits must not be undone by a withdrawal.
                foreach(var cell in held)
                    if(state[cell.Key][cell.Slot] is {} pinned)wanted.Needs.Remove(pinned.Id);
                if(wanted.Needs.Count>0)
                {
                    var after=scope.Select(s=>s with{Slots=state[s.Key]}).ToList();
                    var topup=Restock.Build(after,rules,wanted,name,goal.FreeSlots);
                    notes.AddRange(topup.Warnings);
                    allowed=wanted.Needs.Keys.ToHashSet();
                    plan=plan with{Result=topup.Result,KitPickups=allowed};
                }
            }
            if(goal.Arrange)
            {
                var pack=Planner.BagOnly(plan.Result["bag"],rules,facts);
                if(pack.Warnings.Count!=0)return new(scope.ToDictionary(s=>s.Key,s=>s.Slots),pack.Warnings);
                plan.Result["bag"]=pack.Result["bag"];
            }
        }
        return plan with {BagKeeps=keeps,Goal=goal};
    }

    private static void MergeBag(Dictionary<string,Stack?[]> state,List<Transfer> moves,Options rules,int target)
    {
        var bag=state["bag"];
        int missing=target-bag.Count(x=>x==null);
        if(missing<=0)return;
        var partial=Enumerable.Range(0,bag.Length).Where(i=>bag[i] is {Locked:false,Unique:false} x &&
            x.Count<x.Limit && rules.Rules.GetValueOrDefault(x.Id)?.Pin!=i).OrderBy(i=>bag[i]!.Count).ToArray();
        foreach(int i in partial)
        {
            if(bag[i] is not {} x)continue;
            int j=partial.Where(j=>i!=j && bag[j] is {} y && Transfer.SameKind(x,y) && x.Count+y.Count<=x.Limit)
                .OrderByDescending(j=>bag[j]!.Count).FirstOrDefault(-1);
            if(j<0)continue;
            var m=new Transfer(new("bag",i),new("bag",j),x,bag[j]);
            m.Apply(state);moves.Add(m);
            if(--missing==0)return;
        }
    }

    internal static int[] ProtectedAmounts(Stack?[] bag,Options rules,HashSet<Cell> held,SupplyTree supplies,QuickGoal? goal,out HashSet<(uint Id,bool Hq)> keeps)
    {
        if(goal?.Returns!=null)
            for(int i=0;i<bag.Length;i++)
                if(bag[i] is {} item && !goal.Allows(item))held.Add(new("bag",i));
        var amounts=Movable(bag,rules,held,supplies,goal?.Limits);
        var active=rules.BagGoals(bag);
        keeps=bag.Select((x,i)=>(x,i)).Where(p=>p.x is {Locked:false} item && amounts[p.i]<item.Count &&
            (rules.Rules.ContainsKey(item.Id) || supplies.Needs.ContainsKey(item.Id) || active.ContainsKey(item.Id)))
            .Select(p=>(p.x!.Id,p.x.Hq)).ToHashSet();
        if(goal!=null)
            for(int i=0;i<bag.Length;i++)
                if(bag[i] is {} x && (!goal.Allows(x) ||
                    rules.Rules.GetValueOrDefault(x.Id)?.Pin==i || goal.FreeSlots>0 && amounts[i]!=x.Count))
                    amounts[i]=0;
        return amounts;
    }

    internal static int[] Movable(Stack?[] bag,Options rules,HashSet<Cell> held,SupplyTree supplies,
        IReadOnlyDictionary<(uint,bool),ReturnLimit>? limits=null)
    {
        var amounts=new int[bag.Length];
        var active=rules.BagGoals(bag);
        foreach(var group in Enumerable.Range(0,bag.Length).Where(i=>bag[i] is {Locked:false}).GroupBy(i=>bag[i]!.Id))
        {
            uint id=group.Key;
            bool away=rules.NoBag.Contains(id);
            var keep=rules.Rules.GetValueOrDefault(id);
            if(!away && keep?.Amount==0)continue;
            var quality=keep?.Quality??Quality.Any;
            int need=away?0:Math.Max(keep?.Amount??0,supplies.Needs.GetValueOrDefault(id));
            // In a receipt-scoped return, count existing stock towards any-grade
            // demand before reserving additional items of the other grade.
            if(limits!=null && quality==Quality.Any && need>0)
            {
                var floor=new KitAmount(need);
                active[id]=active.TryGetValue(id,out var other)?other.Union(floor):floor;
                need=0;
            }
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
            if(limits!=null)ReturnLimit.Apply(limits,bag,amounts,group);
            if(!active.TryGetValue(id,out var goal))continue;
            int Total(bool hq)=>group.Where(i=>bag[i]!.Hq==hq).Sum(i=>bag[i]!.Count);
            int Free(bool hq)=>group.Where(i=>bag[i]!.Hq==hq).Sum(i=>amounts[i]);
            int ah=Total(true),an=Total(false),h=ah-Free(true),n=an-Free(false);
            var desired=goal.Reserve((ah,an),(h,n),
                limits==null && quality==Quality.Any && keep is not {Pin:>=0} && !group.Any(i=>held.Contains(new("bag",i))),quality);
            foreach(bool hq in new[]{true,false})
            {
                int extra=hq?desired.Hq-h:desired.Nq-n;
                if(extra<0)
                    foreach(int i in group.Where(i=>bag[i]!.Hq==hq))
                    {
                        int release=Math.Min(-extra,bag[i]!.Count-amounts[i]);
                        amounts[i]+=release;extra+=release;
                        if(extra==0)break;
                    }
                foreach(int i in group.Where(i=>bag[i]!.Hq==hq).OrderByDescending(i=>amounts[i]))
                {
                    if(extra<=0)break;
                    int take=Math.Min(extra,amounts[i]);amounts[i]-=take;extra-=take;
                }
            }
        }
        return amounts;
    }

    private static Plan DepositAll(List<Store> scope,Options rules,Func<uint,string> name,
        Dictionary<string,Stack?[]> state,List<Transfer> moves,HashSet<Cell> held,
        Func<uint,ItemFacts>? facts,List<string> notes,SupplyTree supplies,int[] amounts,QuickGoal? goal)
    {
        var bag=state["bag"];
        static int Rank(int index)=>index<0?int.MaxValue:index;
        var ordered=Enumerable.Range(0,bag.Length).Where(i=>amounts[i]>0)
            .OrderByDescending(i=>rules.NoBag.Contains(bag[i]!.Id))
            .ThenBy(i=>rules.PlacementRank(rules.PrimaryOf(bag[i]!.Group),bag[i]!.Group))
            .ThenBy(i=>amounts[i]<bag[i]!.Count).ToArray();
        var routing=new DestinationOrder(rules,scope.ToDictionary(s=>s.Key,s=>s.Slots),state,facts);
        foreach(int i in ordered)routing.Request(bag[i]!,amounts[i]);
        ShelfLayout? layout=null;
        bool freeing=goal is {FreeSlots:>0};
        // When several destinations are equally suitable, favour a single
        // visit that can cover other eligible stacks as well.
        var used=new HashSet<string>();
        var coverage=new Dictionary<string,int>();
        var matching=new HashSet<int>();
        var coveredBy=new Dictionary<int,List<string>>();
        if(freeing)
        {
            foreach(var store in scope.Where(s=>s.Key!="bag"))
            {
                int vacancies=store.Slots.Count(x=>x==null),score=0;
                foreach(int i in ordered)
                {
                    var x=bag[i]!;
                    if(!rules.Accepts(x,store.Key,facts?.Invoke(x.Id)))continue;
                    if(!x.Unique && store.Slots.Any(y=>y is {Locked:false} && Transfer.SameKind(x,y) && x.Count+y.Count<=x.Limit))
                    {
                        matching.Add(i);score++;
                        if(!coveredBy.TryGetValue(i,out var keys))coveredBy[i]=keys=[];
                        keys.Add(store.Key);
                    }
                    else if(vacancies>0){score++;vacancies--;}
                }
                coverage[store.Key]=score;
            }
            ordered=ordered.OrderByDescending(matching.Contains).ThenBy(i=>rules.Handy.Contains(bag[i]!.Id))
                .ThenByDescending(i=>coveredBy.TryGetValue(i,out var keys)?keys.Max(k=>coverage[k]):0).ToArray();
        }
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
            bool automatic=goal==null && home==null && targets.Count==0 && !away && !surplus;
            if(!away && rules.Destinations(item.Group).Any() && !targets.Any(state.ContainsKey))
            {
                notes.Add($"{name(item.Id)} 指定仓库未参与，留在背包。");return;
            }
            // Reuse the full sort's class order throughout this deposit. An
            // exact stack elsewhere is only a fallback once the primary cannot
            // take more. Legacy merge-only requests still require a matching stack.
            if(targets.Count==0 && rules.StorageMode==StorageMode.Smart)
                targets.AddRange((layout??=new ShelfLayout(rules,scope)).AutomaticOrder(item.Group));
            bool Same(Stack? x)=>x is {Locked:false,Unique:false} && Transfer.SameKind(item,x);
            var candidates=scope.Where(s=>s.Key!="bag" && rules.Accepts(item,s.Key,facts?.Invoke(item.Id)) &&
                    (!item.Unique || !state[s.Key].Any(x=>x?.Id==item.Id)))
                .Where(s=>!stopAtBag || targets.Contains(s.Key))
                .Where(s=>!automatic || state[s.Key].Any(Same))
                .OrderBy(s=>Rank(targets.IndexOf(s.Key)))
                .ThenByDescending(s=>freeing && state[s.Key].Any(x=>Same(x) && x!.Count+left<=item.Limit))
                .ThenByDescending(s=>freeing && used.Contains(s.Key))
                .ThenByDescending(s=>coverage.GetValueOrDefault(s.Key))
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
                        if(freeing)continue;
                        int empty=Array.IndexOf(bag,null);
                        if(empty<0){scratchNeeded=true;continue;}
                        var split=new Transfer(from,new("bag",empty),bag[i]!,null,amount);
                        split.Apply(state);moves.Add(split);from=split.To;
                    }
                    var move=new Transfer(from,new(store.Key,j),bag[from.Slot]!,slots[j]);
                    move.Apply(state);moves.Add(move);
                    used.Add(store.Key);
                    left-=amount;
                    if(left==0)return;
                }
            }
            if(scratchNeeded && !last){amounts[i]=left;retry.Add(i);return;}
            if(!automatic)notes.Add($"{name(item.Id)} {item.Grade} ×{left} 留在背包，"+
                (scratchNeeded?"拆分需要 1 个空格。":"没有可用仓位或已有唯一物品。"));
        }
        foreach(int i in ordered)
        {
            if(freeing && bag.Count(x=>x==null)>=goal!.FreeSlots)break;
            Deposit(i,false);
        }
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
            if(plan.Goal?.Allows(m.Item)==false)
                throw new InvalidOperationException("归还计划中包含清单以外的物品或品质。");
            bool localMerge=plan.Goal is {Returns:null} && m.Merging && m.To.Key=="bag";
            if(m.From.Key!="bag" || (m.Split>0
                ? m.To.Key!="bag" || i+1>=moves.Count || moves[i+1].From!=m.To || moves[i+1].Remote==null
                : m.To.Key=="bag" && !localMerge || m.Other!=null && !m.Merging))
                throw new InvalidOperationException("背包整理的存入阶段包含其他步骤。");
            var key=localMerge?"bag":m.Remote??moves[i+1].Remote!;
            if(visits.Count==0 || visits[^1].Key!=key)visits.Add(new(key,[]));
            visits[^1].Moves.Add(m);
        }
        if(plan.KitPickups!=null || plan.Goal?.Arrange==true)
        {
            var state=Schedule.Copy(before);
            foreach(var move in moves)move.Apply(state);
            var scope=state.Select(p=>new Store(p.Key,p.Key,p.Value,default)).ToList();
            var tail=TransferPlanner.Build(scope,new(plan.Result,[]));
            foreach(var visit in tail.Visits)
            {
                foreach(var m in visit.Moves)
                    if(!(m.Remote==null && plan.Goal?.Arrange==true) &&
                       (plan.KitPickups?.Contains(m.Item.Id)!=true || m.Other!=null && m.Other.Id!=m.Item.Id))
                        throw new InvalidOperationException("背包整理包含清单以外的取回操作。");
                visits.Add(visit);
            }
        }
        Schedule Replay(List<Batch> route)
        {
            var copy=Schedule.Copy(before);
            int free=copy["bag"].Count(x=>x==null);
            foreach(var visit in route)
            foreach(var step in visit.Moves)
            {
                step.Apply(copy);
                if(step.Split>0 || step.To.Key=="bag")free=Math.Min(free,copy["bag"].Count(x=>x==null));
            }
            if(copy.Any(p=>!p.Value.SequenceEqual(plan.Result[p.Key])))
                throw new InvalidOperationException("入库路径与预览不符。");
            return new(Schedule.Copy(before),copy,route,free)
                {Quick=true,Target=plan.Goal,HasDeposits=moves.Any(m=>m.Pick!=null)};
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
