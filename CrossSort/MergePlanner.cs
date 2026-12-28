namespace CrossSort;

internal readonly record struct MergeKey(uint Id,bool Hq)
{
    public string Grade=>Hq?"HQ":"NQ";
}

internal sealed record MergePlan(Dictionary<MergeKey,string> Targets,Dictionary<int,Stack> Reserve,
    List<Batch> Visits,Dictionary<MergeKey,int> Savings)
{
    internal Dictionary<MergeKey,string> Skipped {get;}=new();
}

// A merge is a separate transaction. Only the selected partial stacks and
// empty scratch cells participate. Never pass its goal to the general packer.
internal static class MergePlanner
{
    private const string Bag="bag";
    internal const string Auto="auto";
    private sealed record Part(Cell Cell,Stack Item,int Amount);
    internal static Plan Build(List<Store> scope,IReadOnlyDictionary<MergeKey,string> picks,
        Options rules,SupplyTree supplies,IEnumerable<int> marked,Func<uint,string> name)
    {
        var bag=scope.Single(s=>s.Key==Bag).Slots;
        if(rules.TransitOnly)
            return Allocate(scope,picks,rules,[],name,false,new TransitBag(bag));
        if(supplies.Error!="")return new(scope.ToDictionary(s=>s.Key,s=>s.Slots),["预览未应用，"+supplies.Error]);
        var held=marked.Select(i=>new Cell(Bag,i)).ToHashSet();
        var movable=QuickStorage.Movable(bag,rules,held,supplies);
        var reserve=new Dictionary<int,Stack>();
        for(int i=0;i<bag.Length;i++)
        {
            if(bag[i] is not {} x || !picks.ContainsKey(new(x.Id,x.Hq)))continue;
            int keep=x.Count-movable[i];
            if(rules.Rules.GetValueOrDefault(x.Id)?.Pin==i)keep=x.Count;
            if(keep>0)reserve[i]=x with{Count=keep};
        }
        return Allocate(scope,picks,rules,reserve,name,false);
    }

    internal static Plan Resume(List<Store> scope,MergePlan prior,Options rules,Func<uint,string> name,TransitBag? transit=null)
    {
        if(transit!=null)return Allocate(scope,prior.Targets,rules,[],name,true,transit);
        var bag=scope.Single(s=>s.Key==Bag).Slots;
        foreach(var (i,x) in prior.Reserve)
            if(bag[i] is not {} live || !Transfer.SameKind(x,live) || live.Count<x.Count)
                throw new InvalidOperationException("背包保留格位变化，已停止合堆。");
        return Allocate(scope,prior.Targets,rules,prior.Reserve,name,true);
    }

    private static Plan Allocate(List<Store> scope,IReadOnlyDictionary<MergeKey,string> picks,Options rules,
        Dictionary<int,Stack> reserve,Func<uint,string> name,bool resume,TransitBag? transit=null)
    {
        var state=Schedule.Copy(scope.ToDictionary(s=>s.Key,s=>s.Slots));
        var bag=state[Bag];
        if(transit!=null)
        {
            transit.Check(bag);
            for(int i=0;i<bag.Length;i++)if(transit.Protected(i))reserve[i]=bag[i]!;
        }
        var parts=state.SelectMany(pair=>pair.Value.Select((x,i)=>(x,cell:new Cell(pair.Key,i))))
            .Where(p=>p.x is {Locked:false,Unique:false,Limit:>1} x && x.Count<x.Limit)
            .Select(p=>new Part(p.cell,p.x!,p.x!.Count-(p.cell.Key==Bag?reserve.GetValueOrDefault(p.cell.Slot)?.Count??0:0)))
            .Where(p=>p.Amount>0).ToLookup(p=>new MergeKey(p.Item.Id,p.Item.Hq));
        List<string> notes=[];
        var merge=new MergePlan(new(),reserve,[],new());
        var routing=new DestinationOrder(rules,scope.ToDictionary(s=>s.Key,s=>s.Slots),state,null);
        foreach(var key in picks.Keys)
            if(parts[key].FirstOrDefault() is {} part)routing.Request(part.Item,parts[key].Sum(p=>p.Amount));
        int cursor=0;
        foreach(var (key,chosen) in picks)
        {
            var rows=parts[key].ToArray();
            void Skip(string reason)
            {
                merge.Skipped[key]=reason;
                notes.Add($"{name(key.Id)} {key.Grade} · {reason}");
            }
            if(rows.Length==0){if(!resume)Skip("没有可移动的未满格");continue;}
            var item=rows[0].Item;
            int required=1+(rows.Sum(r=>r.Amount)-1)/item.Limit;
            int saving=rows.Count(r=>r.Amount==r.Item.Count)-required;
            // During recovery a source may already be in transit or a split
            // may already have landed. Finish the selected delivery even if
            // the last free slot was earned in a previous visit.
            if(!resume && saving<=0){Skip("保留常用、备料或受保护格位后无法省格");continue;}
            var routes=routing.For(item).ToList();
            if(rules.HomeFor(item.Id) is {} preferred)routes.Insert(0,preferred);
            var destinations=state.Keys.Where(k=>k!=Bag &&
                    rules.Accepts(item,k))
                .OrderBy(k=>routes.Contains(k)?routes.IndexOf(k):int.MaxValue)
                .ThenByDescending(k=>rows.Where(r=>r.Cell.Key==k).Sum(r=>r.Amount))
                .ThenBy(k=>k=="bird").ToList();
            bool localBag=transit==null && rows.All(p=>p.Cell.Key==Bag && p.Item.Count==p.Amount) && !rules.NoBag.Contains(key.Id);
            // Automatic merges include the capacity fallback of a full sort.
            // Never reverse a bag assignment just because another stack is larger.
            bool assignedBag=transit==null && rules.PrimaryOf(item.Group)==Bag &&
                !rules.NoBag.Contains(key.Id) && rules.HomeFor(key.Id)==null && !rules.Avoids(item.Group,Bag);
            if(assignedBag && (chosen==Auto || chosen==Bag))
            {
                // A quantity rule or reserved stack may limit what goes into
                // the bag. Don't silently turn it into an unlimited refill.
                if(!localBag && (rules.Rules.ContainsKey(key.Id) || reserve.Values.Any(s=>Transfer.SameKind(s,item))))
                {
                    if(resume)throw new InvalidOperationException("背包保留规则发生变化，已停止合堆。");
                    Skip("首选背包且有保留数量限制，保持原位");continue;
                }
                destinations=[Bag];
            }
            else if(localBag && !rules.ItemHomes.ContainsKey(item.Id))destinations.Insert(0,Bag);
            if(chosen!=Auto)
            {
                if(!destinations.Contains(chosen))
                {
                    if(resume)throw new InvalidOperationException("合堆目标不再可用，已停止。");
                    Skip("目标未参与或只收其他分类");continue;
                }
                destinations=[chosen];
            }
            string problem="目标仓位不足";
            bool applied=false;
            foreach(var target in destinations)
            {
                var existing=rows.Where(p=>p.Cell.Key==target).OrderByDescending(p=>p.Amount).ToArray();
                var receivers=existing.Take(required).Select(p=>p.Cell).ToList();
                for(int j=0;j<state[target].Length && receivers.Count<required;j++)
                    if(state[target][j]==null)receivers.Add(new(target,j));
                if(receivers.Count<required)continue;
                var donors=rows.Where(p=>!receivers.Contains(p.Cell))
                    .OrderBy(p=>p.Cell.Key==Bag?0:p.Cell.Key==target?1:2)
                    .ThenBy(p=>p.Cell.Key).ThenBy(p=>p.Amount).ToArray();
                if(donors.Length==0 && resume && rows.All(r=>r.Cell.Key==target)){applied=true;break;}
                var steps=new List<Transfer>();
                Stack? At(Cell c)=>state[c.Key][c.Slot];
                void Move(Cell from,Cell to,int amount=0)
                {
                    var m=new Transfer(from,to,At(from)!,At(to),amount);
                    m.Apply(state);steps.Add(m);
                }
                Cell? Scratch()
                {
                    for(int i=0;i<bag.Length;i++)
                    {
                        int slot=cursor++%bag.Length;
                        if(bag[slot]==null)return new(Bag,slot);
                    }
                    return null;
                }
                bool TryMove()
                {
                    foreach(var donor in donors)
                    {
                        var from=donor.Cell;
                        int left=donor.Amount;
                        while(left>0)
                        {
                            int Room(Cell c)=>item.Limit-(At(c)?.Count??0);
                            var to=receivers.Where(c=>Room(c)>0).OrderBy(c=>Room(c)>=left?0:1)
                                .ThenBy(c=>Room(c)).First();
                            int amount=Math.Min(left,Room(to));
                            if(from.Key!=Bag && (target!=Bag && from.Key!=target || amount<At(from)!.Count))
                            {
                                if(Scratch() is not {} tmp)return false;
                                Move(from,tmp);from=tmp;
                            }
                            var source=from;
                            if(amount<At(from)!.Count)
                            {
                                int free=Array.IndexOf(bag,null);
                                if(free<0)return false;
                                source=new(Bag,free);Move(from,source,amount);
                            }
                            Move(source,to);
                            left-=amount;
                        }
                    }
                    return true;
                }
                if(!TryMove())
                {
                    foreach(var step in steps.AsEnumerable().Reverse())
                    {
                        state[step.From.Key][step.From.Slot]=step.Item;
                        state[step.To.Key][step.To.Slot]=step.Other;
                    }
                    problem="背包中转或拆分空格不足";continue;
                }
                merge.Targets[key]=target;merge.Savings[key]=saving;
                foreach(var step in steps)
                {
                    var visit=step.Remote??target;
                    if(merge.Visits.Count==0 || merge.Visits[^1].Key!=visit)merge.Visits.Add(new(visit,[]));
                    merge.Visits[^1].Moves.Add(step);
                }
                applied=true;break;
            }
            if(!applied)
            {
                if(resume)throw new InvalidOperationException($"{name(key.Id)} {key.Grade} · {problem}，已停止合堆。");
                Skip(problem);
            }
        }
        return new(state,notes){Merge=merge,Transit=transit};
    }

    // Fold independent visits together without moving a transfer ahead of a
    // prerequisite on either of its cells. Replay before exposing a schedule.
    internal static Schedule Replay(Dictionary<string,Stack?[]> before,Plan plan)
    {
        var merge=plan.Merge!;
        List<Batch> visits=[];
        var last=new Dictionary<Cell,int>();
        var stop=new Dictionary<string,int>();
        int splitBarrier=-1;
        foreach(var block in merge.Visits)
        foreach(var m in block.Moves)
        {
            if(!merge.Targets.TryGetValue(new(m.Item.Id,m.Item.Hq),out var target) ||
               m.Other!=null && !m.Merging || m.Remote!=null && m.Remote!=block.Key ||
               m.To.Key!=Bag && m.To.Key!=target || m.Item.Locked || m.Item.Unique || m.Item.Count>=m.Item.Limit)
                throw new InvalidOperationException("合堆路径超出所选物品、品质或目标。");
            int dependency=Math.Max(last.GetValueOrDefault(m.From,-1),last.GetValueOrDefault(m.To,-1));
            // SplitItem takes no target slot. Preserve its snapshot of free bag cells.
            dependency=Math.Max(dependency,m.Split>0?visits.Count-1:splitBarrier);
            int pos=stop.GetValueOrDefault(block.Key,-1);
            if(pos<0 || pos<dependency)
            {
                pos=visits.Count;visits.Add(new(block.Key,[]));stop[block.Key]=pos;
            }
            if(m.Split>0)splitBarrier=pos;
            visits[pos].Moves.Add(m);last[m.From]=last[m.To]=pos;
        }
        var check=Schedule.Copy(before);
        int free=check[Bag].Count(x=>x==null);
        foreach(var v in visits)
        foreach(var m in v.Moves)
        {
            m.Apply(check);
            free=Math.Min(free,check[Bag].Count(x=>x==null));
        }
        if(check.Any(p=>!p.Value.SequenceEqual(plan.Result[p.Key])))
            throw new InvalidOperationException("合堆演算与选中范围不符。");
        return new(Schedule.Copy(before),check,visits,free){Merge=merge};
    }
}
