namespace CrossSort;

internal enum RecoveryPhase { None, Settling, Reading, Checking, Planning }
internal enum PreviewDrift { None, Start, Visit, Bell }

internal sealed partial class TransferRun
{
    public const int RecoveryLimit=3;
    public bool AutoRecover=true;
    public int Recoveries {get;private set;}
    public int Refreshes {get;private set;}
    public bool Refreshing=>Path.OnDemand && Drift!=PreviewDrift.None;
    public Stack?[]? OriginalBag {get;private init;}
    public string ObservedKey=>Drift is PreviewDrift.Start or PreviewDrift.Bell?"bag":Current.Key;

    // The list has settled, but no retainer has been selected yet. Rebuild
    // from the observed bag plus the last verified state of all other stores.
    public bool AtBellBoundary=>Path.OnDemand && Path.GearIds==null && VisitDrift==PreviewDrift.Visit &&
        Current.Key is not ("bag" or "bird" or ArmoryLayout.Key);
    public bool BellBagChanged(Stack?[] bag)=>AtBellBoundary && !Expected["bag"].SequenceEqual(bag);

    // Only a clean visit boundary can combine live observations with the
    // expected post-transfer state of previously visited and untouched stores.
    public Dictionary<string,Stack?[]> RefreshScope(Stack?[] bag,Stack?[]? remote)
    {
        if(!Refreshing || Recovery!=RecoveryPhase.Checking || Pending!=null ||
            bag.Length!=Expected["bag"].Length ||
            (ObservedKey=="bag"?remote!=null:remote?.Length!=Expected[ObservedKey].Length))
            throw new InvalidOperationException("当前仓库尚未核对完整。");
        var snapshot=Schedule.Copy(Expected);
        snapshot["bag"]=bag.ToArray();
        if(remote!=null)snapshot[ObservedKey]=remote.ToArray();
        return snapshot;
    }
    public RecoveryPhase Recovery {get;private set;}
    public bool Recovering=>Recovery!=RecoveryPhase.None;
    public PreviewDrift Drift {get;private set;}
    public PreviewDrift VisitDrift=>UsingPreview && Executing && !Done && Index==0 && Pending==null
        ?PreviewDrift.Visit:PreviewDrift.None;
    public int PriorConfirmed {get;private set;}
    public int TotalConfirmed=>PriorConfirmed+Completed;
    public string? OnlyRetainer {get;init;}
    public HashSet<uint>? RestockIds {get;init;}
    public RecipeBatch? Notebook {get;init;}
    public long RecoverySince {get;private set;}
    private Stack?[]? stableBag;
    private long stableAt;

    // Called only by the recoverable inventory/timeout paths. Cancellation,
    // game refusals and changes of context always bypass this entry point.
    public bool TryRecover(long now,PreviewDrift drift=PreviewDrift.None)
    {
        bool atStart=drift==PreviewDrift.Start;
        bool refresh=Path.OnDemand && drift!=PreviewDrift.None;
        // An ambiguous in-flight selected stack must never be replaced by an
        // identical sibling during a retry. Ordinary moves still support recovery.
        if(Path.HasDeposits && drift==PreviewDrift.None && Path.Visits.Skip(Visit)
            .SelectMany((v,i)=>v.Moves.Skip(i==0?Index:0)).Any(m=>m.Pick!=null))return false;
        if(Recovering || (refresh?Refreshes>=Path.Before.Count+1:!AutoRecover || Recoveries-Refreshes>=RecoveryLimit) ||
           (atStart?(!UsingPreview || Executing || Visit!=0 || Completed!=0 || Pending!=null):!Executing) ||
           drift==PreviewDrift.Visit && VisitDrift!=PreviewDrift.Visit ||
           drift==PreviewDrift.Bell && !AtBellBoundary ||
           Result!=0 || ErrorToast.Length!=0)return false;
        Drift=drift;
        if(atStart)StartedAt=now;
        Executing=false;
        Recoveries++;
        if(refresh)Refreshes++;
        Recovery=RecoveryPhase.Settling;
        RecoverySince=now;
        stableBag=null;
        Description=drift==PreviewDrift.Bell?"轮询后背包有变化，正在复核库存":"暂停发送，等待游戏库存队列清空";
        return true;
    }

    public bool StableBag(Stack?[]? bag,long now)
    {
        if(bag==null){stableBag=null;return false;}
        if(stableBag==null || !stableBag.SequenceEqual(bag))
        {
            stableBag=bag.ToArray();stableAt=now;return false;
        }
        return now-stableAt>=600;
    }

    // A timed-out batch can finish after the deadline. Keep this window
    // only if every involved inventory exactly matches a subset of its commands.
    internal bool CanResumeHere=>Recovery==RecoveryPhase.Settling && Drift==PreviewDrift.None &&
        !Done && Pending is {Ordinary:true} &&
        Result==0 && ErrorToast=="" && !Retried && AlignmentCount==0 &&
        !Path.HasDeposits && Path.GearIds==null && Path.Merge==null && RestockIds==null;

    // Leave time for the ordinary reread path if the open window never
    // supplies two stable snapshots. The caller still waits for an idle queue.
    internal bool CheckOpenWindow(long now)=>CanResumeHere && Expired(now) && now-RecoverySince<5000;

    internal bool TryResumeHere(Stack?[] bag,Stack?[]? remote,long now)
    {
        if(!CheckOpenWindow(now) || !StableBag(bag,now))return false;
        bool local=Current.Key=="bag";
        if(Expected["bag"].Length!=bag.Length ||
           (local?remote!=null:Expected[Current.Key].Length!=remote?.Length))return false;
        var snapshot=new Dictionary<string,Stack?[]>{{"bag",Expected["bag"].ToArray()}};
        if(!local)snapshot[Current.Key]=Expected[Current.Key].ToArray();
        var landed=new List<Transfer>();
        var remaining=new List<Transfer>();
        Stack? Observed(Cell c)=>(c.Key=="bag"?bag:remote!)[c.Slot];
        for(int i=0;i<PendingCount;i++)
        {
            var op=Current.Moves[Index+i];
            if(!op.Ordinary || op.Remote!=null && op.Remote!=Current.Key)return false;
            var a=op.From;var b=op.To;
            if(Observed(a)==op.Item && Observed(b)==op.Other)
            {
                snapshot[a.Key][a.Slot]=op.Item;
                snapshot[b.Key][b.Slot]=op.Other;
                remaining.Add(op);
            }
            else landed.Add(op);
        }
        if(landed.Count==0 || !bag.SequenceEqual(snapshot["bag"]) ||
           !local && !remote!.SequenceEqual(snapshot[Current.Key]))return false;
        // TryBatch submits pairwise independent moves. A stable partition
        // preserves the original order of all outstanding work.
        Current.Moves.RemoveRange(Index,PendingCount);
        Current.Moves.InsertRange(Index,remaining);
        Current.Moves.InsertRange(Index,landed);
        Expected["bag"]=snapshot["bag"];
        if(!local)Expected[Current.Key]=snapshot[Current.Key];
        if(PendingCount>1){Batches++;BatchedMoves+=landed.Count;}
        Metrics.OnVerified?.Invoke(this,landed.Count);
        Index+=landed.Count;Completed+=landed.Count;
        Pending=null;PendingCount=0;Trace="";fastPending=DataWaiting=false;original=null;
        ResetObservation();ResetMergeDelay();
        Width=1;LastProgress=now;Recovery=RecoveryPhase.None;Executing=true;
        Metrics.ResumedHere++;
        Description=$"当前仓库已核实 {landed.Count} 步，本批剩余 {remaining.Count} 步";
        return true;
    }

    public void BeginReread()
    {
        Metrics.Rereads++;
        Recovery=RecoveryPhase.Reading;
        Description=Drift!=PreviewDrift.None?"预览库存发生变化，重读原范围后重算剩余步骤":"正在重新读取原整理范围，暂不移动物品";
        stableBag=null;
    }

    public void FinishReread(long now)
    {
        Recovery=RecoveryPhase.Checking;
        RecoverySince=now;
        Description="正在核对背包和已读仓库";
    }

    public void BeginReplan(long now)
    {
        Recovery=RecoveryPhase.Planning;
        RecoverySince=now;
        Description=RestockIds!=null?"正在按已有材料和品质要求重算补货缺口":
            Path.Quick?"正在重算背包可存余量和入库仓库":
            Path.Merge!=null?"正在核对所选物品和合堆目标":"正在根据实读库存重新规划剩余步骤";
    }

    // Compare full stacks, including quality, count and flags. Only the
    // independent commands in flight can be missing from Expected. Positions
    // may change; ownership of unrelated stacks must not change.
    private bool ExplainedByPending(Dictionary<string,Stack?[]> actual)
    {
        static Dictionary<Stack,int> Counts(Stack?[] a)=>
            a.OfType<Stack>().GroupBy(x=>x).ToDictionary(g=>g.Key,g=>g.Count());
        var changed=Expected.Keys.Where(k=>k=="bag" || PendingCount>0 && k==Current.Key ||
            !Expected[k].SequenceEqual(actual[k])).ToArray();
        var counts=changed.ToDictionary(k=>k,k=>Counts(actual[k]));
        var simulated=Schedule.Copy(Expected);
        for(int mask=0;mask<(1<<PendingCount);mask++)
        {
            for(int i=0;i<PendingCount;i++)
            {
                var op=Current.Moves[Index+i];
                bool omitted=(mask & (1<<i))!=0;
                simulated[op.From.Key][op.From.Slot]=omitted?op.Item:Expected[op.From.Key][op.From.Slot];
                simulated[op.To.Key][op.To.Slot]=omitted?op.Other:Expected[op.To.Key][op.To.Slot];
            }
            bool match=true;
            foreach(string key in changed)
            {
                var candidate=Counts(simulated[key]);
                if(candidate.Count==counts[key].Count &&
                    candidate.All(e=>counts[key].GetValueOrDefault(e.Key)==e.Value))continue;
                match=false;break;
            }
            if(match)return true;
        }
        return false;
    }

    private void CheckScope(Dictionary<string,Stack?[]> actual)
    {
        if(Recovery!=RecoveryPhase.Planning || actual.Count!=Path.Before.Count ||
           Path.Before.Any(e=>!actual.TryGetValue(e.Key,out var a) || a.Length!=e.Value.Length))
            throw new InvalidOperationException("重新读取的仓库范围或容量不符。");
        foreach(var (key,prior) in Expected)
            for(int i=0;i<prior.Length;i++)
                if(prior[i]?.Locked==true && prior[i]!=actual[key][i] &&
                    !(Refreshing && key==ObservedKey && key!="bag"))
                    throw new InvalidOperationException("受保护的物品或格位已改变。");
    }

    internal TransitBag? TransitFor(Stack?[] actual)
    {
        if(Path.Transit is not {} transit)return null;
        if(Refreshing && Pending==null)
            return transit.Refresh(Expected["bag"],actual,TotalConfirmed!=0);
        transit.Check(actual);
        return transit;
    }

    // A fresh layout is allowed only at a clean visit boundary. Never use
    // this to explain away an in-flight transfer or a partial batch.
    public bool NeedsAllocation(Dictionary<string,Stack?[]> actual)
    {
        CheckScope(actual);
        if(TransitFor(actual["bag"])!=null && Refreshing && Pending==null &&
           !Expected["bag"].SequenceEqual(actual["bag"]))return true;
        if(Path.Quick || Path.Merge!=null || RestockIds!=null && Drift!=PreviewDrift.None)
        {
            if(Path.Merge!=null && TotalConfirmed>0 && Drift!=PreviewDrift.None &&
               !Expected["bag"].SequenceEqual(actual["bag"]))
                throw new InvalidOperationException("中转期间背包变化，请重新选择合堆物品。");
            if((Drift==PreviewDrift.None || Pending!=null) && !ExplainedByPending(actual))
                throw new InvalidOperationException("检测到本次操作以外的变化，已停止。");
            return true;
        }
        return Drift!=PreviewDrift.None && Pending==null && (Path.HasDeposits || !ExplainedByPending(actual) ||
            Refreshing && Expected[ObservedKey].Where((x,i)=>x?.Locked==true && x!=actual[ObservedKey][i]).Any());
    }

    // Pure managed data only. Do not resume at the old command index: a
    // partially committed batch may have landed out of order.
    public Schedule Replan(Dictionary<string,Stack?[]> actual,Plan? allocation=null)
    {
        CheckScope(actual);
        if(allocation!=null && (!NeedsAllocation(actual) || allocation.Warnings.Any(x=>x.StartsWith("预览未应用"))))
            throw new InvalidOperationException("无法按当前规则安全地重新分配仓库。");
        if(allocation==null && (Drift==PreviewDrift.None?!ExplainedByPending(actual):NeedsAllocation(actual)))
            throw new InvalidOperationException("发现本次整理以外的物品、品质、堆叠或归属变化。");
        if(!Refreshing && Recoveries-Refreshes>1 && Path.Before.All(e=>e.Value.SequenceEqual(actual[e.Key])))
            throw new InvalidOperationException("连续两次重新读取后库存没有进展，停止自动恢复。");
        if(Path.Merge!=null)
        {
            if(allocation?.Merge==null)throw new InvalidOperationException("合堆续排缺少已确认的合堆方案。");
            if(allocation.Warnings.Count>0)
                throw new InvalidOperationException("实读后已无法按确认方案合堆。"+allocation.Warnings[0]);
        }
        var stores=Path.Before.Keys.Select(k=>new Store(k,k,actual[k],default)).ToList();
        var transit=TransitFor(actual["bag"]);
        var proposal=allocation??new Plan(Path.Goal,[]){Transit=transit,WarehouseSort=Path.WarehouseSort,PartialSort=Path.PartialSort};
        if(Path.PartialSort && !proposal.PartialSort)
            throw new InvalidOperationException("库存变化后需重新确认，部分整理不能自动扩大为全面调仓。");
        if(transit!=null && (proposal.Transit==null || !transit.SameAs(proposal.Transit)))
            throw new InvalidOperationException("续排改变了背包中转保护范围。");
        var next=TransferPlanner.Build(stores,proposal);
        if(Path.Merge is {} request && (next.Merge==null ||
           next.Merge.Targets.Any(p=>request.Targets.GetValueOrDefault(p.Key)!=p.Value)))
            throw new InvalidOperationException("合堆续排超出已确认的物品或仓库范围。");
        if(Path.Quick && !next.Quick)throw new InvalidOperationException("背包整理期间不能切换为全面整理。");
        if(Path.Target!=next.Target)throw new InvalidOperationException("续排目标与已确认的空位或归还清单不符。");
        if(RestockIds!=null)Restock.Validate(next,RestockIds);
        if(OnlyRetainer is {} only && next.Visits.Any(v=>v.Key!=only ||
            v.Moves.Any(m=>m.From.Key!=only || m.To.Key!=only || m.Merging || m.Split!=0)))
            throw new InvalidOperationException("剩余步骤超出单仓换位范围。");
        if(Refreshing && Drift==PreviewDrift.Visit && !Path.HasDeposits && RestockIds==null)
            next=PreferOpenRetainer(next,ObservedKey);
        return next with{OnDemand=Refreshing,HasDeposits=Path.HasDeposits || next.HasDeposits};
    }

    // A fresh plan can pick a different first retainer even when the open
    // one has independent work. Stay within this bell session and rehearse
    // every slot before allowing Rebind to reuse the current window.
    internal static Schedule PreferOpenRetainer(Schedule path,string open)
    {
        if(!path.WarehouseSort || path.Quick || path.HasDeposits || path.GearIds!=null ||
           path.Merge!=null || open is "bag" or "bird")return path;
        int start=path.Visits.FindIndex(v=>v.Key==open);
        int end=path.Visits.TakeWhile(v=>v.Key is not ("bag" or "bird")).Count();
        if(start<=0 || start>=end)return path;
        // Try just the open visit, then the whole remaining bell segment
        // (two independent cycles may share the same transit cells).
        foreach(int length in new[]{1,end-start}.Distinct())
        {
            var visits=new List<Batch>(path.Visits);
            var block=visits.GetRange(start,length);
            visits.RemoveRange(start,length);
            visits.InsertRange(0,block);
            var live=Schedule.Copy(path.Before);
            int minimum=live["bag"].Count(x=>x==null);
            try
            {
                foreach(var visit in visits)
                foreach(var move in visit.Moves)
                {
                    path.Transit?.Guard(move);
                    move.Apply(live);
                    if(move.From.Key=="bag" || move.To.Key=="bag")
                        minimum=Math.Min(minimum,live["bag"].Count(x=>x==null));
                }
            }
            catch(InvalidOperationException){continue;}
            if(minimum>=path.MinimumFree && path.Goal.All(p=>live[p.Key].SequenceEqual(p.Value)))
                return path with{Visits=visits,MinimumFree=minimum};
        }
        return path;
    }

    public TransferRun Resume(Schedule next)=>new(next,Owner,Zone)
    {
        UsingPreview=next.OnDemand,Refreshes=Refreshes,
        OriginalBag=TotalConfirmed==0?null:OriginalBag??Path.Before["bag"],
        AutoRecover=AutoRecover,Recoveries=Recoveries,OnlyRetainer=OnlyRetainer,RestockIds=RestockIds,Notebook=Notebook,
        PriorConfirmed=TotalConfirmed,StartedAt=StartedAt,Batches=Batches,BatchedMoves=BatchedMoves,
        LocatePhysical=LocatePhysical,Fast=Fast,Width=Refreshing?Width:1,Metrics=Metrics
    };
}
