namespace CrossSort;

// A dedicated snapshot, independent of the UI toggle and of the mutable
// Expected state. A null cell is the only place a transfer may touch.
internal sealed class TransitBag(Stack?[] bag)
{
    private readonly Stack?[] reserved=bag.ToArray();
    internal bool Protected(int slot)=>reserved[slot]!=null;
    internal Stack?[] Restored()=>reserved.ToArray();

    internal void Check(Stack?[] live)
    {
        if(live.Length!=reserved.Length || reserved.Where((x,i)=>x!=null && x!=live[i]).Any())
            throw new InvalidOperationException("背包原有物品、数量或位置发生变化，已停止中转。");
    }

    // At a clean bell/warehouse handoff only. Protect fresh venture rewards,
    // even if they are identical to a stack in transit. Never adopt unknown
    // items as cargo or turn a lost delivery into a new bag reservation.
    internal TransitBag Refresh(Stack?[] expected,Stack?[] live,bool started)
    {
        Check(expected);
        if(live.Length!=reserved.Length)throw new InvalidOperationException("背包容量发生变化。");
        var next=Restored();
        for(int i=0;i<next.Length;i++)
        {
            if(Protected(i))
            {
                if(started && live[i]!=reserved[i])
                    throw new InvalidOperationException($"背包第 {i+1} 格原物品已变化，已停止中转。");
                next[i]=live[i];
            }
            else if(expected[i]==null)next[i]=live[i];
            else if(expected[i]!=live[i])
                throw new InvalidOperationException($"背包第 {i+1} 格中转物品已变化，无法安全续排。");
        }
        return new(next);
    }

    internal bool SameAs(TransitBag other)=>reserved.SequenceEqual(other.reserved);
    internal void Guard(Transfer move)
    {
        if(move.From.Key=="bag" && Protected(move.From.Slot) ||
           move.To.Key=="bag" && Protected(move.To.Slot))
            throw new InvalidOperationException("中转步骤触及背包原有物品，已阻止操作。");
    }

    // Lock only the private simulation. Live snapshots must retain the
    // game's actual flags for slot comparisons, retries and final checks.
    internal Stack?[] Mask(Stack?[] live)
    {
        Check(live);
        return live.Select((x,i)=>Protected(i)?x! with{Locked=true}:x).ToArray();
    }

    internal Schedule Verify(Schedule path)
    {
        Check(path.Before["bag"]);
        if(!path.Goal["bag"].SequenceEqual(reserved))
            throw new InvalidOperationException("中转结束后背包无法恢复原布局，已取消。");
        var state=Schedule.Copy(path.Before);
        foreach(var step in path.Visits.SelectMany(v=>v.Moves))
        {
            Guard(step);
            step.Apply(state);
        }
        if(path.Goal.Any(p=>!state[p.Key].SequenceEqual(p.Value)))
            throw new InvalidOperationException("中转步骤与仓库预览不符，已取消。");
        return path with{Transit=this};
    }
}
