namespace CrossSort;

// Work on the final slot budget of every participating ordinary retainer at
// once. Search states are allocations, not intermediate moves: even a cycle
// through ten full stores produces only one final target for each stack.
internal static class RetainerExchange
{
    private sealed class Category(int id,int width)
    {
        internal readonly int Id=id;
        internal readonly List<Stack> Stock=[];
        internal readonly int[] Current=new int[width];
        internal readonly int[] Local=new int[width];
        internal readonly bool[] Allowed=new bool[width];
        internal int Preferred=-1;
        internal int Priority;

        // Only exact original stacks can stay without a transfer. A partial
        // stack absorbed by a merge must not count as a second free slot.
        internal Cost Evaluate(int[] counts)
        {
            int holders=0,largest=0,kept=0;
            for(int s=0;s<counts.Length;s++)
            {
                int n=counts[s];
                if(n==0)continue;
                holders++;
                largest=Math.Max(largest,n);
                kept+=Math.Min(n,Local[s]);
            }
            int away=Preferred<0?0:Stock.Count-counts[Preferred];
            return new(Id==0?0:holders-1,Id==0?0:Stock.Count-largest,
                Stock.Count-kept,away,away*Priority);
        }
    }

    // Manual destinations never enter this comparison. Avoid creating a
    // second split to fix the first, then minimize the unavoidable overflow.
    private readonly record struct Cost(int ExtraStores,int Overflow,int Moved,int OffChoice,int Disruption):IComparable<Cost>
    {
        public int CompareTo(Cost other)=>(ExtraStores,Overflow,Moved,OffChoice,Disruption)
            .CompareTo((other.ExtraStores,other.Overflow,other.Moved,other.OffChoice,other.Disruption));
        public static Cost operator +(Cost a,Cost b)=>new(a.ExtraStores+b.ExtraStores,
            a.Overflow+b.Overflow,a.Moved+b.Moved,a.OffChoice+b.OffChoice,a.Disruption+b.Disruption);
    }

    private sealed record Node(int[] Space,Cost Score,Node? Previous,int[] Counts);
    private sealed class Budgets:IEqualityComparer<int[]>
    {
        public bool Equals(int[]? a,int[]? b)=>a.AsSpan().SequenceEqual(b);
        public int GetHashCode(int[] a)
        {
            int value=17;
            foreach(int n in a)value=unchecked(value*31+n);
            return value;
        }
    }

    internal static void Consolidate(Options rules,Dictionary<string,Stack?[]> output,Store[] retainers,
        Dictionary<int,string> homes,HashSet<uint> duplicates,Func<uint,ItemFacts>? facts,Func<Stack,bool> reserved)
    {
        bool supplements=facts!=null && rules.Classes.Any(p=>p.Key>=1000 && p.Value.AfterPreset && rules.Active(p.Key));
        bool Fixed(Stack x,string key)=>x.Locked || duplicates.Contains(x.Id) || rules.ManualRoute(x.Group) ||
            rules.Reserves(x.Group) || rules.HomeFor(x.Id)!=null || rules.ItemGroups.ContainsKey(x.Id) ||
            rules.Handy.Contains(x.Id) || reserved(x) || supplements && rules.Supplements(x,facts!(x.Id)).Contains(key);

        int width=retainers.Length;
        var cells=new List<int>[width];
        var categories=new Dictionary<int,Category>();
        for(int s=0;s<width;s++)
        {
            cells[s]=[];
            string key=retainers[s].Key;
            var slots=output[key];
            for(int i=0;i<slots.Length;i++)
            {
                if(slots[i] is {} x)
                {
                    if(Fixed(x,key))continue;
                    int id=ShelfLayout.Section(rules,x.Group);
                    if(!categories.TryGetValue(id,out var group))categories.Add(id,group=new(id,width));
                    group.Stock.Add(x);
                    group.Current[s]++;
                }
                cells[s].Add(i);
            }
        }
        if(!categories.Values.Any(g=>g.Id!=0 && g.Current.Count(n=>n>0)>1))return;
        var original=retainers.Select(s=>s.Slots.OfType<Stack>().Where(x=>!x.Locked)
            .GroupBy(x=>x).ToDictionary(g=>g.Key,g=>g.Count())).ToArray();
        foreach(var group in categories.Values)
        {
            string home=homes.GetValueOrDefault(group.Id,rules.PrimaryOf(group.Id));
            for(int s=0;s<width;s++)
            {
                string key=retainers[s].Key;
                group.Allowed[s]=!rules.Avoids(group.Id,key);
                if(key==home)group.Preferred=s;
            }
            foreach(var batch in group.Stock.GroupBy(x=>x))
                for(int s=0;s<width;s++)
                    group.Local[s]+=Math.Min(batch.Count(),original[s].GetValueOrDefault(batch.Key));
        }
        // For otherwise equivalent exchanges, keep the earlier rows of
        // each retainer. They also tend to have more stacks behind them.
        foreach(var at in categories.Values.Where(g=>g.Preferred>=0).GroupBy(g=>g.Preferred))
        {
            int weight=at.Count();
            foreach(var g in at.OrderBy(g=>rules.PlacementRank(retainers[at.Key].Key,g.Id)))
                g.Priority=weight--;
        }
        var groups=categories.Values.OrderBy(g=>g.Id==0).ThenBy(g=>g.Allowed.Count(x=>x))
            .ThenByDescending(g=>g.Stock.Count).ThenBy(g=>rules.Priority.IndexOf(g.Id)).ThenBy(g=>g.Id).ToArray();
        var best=Search(groups,cells.Select(c=>c.Count).ToArray());
        if(best==null)return;
        var next=new int[width];
        foreach(int s in Enumerable.Range(0,width))
            foreach(int i in cells[s])output[retainers[s].Key][i]=null;
        // Keep identical stacks in their own warehouse first, even when only
        // part of a group fits. This avoids switching two items back and forth.
        for(int i=groups.Length-1;i>=0;i--,best=best.Previous!)
        {
            var group=groups[i];
            var counts=best.Counts.ToArray();
            if(group.Id!=0 && !counts.AsSpan().SequenceEqual(group.Current))
            {
                int primary=Array.IndexOf(counts,counts.Max());
                if(group.Preferred>=0 && counts[group.Preferred]==counts[primary])primary=group.Preferred;
                if(group.Preferred>=0 || rules.PrimaryOf(group.Id)=="auto")homes[group.Id]=retainers[primary].Key;
            }
            void Place(int s,Stack item)
            {
                output[retainers[s].Key][cells[s][next[s]++]]=item;
                counts[s]--;
            }
            var pending=new List<Stack>();
            foreach(var item in group.Stock)
            {
                int s=0;
                while(s<width && (counts[s]==0 || original[s].GetValueOrDefault(item)==0))s++;
                if(s==width){pending.Add(item);continue;}
                original[s][item]--;
                Place(s,item);
            }
            int to=0;
            foreach(var item in pending)
            {
                while(counts[to]==0)to++;
                Place(to,item);
            }
        }
    }

    private static Node? Search(Category[] groups,int[] space)
    {
        var baseline=groups.Aggregate(default(Cost),(score,g)=>score+g.Evaluate(g.Current));
        // Equal remaining capacities admit exactly the same completions.
        // Keep only the cheapest prefix per vector and bound preview work by
        // inventory size. Never commit a partial or worse packing on a miss.
        var comparer=new Budgets();
        int breadth=Math.Clamp(24000/(groups.Length*space.Length),8,160);
        Node[] frontier=[new(space,default,null,[])];
        foreach(var group in groups)
        {
            var next=new Dictionary<int[],Node>(comparer);
            foreach(var prior in frontier)
            {
                void Offer(int[] counts)
                {
                    var cost=prior.Score+group.Evaluate(counts);
                    if(cost.CompareTo(baseline)>=0)return;
                    var room=new int[space.Length];
                    for(int s=0;s<space.Length;s++)
                    {
                        room[s]=prior.Space[s]-counts[s];
                        if(room[s]<0 || counts[s]>0 && !group.Allowed[s])return;
                    }
                    if(next.TryGetValue(room,out var old) && old.Score.CompareTo(cost)<=0)return;
                    next[room]=new(room,cost,prior,counts);
                }

                int total=group.Stock.Count;
                if(group.Id==0)
                {
                    // Loose stock has no shared purpose. Fill the vacancies
                    // without pulling it off an existing retainer needlessly.
                    var loose=new int[space.Length];
                    for(int s=0;s<space.Length;s++)
                    {
                        if(!group.Allowed[s])continue;
                        loose[s]=Math.Min(Math.Min(prior.Space[s],group.Local[s]),total);
                        total-=loose[s];
                    }
                    // Leave slack at busy primary stores when a less-used
                    // retainer can accept the entire unassigned remainder.
                    foreach(int s in Enumerable.Range(0,space.Length).Where(s=>group.Allowed[s])
                        .OrderByDescending(s=>prior.Space[s]-loose[s]).ThenBy(s=>space[s]-prior.Space[s]))
                    {
                        int take=Math.Min(prior.Space[s]-loose[s],total);
                        loose[s]+=take;total-=take;
                        if(total==0)break;
                    }
                    if(total==0)Offer(loose);
                    continue;
                }
                bool whole=false;
                for(int s=0;s<space.Length;s++)
                {
                    if(!group.Allowed[s] || prior.Space[s]<total)continue;
                    var counts=new int[space.Length];counts[s]=total;
                    Offer(counts);whole=true;
                }
                if(group.Current.Count(x=>x>0)>1)Offer(group.Current);
                if(whole)continue;
                // No single store has room in this branch. Try each primary
                // and use larger secondary capacities before smaller ones.
                var order=Enumerable.Range(0,space.Length).Where(s=>group.Allowed[s] && prior.Space[s]>0)
                    .OrderByDescending(s=>prior.Space[s]).ThenByDescending(s=>group.Local[s]).ToArray();
                foreach(int primary in order)
                {
                    var counts=new int[space.Length];
                    int left=total-prior.Space[primary];
                    counts[primary]=prior.Space[primary];
                    foreach(int s in order)
                    {
                        if(s==primary)continue;
                        counts[s]=Math.Min(left,prior.Space[s]);left-=counts[s];
                        if(left==0)break;
                    }
                    if(left==0)Offer(counts);
                }
            }
            if(next.Count==0)return null;
            frontier=next.Values.OrderBy(p=>p.Score).Take(breadth).ToArray();
        }
        return frontier[0];
    }
}
