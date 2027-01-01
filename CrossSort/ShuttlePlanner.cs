namespace CrossSort;

internal sealed partial class TransferPlanner
{
    // A receiver can be filled over several visits. Once started, it stays
    // at its warehouse until full; it is never put back on the pickup list.
    private sealed class Receiver(Stack target)
    {
        internal readonly Stack Target=target;
        internal int Need=target.Count;
        internal int Slot=-1;
    }

    private sealed class Stop
    {
        internal readonly string Key;
        internal readonly Stack?[] Slots;
        internal readonly List<int> Out;
        private readonly Dictionary<(uint,bool),List<Receiver>> incoming;
        internal int Holes;
        internal int Pending;
        internal bool Done=>Out.Count==0 && Pending==0;

        internal Stop(Work w,Stack?[] slots)
        {
            Key=w.Key;Slots=slots;Out=w.Out;
            Holes=slots.Count(x=>x==null);
            Pending=w.In.Count;
            incoming=w.In.GroupBy(x=>(x.Id,x.Hq)).ToDictionary(g=>g.Key,
                g=>g.OrderByDescending(x=>x.Count).Select(x=>new Receiver(x)).ToList());
            foreach(int i in Out.OrderByDescending(i=>slots[i]!.Count).ToArray())
            {
                var x=slots[i]!;
                if(x.Unique || x.Count==x.Limit || !incoming.TryGetValue((x.Id,x.Hq),out var rows))continue;
                var r=rows.FirstOrDefault(r=>r.Slot<0 && r.Need>x.Count);
                if(r==null)continue;
                r.Slot=i;r.Need-=x.Count;Out.Remove(i);
            }
        }

        internal bool Wants(Stack x)=>incoming.ContainsKey((x.Id,x.Hq));

        // Count the extra bag cells needed to make this delivery. A full
        // receiver warehouse needs one withdrawal first. A split needs a
        // second, independent cell. Direct top-ups need neither.
        internal Receiver? Fit(Stack item,int free,bool canWithdraw)
        {
            if(!incoming.TryGetValue((item.Id,item.Hq),out var rows))return null;
            Receiver? best=null;
            int score=int.MaxValue;
            foreach(var row in rows)
            {
                bool blocked=row.Slot<0 && Holes==0;
                if(blocked && (!canWithdraw || Out.Count==0))continue;
                bool split=item.Count>row.Need;
                if((blocked?1:0)+(split?1:0)>free)continue;
                int rank=(split?8:0)+(blocked?4:0)+(item.Count==row.Need?0:2)+(row.Slot<0?1:0);
                if(rank>=score)continue;
                best=row;score=rank;
                if(rank==0)break;
            }
            return best;
        }

        internal void Credit(Receiver row,int amount)
        {
            row.Need-=amount;
            if(row.Need!=0)return;
            var key=(row.Target.Id,row.Target.Hq);
            var rows=incoming[key];
            rows.Remove(row);
            if(rows.Count==0)incoming.Remove(key);
            Pending--;
        }
    }

    // A delivery can create its own landing by withdrawing the outgoing
    // stack from the exact destination. Only handle whole, exact receivers.
    private bool DeliverDirect(Stop stop)
    {
        int scratch=Empty(bag);
        for(int i=0;i<bag.Length;i++)
        {
            if(bag[i] is not {Locked:false} x ||
               stop.Fit(x,scratch<0?0:1,true) is not {Slot:<0} row || row.Target!=x)continue;
            int target=Landing(stop.Key,x);
            if(target<0)
            {
                if(scratch<0)continue;
                int index=stop.Out.FindIndex(slot=>goal[stop.Key][slot]==x);
                if(index<0)continue;
                target=stop.Out[index];
                Move(new(stop.Key,target),new(Bag,scratch));
                stop.Out.RemoveAt(index);
            }
            else stop.Holes--;
            Move(new(Bag,i),new(stop.Key,target));
            stop.Credit(row,x.Count);
            return true;
        }
        return false;
    }

    private bool Unload(Stop stop)
    {
        int free=Free(),from=-1;
        Receiver? selected=null;
        for(int i=0;i<bag.Length;i++)
        {
            if(bag[i] is not {Locked:false} x || stop.Fit(x,free,false) is not {} row)continue;
            if(selected!=null && x.Count>row.Need)continue;
            selected=row;from=i;
            if(x.Count<=row.Need)break;
        }
        if(selected==null)return false;
        if(selected.Slot<0)
        {
            int landing=Landing(stop.Key,selected.Target);
            selected.Slot=landing>=0?landing:StagingSlot(stop.Key,selected.Target);
            stop.Holes--;
        }
        if(bag[from]!.Count>selected.Need)
        {
            int scratch=Empty(bag);
            Move(new(Bag,from),new(Bag,scratch),selected.Need);
            from=scratch;
        }
        int count=bag[from]!.Count;
        Move(new(Bag,from),new(stop.Key,selected.Slot));
        stop.Credit(selected,count);
        return true;
    }

    // Prefer a single next destination, especially one that can also supply
    // the return trip. Pick the current warehouse's incoming slots first
    // within each load, so that later packing needs fewer local swaps.
    private void OrderLoads(Stop here,List<Stop> stops,bool returnFirst)
    {
        if(here.Out.Count<2)return;
        var cargo=bag.OfType<Stack>().Where(x=>!x.Locked).ToArray();
        int loadSize=Math.Min(Free()+cargo.Length,here.Out.Count);
        var targets=stops.Where(t=>!t.Done)
            .Select(t=>(Stop:t,Load:here.Out.Count(i=>t.Wants(here.Slots[i]!))+cargo.Count(t.Wants),
                Return:t.Out.Count(i=>here.Wants(t.Slots[i]!))))
            .Where(t=>t.Load>0)
            .OrderByDescending(t=>t.Stop==here)
            .ThenByDescending(t=>t.Stop.Holes>0 && t.Load>=loadSize)
            .ThenByDescending(t=>returnFirst?Math.Min(t.Load,t.Return):t.Load)
            .ThenByDescending(t=>t.Load).ThenByDescending(t=>t.Return)
            .Select(t=>t.Stop).ToArray();
        int Rank(int slot)
        {
            int i=Array.FindIndex(targets,t=>t.Wants(here.Slots[slot]!));
            // In full sorting, stacks staying with the player go last.
            return i<0?int.MaxValue:i;
        }
        var sorted=here.Out.OrderBy(Rank)
            .ThenByDescending(i=>goal[here.Key][i] is {} wanted && cargo.Contains(wanted)).ToList();
        here.Out.Clear();here.Out.AddRange(sorted);
    }

    private bool Load(Stop here,List<Stop> stops)
    {
        int free=Free();
        if(free==0 || here.Out.Count==0)return false;
        int index=0;
        if(free<=2)
        {
            // Spend the last hole only when some delivery can immediately
            // progress. Taking a stack here also creates a local landing.
            here.Holes++;
            var cargo=bag.OfType<Stack>().Where(x=>!x.Locked).ToArray();
            // A single easy delivery must not strand a larger load headed
            // for a full warehouse. Keep the hole to unlock that load.
            bool Progress(Stop t)=>cargo.Any(x=>t.Fit(x,free-1,true)!=null);
            if(!Progress(here))
            {
                int largest=stops.Max(t=>cargo.Count(t.Wants));
                if(!stops.Any(t=>cargo.Count(t.Wants)>=largest && Progress(t)))
                {
                    index=here.Out.FindIndex(i=>stops.Any(t=>t.Fit(here.Slots[i]!,free-1,true)!=null &&
                        (t==here || cargo.Count(t.Wants)+1>=largest)));
                }
            }
            here.Holes--;
            if(index<0)return false;
        }
        int slot=here.Out[index];
        Move(new(here.Key,slot),new(Bag,Empty(bag)));
        here.Out.RemoveAt(index);here.Holes++;
        return true;
    }

    private enum ShuttleOrder { LargestLoad, ReturnLoad, FinishReceivers, CollectFirst }

    // Leave already satisfied bag stacks alone during cross-store transfers.
    // Transit-only snapshots also carry immutable locks on all original items.
    // In a full sort Finish can use the remaining stock to pack the bag last.
    private bool Shuttle(string seed,ShuttleOrder order,int ceiling)
    {
        bool finishFirst=order is ShuttleOrder.FinishReceivers or ShuttleOrder.CollectFirst;
        bool returnFirst=order is ShuttleOrder.ReturnLoad or ShuttleOrder.FinishReceivers;
        var spare=new Work(Bag,bag,goal[Bag]).Out.ToHashSet();
        var held=new Dictionary<int,Stack>();
        for(int i=0;i<bag.Length;i++)
        {
            if(bag[i] is not {Locked:false} x || spare.Contains(i))continue;
            held[i]=x;bag[i]=x with{Locked=true};
        }
        var work=state.Keys.Where(k=>k!=Bag).Select(k=>new Work(k,state[k],goal[k])).ToList();
        var stops=work.Select(w=>new Stop(w,state[w.Key])).Where(s=>!s.Done).ToList();
        // A large distributor may be outside the first five roster rows.
        if(finishFirst && seed=="")seed=stops.MaxBy(s=>s.Out.Count)?.Key??"";
        var done=new HashSet<string>();
        int opens=0;
        while(stops.Count!=0)
        {
            int free=Free();
            var cargo=bag.OfType<Stack>().Where(x=>!x.Locked).ToArray();
            var next=stops.Where(s=>s.Key!=current)
                .Select(s=>(Stop:s,CanStore:cargo.Count(x=>s.Fit(x,free,true)!=null)))
                .Where(p=>p.CanStore>0 || free>0 && p.Stop.Out.Count>0)
                // Deliver complete loads before going back to a distributor
                // with just one of its returns. Keep the old greedy trial too.
                .OrderByDescending(p=>finishFirst && p.CanStore>0 && p.CanStore>=p.Stop.Pending &&
                    p.Stop.Out.Count<=free+p.CanStore)
                .ThenByDescending(p=>order==ShuttleOrder.CollectFirst && free>p.Stop.Out.Count && p.Stop.Out.Count!=0 &&
                    p.CanStore==0)
                .ThenByDescending(p=>p.CanStore)
                .ThenByDescending(p=>p.Stop.Key==seed)
                .ThenByDescending(p=>Math.Min(free+p.CanStore,p.Stop.Out.Count))
                .ThenByDescending(p=>p.Stop.Out.Count)
                .Select(p=>p.Stop).FirstOrDefault();
            if(next==null)return false;
            seed="";
            current=next.Key;
            if(current!="bird" && ++opens>ceiling)return false;
            OrderLoads(next,stops,returnFirst);
            int initial=next.Out.Count;
            bool delivered=false;
            // Either consume a source slot permanently or deliver quantity
            // to a final receiver. No withdrawal from these receivers.
            while(true)
            {
                if((finishFirst && DeliverDirect(next)) || Unload(next)){delivered=true;continue;}
                if(!Load(next,stops))break;
            }
            if(!delivered && initial==next.Out.Count)return false;
            if(next.Done){Arrange(current);done.Add(current);stops.Remove(next);}
        }
        foreach(var (i,item) in held)bag[i]=item;
        Finish(work,done);
        return true;
    }

    private static TransferPlanner? TryShuttles(Dictionary<string,Stack?[]> before,
        Dictionary<string,Stack?[]> goal,TransferPlanner? best)
    {
        var active=before.Keys.Where(k=>k!=Bag && !before[k].SequenceEqual(goal[k])).ToArray();
        int floor=active.Count(k=>k!="bird");
        if(active.Length==0 || best!=null && best.VisitCost().Retainers==floor && best.visits.Count==active.Length)
            return best;
        // Bound the two additional trials regardless of the roster size.
        var seeds=from mode in new[]{ShuttleOrder.LargestLoad,ShuttleOrder.ReturnLoad}
                  from key in active.Take(5) select (key,mode);
        var trials=seeds.Append(("",ShuttleOrder.FinishReceivers))
            .Append((best?.visits.FirstOrDefault()?.Key??active[0],ShuttleOrder.CollectFirst));
        foreach(var (first,order) in trials)
        {
            var attempt=new TransferPlanner(before,goal){direct=true};
            try
            {
                if(!attempt.Shuttle(first,order,best?.VisitCost().Retainers??int.MaxValue))continue;
            }
            catch(InvalidOperationException){continue;}
            if(best!=null && attempt.VisitCost().CompareTo(best.VisitCost())>=0)continue;
            best=attempt;
            if(best.VisitCost().Retainers==floor && best.visits.Count==active.Length)return best;
        }
        return best;
    }
}
