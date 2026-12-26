namespace CrossSort;

internal sealed partial class TransferRun
{
    public int Width=1;
    public int Limit=>Fast && Width is >=2 and <=5 ? Width : 1;
    public int PendingCount {get;private set;}
    public int Batches {get;private set;}
    public int BatchedMoves {get;private set;}
    private bool batchVerified;
    private readonly MoveSlots[] submitted=new MoveSlots[5];

    // A candidate may pass a deferred move only if the two commute. Check
    // every earlier step, including those that were not picked for this group.
    // Never move a withdrawal ahead of a deposit that frees staging space.
    private List<int> IndependentIndices()
    {
        var moves=Current.Moves;
        var indices=new List<int>(Limit){Index};
        bool skippedDeposit=false;
        for(int i=Index+1;i<Math.Min(moves.Count,Index+16) && indices.Count<Limit;i++)
        {
            var m=moves[i];
            if(!m.Ordinary || m.Remote!=null && m.Remote!=Current.Key) break;
            bool ok=!(skippedDeposit && m.From.Key!="bag" && m.To.Key=="bag");
            for(int j=Index;j<i && ok;j++)ok=m.IndependentOf(moves[j]);
            if(ok)indices.Add(i);
            else if(m.From.Key=="bag" && m.To.Key!="bag")skippedDeposit=true;
        }
        return indices;
    }

    // Both delegates execute synchronously on the framework thread. Resolve
    // every pair before the first native call. Never wait between submissions.
    public bool TryBatch(long now,Func<Transfer,MoveSlots?> prepare,Func<Transfer,MoveSlots,int> issue)
    {
        if(Pending!=null || Done || Limit==1 || Index+1>=Current.Moves.Count)return false;
        var moves=Current.Moves;
        if(!moves[Index].Ordinary)return false;
        var indices=IndependentIndices();
        if(indices.Count<2)return false;
        var cells=new HashSet<(int,ushort)>();
        var pairs=new List<MoveSlots>(indices.Count);
        foreach(int i in indices)
        {
            var step=moves[i];
            if(step.Remote!=null && step.Remote!=Current.Key ||
               Expected[step.From.Key][step.From.Slot]!=step.Item || Expected[step.To.Key][step.To.Slot]!=step.Other)
                throw new InvalidOperationException("批次与当前仓库或库存不一致。");
            if(prepare(step) is not {} p)break;
            if(!cells.Add((p.From,p.I)) || !cells.Add((p.To,p.J)))
                throw new InvalidOperationException("批次包含重复的实际格位，未发送。");
            pairs.Add(p);
        }
        if(pairs.Count<2)return false;

        // Stable promotion leaves all unselected moves in their original order.
        // Earlier promotions do not affect the indices of later selected moves.
        for(int k=1;k<pairs.Count;k++)
        {
            int i=indices[k];
            if(i==Index+k)continue;
            var step=moves[i];
            moves.RemoveAt(i);moves.Insert(Index+k,step);
        }
        for(int k=0;k<pairs.Count;k++)
        {
            var step=moves[Index+k];
            submitted[k]=pairs[k];
            int rc=issue(step,pairs[k]);
            if(k==0)Sent(step,now,rc,pairs[k]);
            else
            {
                step.Apply(Expected);
                PendingCount++;
                Result=rc;
            }
            // Include a rejected call in the expected state in case it took
            // effect late. Do not submit the remaining suffix or retry the batch.
            if(rc!=0 || ErrorToast!="")break;
        }
        return true;
    }

    // The client queue must already be empty. Partial, stale, or out-of-order
    // updates cannot advance the cursor, even if some individual pairs match.
    private bool CheckBatch(Stack?[] bag,Stack?[]? remote,long now)
    {
        if(!Match(bag,remote))return ObserveAlignment(bag,remote,now);
        if(alignment!=null)ResetObservation();
        matchedAt??=now;
        long interval=Result==0 && ErrorToast==""?120:350;
        batchVerified=now-SentAt>=350 && now-matchedAt>=interval;
        return batchVerified;
    }

    private sealed record AlignmentPlan(Stack?[] Bag,Stack?[]? Remote,List<Transfer> Moves);
    private AlignmentPlan? alignment;
    public int AlignmentCount=>alignment?.Moves.Count??0;

    // The game can remap empty cells even during a move within the same bag.
    // All physical sources and swaps must be exact. Only whole stacks destined for
    // empty cells can be realigned, and never recursively.
    private bool ObserveAlignment(Stack?[] bag,Stack?[]? remote,long now)
    {
        matchedAt=null;
        if(Result!=0 || ErrorToast!="" || (remote==null)!=(Current.Key=="bag") || Pending==null)
        {alignment=null;return false;}
        // Revalidate the physical mapping on every observation. Identical
        // displayed stacks alone do not prove the same native slots were used.
        var corrections=new List<Transfer>();
        if(!Align("bag",bag,corrections) || remote!=null && !Align(Current.Key,remote,corrections) || corrections.Count==0)
        {alignment=null;return false;}
        if(alignment!=null && alignment.Bag.SequenceEqual(bag) &&
            (remote==null ? alignment.Remote==null : alignment.Remote?.SequenceEqual(remote)==true))
        {
            batchVerified=now-alignmentSince>=350;
            return batchVerified;
        }
        alignment=new(bag.ToArray(),remote?.ToArray(),corrections);
        alignmentSince=now;
        return false;
    }
    private long alignmentSince;

    // A vacated display cell can be rebound to another move's physical
    // destination. Require both local moves to be independently accounted for.
    private bool ReusedSource(string key,int slot,Stack?[] actual)
    {
        if(PendingCount<2 || LocatePhysical==null || actual[slot] is not {} found)return false;
        bool vacated=false,landed=false;
        for(int k=0;k<PendingCount;k++)
        {
            var step=Current.Moves[Index+k];
            if(step.From.Key!=key || step.To.Key!=key || !step.Ordinary || step.Other!=null)continue;
            if(step.From.Slot!=slot && step.Item!=found)continue;
            var pair=submitted[k];
            int from=LocatePhysical(key,pair.From,pair.I);
            int to=LocatePhysical(key,pair.To,pair.J);
            if((uint)from>=actual.Length || (uint)to>=actual.Length ||
                actual[from]!=null || actual[to]!=step.Item)return false;
            if(step.From.Slot==slot)vacated=true;
            else if(to==slot && step.Item==found)landed=true;
        }
        return vacated && landed;
    }

    private bool Align(string key,Stack?[] actual,List<Transfer> corrections)
    {
        var expected=Expected[key];
        if(actual.Length!=expected.Length)return false;
        if(actual.SequenceEqual(expected))return true;
        var targets=new Dictionary<int,Stack>();
        var sources=new HashSet<int>();
        for(int i=0;i<PendingCount;i++)
        {
            var m=Current.Moves[Index+i];
            if(m.From.Key==key)sources.Add(m.From.Slot);
            if(m.To.Key==key && m.Ordinary && m.Other==null)
                targets.Add(m.To.Slot,m.Item);
        }
        if(targets.Count==0)return false;
        for(int i=0;i<actual.Length;i++)
        {
            if(actual[i]==expected[i])continue;
            if(sources.Contains(i) && !ReusedSource(key,i,actual) || expected[i]!=null && !targets.ContainsKey(i) ||
                actual[i] is {} found && !targets.ContainsValue(found))return false;
        }

        // Rehearse same-container moves into holes first. A closed cycle can
        // only swap different incoming IDs. The whole original layout must result.
        var sim=actual.ToArray();
        while(true)
        {
            int dest=targets.Keys.FirstOrDefault(i=>sim[i]==null,-1);
            if(dest<0)dest=targets.Keys.FirstOrDefault(i=>sim[i]!=expected[i],-1);
            if(dest<0)return sim.SequenceEqual(expected);
            var item=targets[dest];
            int src=-1;
            for(int j=0;j<sim.Length;j++)
                if(sim[j]==item && sim[j]!=expected[j]){src=j;break;}
            if(src<0 || sim[dest]?.Id==item.Id)return false;
            corrections.Add(new(new(key,src),new(key,dest),item,sim[dest]){Alignment=true});
            (sim[src],sim[dest])=(sim[dest],sim[src]);
        }
    }
}
