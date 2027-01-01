namespace CrossSort;

internal sealed record DepositPick(int Slot,SourceSlot Physical,Stack Item,int? Quantity=null,string? Target=null)
{
    public int Amount=>Quantity??Item.Count;
    public bool Partial=>Amount<Item.Count;
    public bool ValidAmount=>Amount>0 && Amount<=Item.Count && (!Partial || !Item.Unique);
    public static string SelectionLabel(int slots)=>slots==0?"本次入库":$"本次入库 {slots} 格";
    public static string Position(int slot)=>$"第 {slot/35+1} 页第 {slot%35+1} 格";
    public string Describe(string name,string destination)=>
        $"{Position(Slot)}    {name} {Item.Grade} ×{Amount}   →   {destination}"+
        (Partial?$"    背包留 {Item.Count-Amount}":"");
    public bool Matches(Stack? actual)=>actual is {Locked:false} && actual.Id==Item.Id &&
        actual.Hq==Item.Hq && actual.Count==Item.Count && actual.Unique==Item.Unique;
}
internal sealed record DepositStage(List<Transfer> Start,HashSet<Cell> Held,Dictionary<string,Stack?[]> BodyGoal);

internal static class Deposits
{
    // First simulate exact transfers. The regular allocator sees these stacks
    // as unavailable until all cross-store traffic has finished.
    internal static Plan Build(List<Store> scope,Options settings,Func<uint,string> name,
        IReadOnlyCollection<DepositPick> picks,IReadOnlyDictionary<Cell,Stack> delivered,
        Func<uint,ItemFacts>? facts=null,Stack?[]? original=null,Dictionary<uint,List<Formula>>? recipes=null,bool quick=false,
        QuickGoal? goal=null)
    {
        var before=scope.ToDictionary(s=>s.Key,s=>s.Slots);
        Plan Abort(string reason)=>new(before,["预览未应用，"+reason]);
        if(settings.TransitOnly)return Abort("背包只作中转，指定入库与背包整理已暂停。");
        var state=Schedule.Copy(before);
        var bag=state["bag"];
        var held=new HashSet<Cell>();
        var start=new List<Transfer>();
        foreach(var (cell,item) in delivered)
        {
            if(!state.TryGetValue(cell.Key,out var slots))return Abort("已入库物品的仓库不在范围内。");
            int i=slots[cell.Slot]==item && !held.Contains(cell)?cell.Slot:
                Enumerable.Range(0,slots.Length).FirstOrDefault(i=>slots[i]==item && !held.Contains(new(cell.Key,i)),-1);
            if(i<0)return Abort("无法确认已入库物品的位置。");
            held.Add(new(cell.Key,i));
        }
        var picked=picks.Select(p=>p.Slot).ToHashSet();
        if(picked.Count!=picks.Count)return Abort("重复的入库格位。");
        ShelfLayout? layout=null;
        // Reserve explicit destinations first. Keep each destination's moves together.
        foreach(var pick in picks.OrderBy(p=>p.Target==null).ThenBy(p=>p.Target,StringComparer.Ordinal)
            .ThenBy(p=>p.Partial).ThenBy(p=>p.Slot))
        {
            if((uint)pick.Slot>=bag.Length || !pick.Matches(bag[pick.Slot]))
                return Abort($"背包{DepositPick.Position(pick.Slot)}已变化，请重新标记。");
            if(!pick.ValidAmount)return Abort($"「{name(pick.Item.Id)}」的入库数量无效。");
            var source=bag[pick.Slot]!;
            var x=source with{Count=pick.Amount};
            var targets=settings.Destinations(x.Group).Concat(settings.Supplements(x,facts?.Invoke(x.Id))).Distinct().ToList();
            if(settings.HomeFor(x.Id) is {} home)targets.Insert(0,home);
            if(pick.Target==null && targets.Count==0 && settings.StorageMode==StorageMode.Smart)
                targets.AddRange((layout??=new ShelfLayout(settings,scope)).AutomaticOrder(x.Group));
            if(pick.Target is {} chosen)
            {
                if(chosen=="bag" || !state.ContainsKey(chosen))return Abort($"「{name(x.Id)}」指定的仓库未参与整理。");
                if(!settings.Accepts(x,chosen,facts?.Invoke(x.Id)))return Abort($"指定仓库不接收「{name(x.Id)}」，请检查不放入规则和只收指定组。");
                if(x.Unique && state[chosen].Any(y=>y?.Id==x.Id))return Abort($"指定仓库已有唯一物品「{name(x.Id)}」。");
            }
            var options=scope.Where(s=>s.Key!="bag" && (pick.Target==null || pick.Target==s.Key) &&
                    settings.Accepts(x,s.Key,facts?.Invoke(x.Id)) &&
                    (!x.Unique || !state[s.Key].Any(y=>y?.Id==x.Id)))
                .OrderBy(s=>targets.Contains(s.Key)?targets.IndexOf(s.Key):int.MaxValue).ThenBy(s=>s.Key=="bird")
                .ThenByDescending(s=>state[s.Key].Any(y=>y?.Id==x.Id && y.Hq==x.Hq)).ToArray();
            Cell? to=null;
            foreach(var s in options)
            {
                var slots=state[s.Key];
                int i=quick?-1:Array.FindIndex(slots,y=>y==null);
                if(i<0 && !x.Unique)
                    i=Array.FindIndex(slots,y=>y is {Locked:false} && Transfer.SameKind(x,y) && y.Count+x.Count<=x.Limit);
                if(i<0 && quick)i=Array.IndexOf(slots,null);
                if(i>=0){to=new(s.Key,i);break;}
            }
            // If all eligible stores are full, borrow one free bag cell for a
            // movable ordinary stack, then let the normal planner place it.
            int free=Array.FindIndex(bag,y=>y==null);
            if(!quick && to==null && pick.Target==null && free>=0 && (!pick.Partial || bag.Count(y=>y==null)>=2))
            foreach(var s in options)
            {
                var slots=state[s.Key];
                int i=Enumerable.Range(0,slots.Length).FirstOrDefault(i=>slots[i] is {Locked:false,Unique:false} other &&
                    other.Id!=x.Id && !held.Contains(new(s.Key,i)) && !settings.Rules.ContainsKey(other.Id),-1);
                if(i<0)continue;
                to=new(s.Key,i);
                var take=new Transfer(to.Value,new("bag",free),slots[i]!,null){Preparation=true};
                take.Apply(state);start.Add(take);break;
            }
            if(to is not {} dest)return Abort(pick.Target!=null?$"指定仓库空间不足，无法存入「{name(x.Id)}」×{x.Count}，请减少数量或更换仓库。":
                $"「{name(x.Id)}」×{x.Count} 无法全部存入，请增加仓库或腾出中转格。");
            var from=new Cell("bag",pick.Slot);
            if(pick.Partial)
            {
                int scratch=Array.IndexOf(bag,null);
                if(scratch<0)return Abort($"拆分「{name(x.Id)}」需要 1 个背包空格。");
                var split=new Transfer(from,new("bag",scratch),source,null,pick.Amount){SplitSource=pick};
                split.Apply(state);start.Add(split);
                held.Add(from);from=split.To;
            }
            var move=new Transfer(from,dest,x,state[dest.Key][dest.Slot]){Pick=pick};
            move.Apply(state);start.Add(move);held.Add(dest);
        }
        if(quick)return QuickStorage.Build(scope,settings,name,state,start,held,recipes,facts,goal);
        foreach(var c in held)state[c.Key][c.Slot]=state[c.Key][c.Slot]! with{Locked=true};
        var kept=held.Where(c=>c.Key=="bag").Select(c=>c.Slot).ToHashSet();
        var body=Planner.Build(scope.Select(s=>s with{Slots=state[s.Key]}).ToList(),settings,name,facts,original??before["bag"],recipes,kept);
        if(body.Warnings.Any(w=>w.StartsWith("预览未应用")))return body with{Result=before};
        var final=Schedule.Copy(body.Result);
        foreach(var c in held)final[c.Key][c.Slot]=final[c.Key][c.Slot]! with{Locked=false};
        foreach(string key in held.Select(c=>c.Key).Distinct())
        {
            if(key!="bag"){final[key]=Planner.Pack(key,final[key],settings,facts,null);continue;}
            var packed=Planner.BagOnly(final[key],settings,facts);
            if(packed.Warnings.Count!=0)return new(before,packed.Warnings);
            final[key]=packed.Result[key];
        }
        return new(final,body.Warnings){Deposits=new(start,held,body.Result),BagKeeps=body.BagKeeps,PartialSort=body.PartialSort,AutoHomes=body.AutoHomes};
    }
}

internal sealed partial class TransferPlanner
{
    private static Schedule BuildDeposits(List<Store> scope,Plan plan,DepositStage stage)
    {
        var original=scope.ToDictionary(s=>s.Key,s=>s.Slots);
        var state=Schedule.Copy(original);
        List<Batch> visits=[];
        void Append(string key,Transfer move)
        {
            if(visits.Count==0 || visits[^1].Key!=key)visits.Add(new(key,[]));
            visits[^1].Moves.Add(move);
        }
        int free=state[Bag].Count(x=>x==null);
        for(int i=0;i<stage.Start.Count;i++)
        {
            var step=stage.Start[i];
            step.Apply(state);
            // A split and its deposit share one verified visit.
            Append(step.Remote??stage.Start[i+1].Remote!,step);
            free=Math.Min(free,state[Bag].Count(x=>x==null));
        }
        foreach(var c in stage.Held)state[c.Key][c.Slot]=state[c.Key][c.Slot]! with{Locked=true};
        var body=BuildCore(scope.Select(s=>s with{Slots=state[s.Key]}).ToList(),new(stage.BodyGoal,[]));
        foreach(var v in body.Visits)foreach(var move in v.Moves)Append(v.Key,move);
        var end=Schedule.Copy(stage.BodyGoal);
        foreach(var c in stage.Held)end[c.Key][c.Slot]=end[c.Key][c.Slot]! with{Locked=false};
        var pack=new TransferPlanner(end,plan.Result);
        foreach(var key in stage.Held.Select(c=>c.Key).Distinct())
        {
            pack.current=key;
            pack.Arrange(key);
        }
        foreach(var v in pack.visits)
        {
            if(v.Key==Bag)
            {
                // Bag-only moves can finish before leaving the last open warehouse.
                if(visits.Count==0)visits.Add(v);else visits[^1].Moves.AddRange(v.Moves);
                continue;
            }
            var last=visits.LastOrDefault(b=>b.Key==v.Key);
            if(last==null)visits.Add(v);else last.Moves.AddRange(v.Moves);
        }
        var replay=Schedule.Copy(original);
        foreach(var visit in visits)foreach(var step in visit.Moves)step.Apply(replay);
        if(plan.Result.Any(p=>!p.Value.SequenceEqual(replay[p.Key])))
            throw new InvalidOperationException("标记入库的执行结果与最终预览不一致。");
        return new(Schedule.Copy(original),Schedule.Copy(plan.Result),visits,Math.Min(free,body.MinimumFree)){HasDeposits=true};
    }
}
