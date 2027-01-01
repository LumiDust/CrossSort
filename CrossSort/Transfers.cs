namespace CrossSort;

internal readonly record struct Cell(string Key,int Slot);
internal sealed record Transfer(Cell From,Cell To,Stack Item,Stack? Other,int Split=0)
{
    public string? Remote => From.Key!="bag"?From.Key:To.Key!="bag"?To.Key:null;
    public string Operation=>Split>0?$"拆出 {Split} 个":Merging?"合堆":Other!=null?"换位":
        From.Key==To.Key?"移位":From.Key=="bag"?"存入":"取出";
    public string Describe(Func<uint,string> name,Func<string,string> label,int birdCapacity=0)
    {
        if(From is {Key:"bird",Slot:>=SaddleLayout.Standard} || To is {Key:"bird",Slot:>=SaddleLayout.Standard})
            birdCapacity=SaddleLayout.Expanded;
        string ItemText(Stack s)=>$"{name(s.Id)} {s.Grade} ×{s.Count}";
        string Slot(Cell c)=>$"{label(c.Key)} {WorkspaceLayout.SlotLabel(c.Key,birdCapacity,c.Slot)}";
        return $"{Operation}  {ItemText(Item)}    {Slot(From)} → {Slot(To)}"+
            (Other==null?"":$"（{ItemText(Other)}）");
    }
    public bool Merging=>Other!=null && SameKind(Item,Other);
    public bool Alignment {get;init;}
    public DepositPick? Pick {get;init;}
    public DepositPick? SplitSource {get;init;}
    public bool Preparation {get;init;}
    public bool Ordinary=>Pick==null && !Preparation && !Alignment && Split==0 && !Item.Unique && !Item.Locked &&
        (Other==null || (!Other.Unique && !Other.Locked && Other.Id!=Item.Id));

    public bool IndependentOf(Transfer prior)
    {
        bool Different(uint id)=>id!=prior.Item.Id && id!=prior.Other?.Id;
        return Ordinary && prior.Ordinary && From!=prior.From && From!=prior.To &&
            To!=prior.From && To!=prior.To && Different(Item.Id) && (Other==null || Different(Other.Id));
    }
    public bool RowsReady(Func<uint,bool> available)
    {
        bool source=available(Item.Id);
        bool target=Other==null || Other.Id==Item.Id || available(Other.Id);
        return source && target;
    }
    internal static bool SameKind(Stack a, Stack b)=>a.Id==b.Id && a.Hq==b.Hq;
    public void Apply(Dictionary<string,Stack?[]> state)
    {
        var a=state[From.Key];var b=state[To.Key];
        if(a[From.Slot]!=Item || b[To.Slot]!=Other || From==To || Item.Locked || Other?.Locked==true ||
           (From.Key!=To.Key && From.Key!="bag" && To.Key!="bag"))
            throw new InvalidOperationException("来源、目标或保护状态不符。");
        if(Item.Unique && (Split!=0 || Merging || From.Key!=To.Key && b.Any(x=>x?.Id==Item.Id)))
            throw new InvalidOperationException($"唯一物品 #{Item.Id} 无法重复存入同一仓库。");
        if(Split!=0)
        {
            if(From.Key!="bag" || To.Key!="bag" || Other!=null || Split<=0 || Split>=Item.Count)
                throw new InvalidOperationException("不能执行这次拆堆。");
            a[From.Slot]=Item with{Count=Item.Count-Split};
            b[To.Slot]=Item with{Count=Split};
        }
        else if(Merging)
        {
            if(Item.Count+Other!.Count>Item.Limit) throw new InvalidOperationException("合堆超过堆叠上限。");
            b[To.Slot]=Item with{Count=Item.Count+Other.Count};a[From.Slot]=null;
        }
        else
        {
            if(Other!=null && From.Key!=To.Key) throw new InvalidOperationException("跨仓目标必须为空。");
            a[From.Slot]=Other;b[To.Slot]=Item;
        }
    }
}
internal sealed record Batch(string Key,List<Transfer> Moves);
internal sealed record Schedule(Dictionary<string,Stack?[]> Before,Dictionary<string,Stack?[]> Goal,
    List<Batch> Visits,int MinimumFree)
{
    public int Count=>Visits.Sum(b=>b.Moves.Count);
    public bool OnDemand {get;init;}
    public ArmoryLayout? Armory {get;init;}
    public bool InternalArmory=>Armory!=null && Before.Count==2 && Before.ContainsKey("bag") &&
        Before.ContainsKey(ArmoryLayout.Key) && Visits.All(v=>v.Key==ArmoryLayout.Key);
    public bool WarehouseSort {get;init;}
    public TransitBag? Transit {get;init;}
    public HashSet<uint>? GearIds {get;init;}
    public bool HasDeposits {get;init;}
    public bool Quick {get;init;}
    public bool PartialSort {get;init;}
    public QuickGoal? Target {get;init;}
    public MergePlan? Merge {get;init;}
    public int SavedSteps {get;init;}
    public int SavedVisits {get;init;}
    public int PreviousRetainerVisits {get;init;}
    public int PreviousSteps {get;init;}
    public int RetainerVisits=>Visits.Count(v=>v.Key is not ("bag" or "bird" or ArmoryLayout.Key));
    public int PickupVisits=>Visits.Count(v=>v.Moves.Any(m=>m.From.Key!="bag" && m.To.Key=="bag"));
    public string? FirstRetainer=>Visits.FirstOrDefault()?.Key is {} key && key is not ("bag" or "bird" or ArmoryLayout.Key)?key:null;
    public string? ReuseAfterCheck(bool bellOpen)=>Before.ContainsKey("bird") && bellOpen?null:FirstRetainer;
    public int ExpectedOpens(bool fromPreview,bool bellOpen)=>RetainerVisits+(fromPreview?0:
        Before.Keys.Count(k=>k is not ("bag" or "bird" or ArmoryLayout.Key))-(ReuseAfterCheck(bellOpen)==null?0:1));
    public static Dictionary<string,Stack?[]> Copy(Dictionary<string,Stack?[]> source)=>
        source.ToDictionary(e=>e.Key,e=>e.Value.ToArray());
}

// Rehearse every single operation, including intermediate bag occupancy, before allowing confirmation.
internal sealed partial class TransferPlanner
{
    private const string Bag="bag";
    internal sealed class TransitSpaceException() : InvalidOperationException("背包中转空间不足，请腾出更多空格或减少参与的雇员。");
    private readonly Dictionary<string,Stack?[]> state,goal;
    private Stack?[] bag=>state[Bag];
    private readonly List<Batch> visits=[];
    private int minFree;
    private string current=Bag;
    private bool direct;
    private int preferred=-1;
    private TransferPlanner(Dictionary<string,Stack?[]> before,Dictionary<string,Stack?[]> goal)
    {
        state=Schedule.Copy(before);this.goal=goal;minFree=Free();
    }
    private int Free()=>bag.Count(x=>x==null);
    private static int Empty(Stack?[] slots)=>Array.IndexOf(slots,null);
    private static bool Like(Stack? a,Stack b)=>a!=null && !a.Locked && Transfer.SameKind(a,b);
    private void Move(Cell from,Cell to,int split=0)
    {
        var step=new Transfer(from,to,state[from.Key][from.Slot]!,state[to.Key][to.Slot],split);
        if(step.Remote!=null && current!=step.Remote) throw new InvalidOperationException("跨仓路径异常。");
        step.Apply(state);
        if(visits.Count==0 || visits[^1].Key!=current) visits.Add(new(current,[]));
        visits[^1].Moves.Add(step);
        minFree=Math.Min(minFree,Free());
    }
    private sealed class Work
    {
        public readonly List<int> Out=[];
        public readonly List<Stack> In=[];
        public readonly string Key;
        public Work(string key,Stack?[] original,Stack?[] wanted)
        {
            Key=key;
            In.AddRange(wanted.OfType<Stack>().Where(x=>!x.Locked));
            for(int i=0;i<original.Length;i++)
                if(original[i] is {Locked:false} item && !In.Remove(item)) Out.Add(i);
        }
    }
    // Only use the indicated slots. Already reserved final bag stacks are not candidates.
    private int MakeStack(Stack wanted,HashSet<int>? allowed=null)
    {
        var sources=Enumerable.Range(0,bag.Length)
            .Where(i=>(allowed==null || allowed.Contains(i)) && Like(bag[i],wanted))
            .OrderByDescending(i=>bag[i]!.Count).ToArray();
        int exact=Array.FindIndex(sources,i=>bag[i]==wanted);
        if(exact>=0)return sources[exact];
        if(sources.Sum(i=>bag[i]!.Count)<wanted.Count) return -1;
        int result=-1,need=wanted.Count;
        foreach(var i in sources)
        {
            int part=i;
            if(bag[i]!.Count>need)
            {
                part=Empty(bag);
                if(part<0) return -1;
                Move(new(Bag,i),new(Bag,part),need);
            }
            need-=bag[part]!.Count;
            if(result<0)result=part;
            else Move(new(Bag,part),new(Bag,result));
            if(need==0)return result;
        }
        return -1;
    }

    private void Arrange(string key)
    {
        var a=state[key];var b=goal[key];
        // Close reciprocal cycles first. Equal stacks and empty cells can
        // have multiple destinations. Never turn a swap into an implicit merge.
        if(direct)
            for(int i=0;i<b.Length;i++)
            {
                if(a[i]==b[i] || b[i] is not {} wanted || Like(a[i],wanted))continue;
                for(int j=0;j<a.Length;j++)
                    if(a[j]==wanted && b[j]==a[i])
                    {Move(new(key,j),new(key,i));break;}
            }
        for(int i=0;i<b.Length;i++)
        {
            if(a[i]==b[i] || b[i]==null) continue;
            int j=Enumerable.Range(0,a.Length).FirstOrDefault(k=>a[k]==b[i] && a[k]!=b[k],-1);
            if(j<0)throw new InvalidOperationException("找不到与预览相符的物品堆。");
            // Never drag unequal stacks of the same item onto one another to swap them.
            if(Like(a[i],a[j]!))
            {
                int tmp=Array.FindIndex(a,x=>x==null || !x.Locked && !x.Unique && !Like(x,a[j]!));
                if(tmp<0)throw new InvalidOperationException("缺少分离同类堆叠的临时格。");
                Move(new(key,i),new(key,tmp));
                Move(new(key,j),new(key,i));
                Move(new(key,tmp),new(key,j));
            }
            else Move(new(key,j),new(key,i));
        }
        if(!a.SequenceEqual(b))throw new InvalidOperationException("格位演算与预览不一致。");
    }

    private int Landing(string key,Stack item)
    {
        var slots=state[key];
        for(int i=0;i<slots.Length;i++)
            if(slots[i]==null && goal[key][i]==item)return i;
        return -1;
    }

    // If the final slot is busy, follow its occupant to its own target and
    // close that chain at a vacancy. Using an unrelated hole instead joins
    // two local permutations and costs an extra swap during Arrange.
    private int StagingSlot(string key,Stack incoming)
    {
        var slots=state[key];
        var target=goal[key];
        Span<bool> seen=stackalloc bool[slots.Length];
        seen.Clear();
        for(int hops=0;hops<slots.Length;hops++)
        {
            int i=Array.IndexOf(target,incoming);
            while(i>=0 && (seen[i] || slots[i]==incoming))i=Array.IndexOf(target,incoming,i+1);
            if(i<0)break;
            if(slots[i] is not {} occupant)return i;
            seen[i]=true;
            incoming=occupant;
        }
        return Empty(slots);
    }

    // An existing partial stack may already be at its destination. Top it up
    // with a whole surplus stack instead of withdrawing, merging and returning it.
    private bool TopUp(Work w,Dictionary<(uint,bool),int> counts,Dictionary<(uint,bool),int> keep)
    {
        if(w.Out.Count==0 || w.In.Count==0)return false;
        foreach(int slot in w.Out)
        {
            var partial=state[w.Key][slot]!;
            var id=(partial.Id,partial.Hq);
            int surplus=counts.GetValueOrDefault(id)-keep.GetValueOrDefault(id);
            if(partial.Unique || partial.Count>=partial.Limit || surplus<=0)continue;
            foreach(var wanted in w.In)
            {
                int need=wanted.Count-partial.Count;
                if(need<=0 || need>surplus || !Like(wanted,partial))continue;
                int source=Array.IndexOf(bag,partial with{Count=need});
                if(source<0)continue;
                current=w.Key;
                Move(new(Bag,source),new(current,slot));
                w.Out.Remove(slot);
                w.In.Remove(wanted);
                return true;
            }
        }
        return false;
    }

    private void Rehearse(bool joinSwaps=false)
    {
        var work=state.Keys.Where(k=>k!=Bag).Select(k=>new Work(k,state[k],goal[k])).ToList();
        // Vary only the tie-break order. The same safety and capacity
        // constraints are applied to every candidate, including the baseline.
        if(preferred>0){var first=work[preferred];work.RemoveAt(preferred);work.Insert(0,first);}
        var keep=goal[Bag].OfType<Stack>().Where(x=>!x.Locked).GroupBy(x=>(x.Id,x.Hq))
            .ToDictionary(g=>g.Key,g=>g.Sum(x=>x.Count));
        var done=new HashSet<string>();
        int limit=state.Values.Sum(a=>a.Length)*3+10;
        while(work.Any(w=>w.In.Count+w.Out.Count!=0))
        {
            if(--limit<0)throw new InvalidOperationException("无法确定安全的中转顺序。");
            var counts=bag.OfType<Stack>().Where(x=>!x.Locked).GroupBy(x=>(x.Id,x.Hq))
                .ToDictionary(g=>g.Key,g=>g.Sum(x=>x.Count));
            bool Ready(Stack s)=>counts.GetValueOrDefault((s.Id,s.Hq))-keep.GetValueOrDefault((s.Id,s.Hq))>=s.Count;
            int free=Free();
            // Fill the current visit in both directions while reserving enough room to
            // liberate a slot at the next full retainer and split a bag stack.
            var here=work.FirstOrDefault(w=>w.Key==current);
            if((here!=null && TopUp(here,counts,keep)) ||
               ((here==null || free==0 || here.In.Count+here.Out.Count==0) &&
                work.Any(w=>w!=here && TopUp(w,counts,keep))))
            {
                var filled=work.First(w=>w.Key==current);
                if(filled.In.Count==0 && filled.Out.Count==0 && done.Add(current))Arrange(current);
                continue;
            }
            var target=here!=null && here.In.Any(Ready) && (Empty(state[current])>=0 ||
                free>2 && here.Out.Count!=0) ? here : null;
            bool withdrawHere=target==null && here!=null && here.Out.Count!=0 && free>3;
            if(!withdrawHere)
                target??=work.Where(w=>w.In.Any(Ready) && (Empty(state[w.Key])>=0 || free>0 && w.Out.Count>0))
                    .OrderByDescending(w=>Empty(state[w.Key])>=0).ThenByDescending(w=>w.In.Count(Ready)).FirstOrDefault();
            if(target!=null && Empty(state[target.Key])>=0)
            {
                current=target.Key;
                var wanted=target.In.Where(Ready).OrderByDescending(x=>Array.IndexOf(bag,x)>=0)
                    .ThenByDescending(x=>direct && Landing(current,x)>=0).First();
                int slot=MakeStack(wanted);
                if(slot<0)throw new TransitSpaceException();
                int dest=direct?Landing(current,wanted):Array.FindIndex(goal[current],x=>x==wanted);
                if(dest<0 || state[current][dest]!=null)dest=joinSwaps?StagingSlot(current,wanted):Empty(state[current]);
                Move(new(Bag,slot),new(current,dest));target.In.Remove(wanted);
            }
            else
            {
                if(free==0)throw new TransitSpaceException();
                var source=target ?? work.Where(w=>w.Out.Count!=0)
                    .OrderByDescending(w=>w.Key==current).ThenByDescending(w=>w.Out.Count).FirstOrDefault();
                if(source==null)throw new InvalidOperationException("没有可用的中转路径。");
                current=source.Key;
                int slot=source.Out[0];
                if(free<=3)
                {
                    var needed=work.SelectMany(w=>w.In).Select(x=>(x.Id,x.Hq)).ToHashSet();
                    slot=source.Out.FirstOrDefault(i=>needed.Contains((state[current][i]!.Id,state[current][i]!.Hq)),slot);
                }
                else if(direct)
                {
                    // Vacate an incoming stack's actual target when possible.
                    slot=source.Out.FirstOrDefault(i=>goal[current][i] is {} next &&
                        Ready(next) && source.In.Contains(next),slot);
                }
                int landing=direct?Landing(Bag,state[current][slot]!):-1;
                Move(new(current,slot),new(Bag,landing<0?Empty(bag):landing));source.Out.Remove(slot);
            }
            var active=work.First(w=>w.Key==current);
            if(active.In.Count==0 && active.Out.Count==0 && done.Add(current)) Arrange(current);
        }
        Finish(work,done);
    }

    private void Finish(List<Work> work,HashSet<string> done)
    {
        foreach(var w in work.Where(w=>!done.Contains(w.Key)))
        {current=w.Key;Arrange(current);}
        current=visits.Count==0?Bag:visits[^1].Key;
        var rest=new Work(Bag,bag,goal[Bag]);
        var pool=rest.Out.ToHashSet();
        foreach(var wanted in rest.In.OrderByDescending(x=>x.Count))
        {
            int slot=MakeStack(wanted,pool);
            if(slot<0) throw new TransitSpaceException();
            pool.Remove(slot);
        }
        Arrange(Bag);
    }
    public static Schedule Build(List<Store> scope,Plan plan)
    {
        if(scope.Any(s=>s.Cached))throw new InvalidOperationException("请先实读库存，缓存不能用于执行移动。");
        return BuildCore(scope,plan);
    }

    // A forecast is only a route. Each visited container needs a live comparison.
    public static Schedule Forecast(List<Store> scope,Plan plan)
    {
        if(scope.Any(s=>s.Cached && (!s.Prepared || s.Key=="bag" ||
            !SaddleLayout.Complete(s.Key,s.Slots.Length))))
            throw new InvalidOperationException("缓存不完整或物品分类尚未更新。");
        return BuildCore(scope,plan) with{OnDemand=true};
    }

    private static Schedule BuildCore(List<Store> scope,Plan plan)
    {
        if(plan.Transit is not {} transit)return RehearsePlan(scope,plan) with{PartialSort=plan.PartialSort};
        if(plan.Deposits!=null || plan.Inbound!=null)
            throw new InvalidOperationException("背包仅供中转，不能执行背包入库。");
        var bag=scope.Single(s=>s.Key==Bag);
        transit.Check(bag.Slots);
        if(!plan.Result[Bag].SequenceEqual(transit.Restored()))
            throw new InvalidOperationException("中转预览改变了背包布局。");
        if(plan.Merge!=null)return transit.Verify(RehearsePlan(scope,plan));
        var masked=scope.Select(s=>s with{Slots=s.Key==Bag?transit.Mask(s.Slots):s.Slots.ToArray()}).ToList();
        var target=new Dictionary<string,Stack?[]>(plan.Result){[Bag]=transit.Mask(plan.Result[Bag])};
        var local=LocalMerges(masked,target);
        var path=RehearsePlan(masked,plan with{Result=target});
        int extraOpens=0;
        foreach(var batch in local)
        {
            // Until its first visit a warehouse cannot have been touched.
            if(path.Visits.FirstOrDefault(v=>v.Key==batch.Key) is {} first)
                first.Moves.InsertRange(0,batch.Moves);
            else
            {
                if(batch.Key!="bird")extraOpens++;
                path.Visits.Add(batch);
            }
        }
        foreach(var s in scope)path.Before[s.Key]=s.Slots.ToArray();
        path.Goal[Bag]=transit.Restored();
        return transit.Verify(path with{PreviousSteps=path.PreviousSteps+local.Sum(v=>v.Moves.Count),
            PreviousRetainerVisits=path.PreviousRetainerVisits+extraOpens});
    }

    // Whole stacks already at their destination need no bag space. Only take
    // unmatched inputs that together make an exact, unmatched target stack.
    private static List<Batch> LocalMerges(List<Store> copies,Dictionary<string,Stack?[]> target)
    {
        var state=copies.ToDictionary(s=>s.Key,s=>s.Slots);
        var batches=new List<Batch>();
        foreach(var s in copies.Where(s=>s.Key!=Bag))
        {
            var slots=s.Slots;
            var work=new Work(s.Key,slots,target[s.Key]);
            var moves=new List<Transfer>();
            foreach(var group in work.Out.Where(i=>slots[i] is {Unique:false,Limit:>1} x && x.Count<x.Limit)
                .GroupBy(i=>slots[i]! with{Count=1}))
            {
                if(group.Count()<2)continue;
                int total=group.Sum(i=>slots[i]!.Count);
                if(total>group.Key.Limit || !work.In.Contains(group.Key with{Count=total}))continue;
                int at=group.FirstOrDefault(i=>target[s.Key][i]==(group.Key with{Count=total}),group.First());
                foreach(int i in group.Where(i=>i!=at))
                {
                    var move=new Transfer(new(s.Key,i),new(s.Key,at),slots[i]!,slots[at]);
                    move.Apply(state);moves.Add(move);
                }
            }
            if(moves.Count!=0)batches.Add(new(s.Key,moves));
        }
        return batches;
    }

    private static Schedule RehearsePlan(List<Store> scope,Plan plan)
    {
        if(plan.Deposits is {} stage)return BuildDeposits(scope,plan,stage);
        var original=scope.ToDictionary(s=>s.Key,s=>s.Slots);
        if(!original.ContainsKey(Bag) || !original.Keys.ToHashSet().SetEquals(plan.Result.Keys))
            throw new InvalidOperationException("整理范围已变，请重新预览。");
        static Dictionary<(uint,bool),long> Totals(Dictionary<string,Stack?[]> data)=>
            data.Values.SelectMany(x=>x).OfType<Stack>().GroupBy(x=>(x.Id,x.Hq))
                .ToDictionary(g=>g.Key,g=>g.Sum(x=>(long)x.Count));
        var totals=Totals(original);
        var after=Totals(plan.Result);
        if(totals.Count!=after.Count || totals.Any(x=>after.GetValueOrDefault(x.Key)!=x.Value))
            throw new InvalidOperationException("物品数量或品质校验失败。");
        foreach(var (key,slots) in original)
        {
            var dest=plan.Result[key];
            if(slots.Length!=dest.Length || slots.Where((x,i)=>(x?.Locked==true || dest[i]?.Locked==true) && x!=dest[i]).Any())
                throw new InvalidOperationException("受保护的格位发生变化。");
        }
        if(plan.Merge!=null)return MergePlanner.Replay(original,plan);
        if(plan.Inbound!=null)return QuickStorage.ScheduleInbound(original,plan);
        TransferPlanner? best=null;
        InvalidOperationException? failure=null;
        int baseSteps=0,baseVisits=0,bestSteps=0;
        // Always try the original route first. Bound the multi-start search
        // even for characters with many retainers.
        int attempts=Math.Clamp(original.Count-1,1,5);
        for(int seed=-1;seed<attempts;seed++)
        {
            var candidate=new TransferPlanner(original,plan.Result){direct=seed>=0,preferred=seed};
            try {candidate.Rehearse();}
            catch(InvalidOperationException ex){failure??=ex;continue;}
            int steps=candidate.visits.Sum(v=>v.Moves.Count);
            int visits=candidate.visits.Count;
            if(best==null){baseSteps=steps;baseVisits=visits;}
            else if(visits>baseVisits || steps>baseSteps || candidate.minFree<best.minFree ||
                visits>best.visits.Count || visits==best.visits.Count && steps>=bestSteps)continue;
            best=candidate;bestSteps=steps;
            if(steps==0 || seed==0 && visits<=1)break;
        }
        int previousRetainers=best?.VisitCost().Retainers??0;
        int previousSteps=bestSteps;
        // Keep the previous rehearsal if linking landings saves no steps or
        // would consume extra bag space. Try just the winning start order.
        if(best!=null && best.visits.SelectMany(v=>v.Moves).Any(m=>m.From.Key==Bag && m.To.Key!=Bag &&
            m.Other==null && m.Item!=plan.Result[m.To.Key][m.To.Slot]))
        {
            var linked=new TransferPlanner(original,plan.Result){direct=true,preferred=best.preferred};
            try
            {
                linked.Rehearse(joinSwaps:true);
                if(linked.minFree>=best.minFree && linked.VisitCost().CompareTo(best.VisitCost())<0)best=linked;
            }
            catch(InvalidOperationException){ /* The previous schedule is already verified. */ }
        }
        if(best!=null)best=PreferFewerVisits(original,plan.Result,best);
        if(plan.WarehouseSort || plan.Transit!=null)
        {
            previousRetainers=best?.VisitCost().Retainers??0;
            previousSteps=best?.visits.Sum(b=>b.Moves.Count)??0;
            best=TryShuttles(original,plan.Result,best);
        }
        if(best==null)
        {
            if((plan.WarehouseSort || plan.Transit!=null) && failure is TransitSpaceException)
                throw new InvalidOperationException($"已尝试分批中转，当前剩余 {original[Bag].Count(x=>x==null)} 个背包空格，仍无法安全完成。两边都满时互换至少需要 2 格，拆堆可能需要额外空格。");
            throw failure!;
        }
        bestSteps=best.visits.Sum(v=>v.Moves.Count);
        if(baseVisits==0 && best.visits.Count>0)
        {
            previousRetainers=best.VisitCost().Retainers;
            previousSteps=baseSteps=bestSteps;baseVisits=best.visits.Count;
        }
        return new(Schedule.Copy(original),Schedule.Copy(plan.Result),best.visits,best.minFree)
            {WarehouseSort=plan.WarehouseSort,SavedSteps=baseSteps-bestSteps,SavedVisits=baseVisits-best.visits.Count,
                PreviousRetainerVisits=previousRetainers,PreviousSteps=previousSteps};
    }
}
