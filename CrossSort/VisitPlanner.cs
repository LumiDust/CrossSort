namespace CrossSort;

internal sealed partial class TransferPlanner
{
    // Cost is lexicographic: open retainers as few times as possible, avoid
    // extra window switches, then avoid concentrating revisits on one retainer.
    private (int Retainers,int Windows,int Peak,int Steps) VisitCost()
    {
        var keys=visits.Where(v=>v.Key is not ("bag" or "bird")).Select(v=>v.Key).ToArray();
        return (keys.Length,visits.Count,keys.CountBy(k=>k).Select(p=>p.Value).DefaultIfEmpty().Max(),
            visits.Sum(v=>v.Moves.Count));
    }

    private static TransferPlanner PreferFewerVisits(Dictionary<string,Stack?[]> before,
        Dictionary<string,Stack?[]> goal,TransferPlanner best)
    {
        var cost=best.VisitCost();
        var keys=best.visits.Select(v=>v.Key).Where(k=>k!=Bag).Distinct().ToArray();
        int floor=keys.Count(k=>k!="bird");
        if(cost.Retainers==floor && cost.Windows==keys.Length)return best;
        // Preserve working room for a withdrawal and a split when it was
        // available. Never require an extra free slot from the player.
        int reserve=Math.Min(2,best.minFree);
        foreach(bool avoidReturns in new[]{false,true})
        foreach(var seed in keys.Prepend(""))
        {
            var candidate=new TransferPlanner(before,goal){direct=true};
            try
            {
                if(!candidate.Consolidate(seed,reserve,cost.Retainers,avoidReturns))continue;
            }
            catch(InvalidOperationException){continue;} // Infeasible trial, never sent to the game.
            var score=candidate.VisitCost();
            if(score.CompareTo(cost)>=0 || candidate.minFree<reserve)continue;
            best=candidate;cost=score;
            if(cost.Retainers==floor && cost.Windows==keys.Length)return best;
        }
        return best;
    }

    // A visit owns both directions. Intake can immediately pay for more
    // withdrawals, including when a retainer has no empty cells at all.
    private bool Consolidate(string seed,int reserve,int ceiling,bool avoidReturns)
    {
        var all=state.Keys.Where(k=>k!=Bag).Select(k=>new Work(k,state[k],goal[k])).ToList();
        var pending=all.Where(w=>w.In.Count+w.Out.Count>0).ToList();
        var done=new HashSet<string>();
        var seen=new HashSet<Work>();
        var keep=goal[Bag].OfType<Stack>().Where(s=>!s.Locked).GroupBy(s=>(s.Id,s.Hq))
            .ToDictionary(g=>g.Key,g=>g.Sum(s=>s.Count));
        var counts=new Dictionary<(uint,bool),int>();
        void Refresh()
        {
            counts.Clear();
            foreach(var x in bag)
                if(x is {Locked:false})counts[(x.Id,x.Hq)]=counts.GetValueOrDefault((x.Id,x.Hq))+x.Count;
        }
        bool Ready(Stack x)=>counts.GetValueOrDefault((x.Id,x.Hq))-keep.GetValueOrDefault((x.Id,x.Hq))>=x.Count;
        int opens=0;
        Refresh();
        while(pending.Count!=0)
        {
            int free=Free();
            // Do not open a sink for a small delivery if another source can
            // provide the rest first. A terminal sink can still relieve a full bag.
            var choices=pending.Select(w=>(W:w,Ready:w.In.Count(Ready)))
                .Where(c=>c.Ready>0 || c.W.Out.Count!=0 && free>reserve)
                .OrderByDescending(c=>c.W.Key==seed)
                .ThenByDescending(c=>c.Ready==c.W.In.Count && c.W.Out.Count<=free+c.Ready-reserve)
                .ThenByDescending(c=>c.W.Out.Count!=0)
                .ThenBy(c=>seen.Contains(c.W))
                .ThenByDescending(c=>c.Ready)
                .ThenByDescending(c=>c.W.Out.Count).ToArray();
            if(choices.Length==0)return false;
            var w=choices[0].W;
            seed="";
            if(current==w.Key)return false;
            current=w.Key;
            if(current!="bird" && ++opens>ceiling)return false;
            int start=w.Out.Count+w.In.Count;
            if(avoidReturns)seen.Add(w);
            PrioritizeOutgoing(w,pending,Ready,seen);
            var slots=state[current];
            while(true)
            {
                if(TopUp(w,counts,keep)){Refresh();continue;}
                if(Empty(slots)>=0)
                {
                    var wanted=w.In.FirstOrDefault(x=>Ready(x) && Landing(current,x)>=0) ?? w.In.FirstOrDefault(Ready);
                    if(wanted!=null)
                    {
                        int from=MakeStack(wanted);
                        if(from<0)return false;
                        int dest=Landing(current,wanted);
                        Move(new(Bag,from),new(current,dest>=0?dest:StagingSlot(current,wanted)));
                        w.In.Remove(wanted);Refresh();continue;
                    }
                }
                // The next retainer can be completely full. Leave a slot
                // above the reserve so it can withdraw before its first deposit.
                if(w.Out.Count==0 || Free()<=reserve)break;
                if(Free()==reserve+1 && pending.Count>1 && !w.In.Any(Ready) &&
                   pending.Any(n=>n!=w && n.In.Any(Ready) && Empty(state[n.Key])<0))break;
                int take=w.Out[0];
                int landing=Landing(Bag,slots[take]!);
                Move(new(current,take),new(Bag,landing<0?Empty(bag):landing));
                w.Out.RemoveAt(0);Refresh();
            }
            if(start==w.Out.Count+w.In.Count)return false;
            if(w.In.Count+w.Out.Count==0)
            {
                Arrange(current);done.Add(current);pending.Remove(w);
            }
        }
        Finish(all,done);
        return true;
    }

    // Rank whole destination loads, not individual slots. Items that stay in
    // the bag go last so they do not occupy transit space for the whole tour.
    private void PrioritizeOutgoing(Work w,List<Work> pending,Func<Stack,bool> ready,HashSet<Work> seen)
    {
        var slots=state[w.Key];
        var demand=new Dictionary<(uint,bool),Work>();
        foreach(var next in pending.Where(n=>n!=w))
            foreach(var item in next.In)demand.TryAdd((item.Id,item.Hq),next);
        Work? Destination(int i)=>demand.GetValueOrDefault((slots[i]!.Id,slots[i]!.Hq));
        var loads=w.Out.Select(Destination).OfType<Work>().CountBy(d=>d).ToDictionary();
        var rank=loads.Keys.OrderBy(d=>seen.Contains(d)).ThenByDescending(d=>loads[d]+d.In.Count(ready))
            .Select((d,i)=>(d,i)).ToDictionary(p=>p.d,p=>p.i);
        var sorted=w.Out.OrderBy(i=>Destination(i) is {} d?rank[d]:int.MaxValue)
            .ThenByDescending(i=>goal[w.Key][i] is {} incoming && ready(incoming)).ToArray();
        w.Out.Clear();w.Out.AddRange(sorted);
    }
}
