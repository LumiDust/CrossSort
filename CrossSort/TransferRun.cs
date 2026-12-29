namespace CrossSort;

internal readonly record struct MoveSlots(int From,ushort I,int To,ushort J);

// Issued only by a completed read tour. Passive inventory polling cannot
// extend the lifetime or grant access to an employee outside that tour.
internal sealed record PreviewRead(ulong Owner,uint Zone,long At,HashSet<string> Keys)
{
    public const int Minutes=5;
    public bool Covers(ulong who,uint zone,long now,Schedule path)=>
        who!=0 && Owner==who && zone==Zone && now>=At && now-At<Minutes*60000 &&
        path.Before.Count>1 && path.Before.Keys.All(Keys.Contains);
}

// Advance the expected inventory once per logical step, even for a rejected merge.
internal sealed partial class TransferRun(Schedule path,ulong owner,uint zone)
{
    public readonly ulong Owner=owner;
    public uint Zone {get;internal set;}=zone;
    public Schedule Path {get;private set;}=path;
    public readonly Dictionary<string,Stack?[]> Expected=Schedule.Copy(path.Before);
    public bool Executing;
    public Func<string,int,ushort,int>? LocatePhysical {get;init;}
    // Keep the original transfer order. Only consecutive retainers can share a bell session.
    public List<string> NextRetainers()=>Path.Visits.Skip(Visit).Select(v=>v.Key)
        .TakeWhile(k=>k is not ("bag" or "bird" or ArmoryLayout.Key)).ToList();
    public int Visit,Index,Completed;
    internal RunMetrics Metrics {get;init;}=new();
    internal static TransferRun GearPickup(Schedule path,ulong owner,uint zone,
        Func<string,int,ushort,int> locate,Action<TransferRun,int> verified)=>new(path,owner,zone)
    {
        LocatePhysical=locate,AutoRecover=false,Fast=false,Metrics=RunMetrics.Tracking(verified)
    };
    public int RetainerOpens {get=>Metrics.Opens;set=>Metrics.Opens=value;}
    public bool UsingPreview;
    public bool VerifiedEnd(string key,Stack?[]? observed)
    {
        if(observed!=null)return Path.Goal[key].SequenceEqual(observed);
        // A warehouse with no scheduled visit is still only a preview.
        return UsingPreview && key!="bag" && !Path.Visits.Any(v=>v.Key==key) &&
               Path.Goal[key].SequenceEqual(Path.Before[key]);
    }
    public bool Fast;
    public long StartedAt {get;set;}
    private int warmVisit=-1,warmIndex;
    private bool fastPending,fastVerified;
    private bool FastCheck=>PendingCount>1 || Fast && fastPending && ErrorToast.Length==0 && !Retried;
    public int PollMs=>FastCheck?120:180;
    public int MinCheckMs=>FastCheck?120:350;
    public bool CanChain=>PendingCount==1 && FastCheck && fastVerified && Pending is {} previous && Index+1<Current.Moves.Count &&
        Current.Moves[Index+1].IndependentOf(previous);

    // Read only, on the framework thread. Stay in the verified current visit.
    // Never cache a native pointer or use a speculative lookup to authorize a move.
    public void Prefetch(Func<uint,bool> lookup)
    {
        if(!Fast || Done)return;
        if(warmVisit!=Visit){warmVisit=Visit;warmIndex=0;}
        warmIndex=Math.Max(warmIndex,Index+1);
        int end=Math.Min(Current.Moves.Count,Math.Min(Index+9,warmIndex+3));
        while(warmIndex<end)Current.Moves[warmIndex++].RowsReady(lookup);
    }
    public long SentAt,LastProgress;
    public Transfer? Pending;
    public int Result {get;private set;}
    private long? matchedAt;
    public string ErrorToast="";
    public string Trace="";
    private (int,ushort,int,ushort)? mergeSlots;
    private long stableSince;
    public void ResetMergeDelay()=>mergeSlots=null;
    public bool MergeSettled(int from,ushort i,int to,ushort j,long now)
    {
        if(mergeSlots!=(from,i,to,j))
        {
            mergeSlots=(from,i,to,j);stableSince=now;
            return false;
        }
        return now-stableSince>=800;
    }
    private long? unchangedAt;
    private bool reversed,retryBlocked;
    private MoveSlots? original;
    public bool Retried {get;private set;}
    public bool DataWaiting;
    public void ResetObservation()
    {
        alignment=null;
        batchVerified=false;
        fastVerified=false;
        matchedAt=unchangedAt=null;
        if(Pending!=null)retryBlocked=true;
    }
    public bool Expired(long now)=>Pending!=null && now-SentAt>=9000;

    // Compare the entire visible inventory, allowing only the two named cells
    // to differ. Never accept a third stack changing, even of the same kind.
    private bool MergeLayout(Stack?[] bag,Stack?[]? remote,Transfer step,Stack? from,Stack? to)
    {
        bool Equal(string key,Stack?[]? actual)
        {
            var slots=Expected[key];
            if(actual==null || actual.Length!=slots.Length)return false;
            for(int i=0;i<slots.Length;i++)
            {
                var c=new Cell(key,i);
                if(actual[i]!=(c==step.From?from:c==step.To?to:slots[i]))return false;
            }
            return true;
        }
        return Equal("bag",bag) && (Current.Key=="bag" || Equal(Current.Key,remote));
    }
    // Only code 6 on a merge is eligible. No game updates, no other edits,
    // no change of physical slots and no partial acknowledgement are allowed.
    public bool CanRetry(long now)=>Pending is {Merging:true} && Result==6 && !Retried &&
        !retryBlocked && original!=null && ErrorToast=="" && !Expired(now) &&
        now-SentAt>=2000 && unchangedAt is {} at && now-at>=1000;
    public bool RetryMerge(Stack?[] bag,Stack?[]? remote,MoveSlots slots,long now,Func<int> issue)
    {
        if(!CanRetry(now) || Pending is not {} m)return false;
        if(slots!=original || !MergeLayout(bag,remote,m,m.Item,m.Other))
        {
            retryBlocked=true;
            return false;
        }
        Retried=true;
        ResetObservation();
        SentAt=now;
        Result=issue();
        return true;
    }
    public bool Acknowledged(Stack?[] bag,Stack?[]? remote,long now)
    {
        fastVerified=false;
        batchVerified=false;
        if(Pending==null || Expired(now))return false;
        if(PendingCount>1)return CheckBatch(bag,remote,now);
        bool normal=Match(bag,remote);
        var m=Pending;
        if(!normal && m.Ordinary && m.Other==null)
            return ObserveAlignment(bag,remote,now);
        if(alignment!=null)ResetObservation();
        var merged=Expected[m.To.Key][m.To.Slot];
        bool reverse=!normal && m.Merging && m.From.Key=="bag" && m.To.Key=="bag" &&
            MergeLayout(bag,remote,m,merged,null);
        if(!normal && !reverse)
        {
            matchedAt=null;
            if(m.Merging && Result!=0 && MergeLayout(bag,remote,m,m.Item,m.Other))unchangedAt??=now;
            else ResetObservation();
            return false;
        }
        unchangedAt=null;retryBlocked=true;
        if(Result==0 && normal && !Retried)
        {
            if(!FastCheck)return now-SentAt>=350;
            // Never rely on a single early (potentially optimistic) client update.
            if(now-SentAt<120)return false;
            matchedAt??=now;
            fastVerified=now-SentAt>=240 && now-matchedAt>=120;
            return fastVerified;
        }
        if(reverse!=reversed){ResetObservation();reversed=reverse;}
        matchedAt??=now;
        if(now-matchedAt<350)return false;
        if(reverse)
        {
            // The combined stack ended up in the source cell. Route the whole
            // stack to the now empty goal before using the remaining schedule.
            Current.Moves.Insert(Index+1,new(m.From,m.To,merged!,null));
            Expected["bag"][m.From.Slot]=merged;
            Expected["bag"][m.To.Slot]=null;
        }
        return true;
    }
    public bool Done=>Visit>=Path.Visits.Count;
    public Batch Current=>Path.Visits[Visit];
    public string Description="重新读取并核对全部库存";
    public bool Verify(Dictionary<string,Stack?[]> captured)=>
        captured.Count==Expected.Count && Expected.All(x=>captured.TryGetValue(x.Key,out var a)&&a.SequenceEqual(x.Value));

    public void Sent(Transfer step,long now,int result=0,MoveSlots? slots=null)
    {
        if(Pending!=null || step!=Current.Moves[Index])throw new InvalidOperationException("当前步骤尚未确认。");
        step.Apply(Expected);
        ResetMergeDelay();ResetObservation();
        Pending=step;SentAt=now;Result=result;original=slots;
        PendingCount=1;
        fastPending=Fast && result==0 && step.Ordinary && Index+1<Current.Moves.Count;
        retryBlocked=Retried=DataWaiting=false;
    }
    // Before the first request at a warehouse only. Venture rewards and token
    // consumption may change unrelated slots. Never reselect an approved source.
    public bool RefreshPickup(Stack?[] bag,Stack?[]? remote,out string problem)
    {
        problem="装备取件不在可重新核对的仓库起点。";
        if(VisitDrift!=PreviewDrift.Visit || Path.GearIds is not {} protectedIds ||
           remote==null || Current.Key=="bag" || !Path.OnDemand || Recovering)return false;
        bool Unchanged(string key,Stack?[] actual)
        {
            var prior=Expected[key];
            if(prior.Length!=actual.Length)return false;
            for(int i=0;i<actual.Length;i++)
                if(prior[i]!=actual[i] &&
                   (prior[i] is {} a && protectedIds.Contains(a.Id) || actual[i] is {} b && protectedIds.Contains(b.Id)))
                    return false;
            return true;
        }
        problem="确认过的装备、箱子、产物或来源格已变化。";
        if(!Unchanged("bag",bag) || !Unchanged(Current.Key,remote))return false;
        int need=Path.Visits.Skip(Visit).Sum(v=>v.Moves.Count)+Path.MinimumFree;
        int free=bag.Count(x=>x==null);
        if(free<need){problem=$"取件和开箱共需 {need} 个背包空格，当前只剩 {free} 个。";return false;}
        var goal=Schedule.Copy(Expected);
        goal["bag"]=bag.ToArray();
        goal[Current.Key]=remote.ToArray();
        var visits=Path.Visits.Take(Visit).ToList();
        foreach(var batch in Path.Visits.Skip(Visit))
        {
            List<Transfer> moves=[];
            foreach(var step in batch.Moves)
            {
                if(step.From.Key!=batch.Key || step.To.Key!="bag" || step.Other!=null ||
                   step.Split!=0 || step.Item.Count!=1 || !protectedIds.Contains(step.Item.Id) ||
                   goal[batch.Key][step.From.Slot]!=step.Item || goal["bag"].Any(s=>s?.Id==step.Item.Id))return false;
                var move=step with{To=new("bag",Array.IndexOf(goal["bag"],null))};
                move.Apply(goal);moves.Add(move);
            }
            visits.Add(new(batch.Key,moves));
        }
        Expected["bag"]=bag.ToArray();
        Expected[Current.Key]=remote.ToArray();
        Path=Path with{Visits=visits,Goal=goal};
        problem="";
        return true;
    }

    public bool Match(Stack?[] bag,Stack?[]? remote)
    {
        if(Current.Key!="bag" && (remote==null || !remote.SequenceEqual(Expected[Current.Key])))return false;
        if(bag.SequenceEqual(Expected["bag"]))return true;
        if(Pending is not {Split:>0} split) return false;
        // The game's split command chooses its own empty slot. Only accept the exact new stack
        // and unchanged contents everywhere else, then route it back to the rehearsed position.
        var goal=Expected["bag"];
        int to=split.To.Slot;
        if(bag.Length!=goal.Length || bag[to]!=null || goal[to]==null) return false;
        int actual=-1;
        for(int i=0;i<goal.Length;i++)
        {
            if(i==to || goal[i]==bag[i])continue;
            if(actual!=-1 || goal[i]!=null || bag[i]!=goal[to])return false;
            actual=i;
        }
        if(actual<0)return false;
        Current.Moves.Insert(Index+1,new(new("bag",actual),split.To,goal[to]!,null));
        goal[actual]=goal[to];goal[to]=null;
        return true;
    }
    public void Confirm(long now)
    {
        if(Pending==null)throw new InvalidOperationException("未发出操作。");
        if(PendingCount>1 && (!batchVerified || Expired(now)))throw new InvalidOperationException("整批操作尚未确认。");
        if(alignment!=null)
        {
            if(!batchVerified || Expired(now))throw new InvalidOperationException("实际落格尚未稳定。");
            Current.Moves.InsertRange(Index+PendingCount,alignment.Moves);
            Expected["bag"]=alignment.Bag;
            if(alignment.Remote is {} remote)Expected[Current.Key]=remote;
        }
        if(PendingCount>1){Batches++;BatchedMoves+=PendingCount;}
        var completed=Pending;
        var issued=original;
        Metrics.NotifyVerified(this,PendingCount);
        Index+=PendingCount;Completed+=PendingCount;PendingCount=0;
        Pending=null;Trace=ErrorToast="";Result=0;LastProgress=now;
        fastPending=false;
        Retried=reversed=DataWaiting=false;original=null;ResetObservation();
        if(completed.From.Key==ArmoryLayout.Key && completed.To.Key=="bag")
            RecordArmoryReceipt(completed,issued);
    }
}
