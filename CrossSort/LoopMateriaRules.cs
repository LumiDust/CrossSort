namespace CrossSort;

internal enum MateriaStep { Preparing,Opening,Scan,Confirm,Verify,Closing }

// Poll renews the IPC lease, never the deadline for the current game operation.
internal class MateriaTiming(long started)
{
    internal MateriaStep Step {get;private set;}=MateriaStep.Preparing;
    internal long Next=started;
    private long deadline=started+12000;
    internal bool Expired(long now)=>now>=deadline;
    internal void Enter(MateriaStep step,long now)
    {
        Step=step;
        Next=now+250;
        deadline=now+12000;
    }
}

internal readonly record struct LoopMateriaPiece(int Slot,uint Id,bool Hq,ulong Crafter,ushort Bond)
{
    internal bool Eligible=>Slot is >=0 and <=12 and not 5 && Id!=0 && Bond==10000;
}

internal enum LoopMateriaResult { Pending,Verified,Invalid }

internal static class LoopMateriaRules
{
    internal static bool Matches(string name,string displayed,bool hq)
        => name.Length!=0 && (displayed==name || hq && displayed.EndsWith('\uE03C') && displayed[..^1].TrimEnd()==name);

    // 装备更新与魔晶石入包可在不同帧到达。仅接受同一格的原装备和恰好一颗新增魔晶石。
    internal static LoopMateriaResult Check(LoopMateriaPiece before,LoopMateriaPiece after,
        Dictionary<uint,int> oldBag,Dictionary<uint,int> newBag)
    {
        if(!before.Eligible || before with { Bond=after.Bond }!=after || after.Bond>10000)
            return LoopMateriaResult.Invalid;
        int added=0;
        foreach(var (item,count) in oldBag)
            if(newBag.GetValueOrDefault(item)<count)return LoopMateriaResult.Invalid;
        foreach(var (item,count) in newBag)
        {
            added+=count-oldBag.GetValueOrDefault(item);
            if(added>1)return LoopMateriaResult.Invalid;
        }
        return added==1 && after.Bond<10000?LoopMateriaResult.Verified:LoopMateriaResult.Pending;
    }
}
