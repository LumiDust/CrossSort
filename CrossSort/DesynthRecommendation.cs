namespace CrossSort;

// 仅保存编号和装备快照。主手到双戒指共 13 格，忽略空腰带槽，不读取职业石。
internal sealed class DesynthRecommendation
{
    internal const int Slots=13;
    private readonly uint[] before=new uint[Slots];
    private readonly uint[] protectedItems=new uint[Slots];
    private HashSet<uint>? upgrades;
    private long inventoryAt;
    internal bool Pending {get;private set;}
    internal bool Ready {get;private set;}

    internal void Reset()
    {
        Pending=Ready=false;
        upgrades=null;
    }

    internal bool Begin(ReadOnlySpan<uint> current,long stamp,bool confirming=false)
    {
        if(Pending || Ready || current.Length!=Slots || current[0]==0)return false;
        // 确认前要重新计算，也要核实从选中这一件到现在库存和穿戴没有变化。
        if(confirming && (inventoryAt!=stamp || !current.SequenceEqual(before)))return false;
        current.CopyTo(before);
        inventoryAt=stamp;
        Pending=true;
        return true;
    }

    internal bool Matches(uint job,uint reportedJob,ReadOnlySpan<uint> current,long stamp)=>
        (Pending || Ready) && job!=0 && reportedJob==job && inventoryAt==stamp && current.SequenceEqual(before);

    internal bool Verify(uint job,uint reportedJob,ReadOnlySpan<uint> current,ReadOnlySpan<uint> result,long stamp,
        IReadOnlySet<uint>? candidates)
    {
        if(!Matches(job,reportedJob,current,stamp) || result.Length!=Slots || result[0]==0)return false;
        if(Pending && (candidates==null || candidates.Any(id=>id is <=19 or >=1000000)))return false;
        for(int i=0;i<Slots;i++)
        {
            if(i==5)continue;
            if(result[i]>=2000000 || result[i]%1000000==0 && (result[i]!=0 || current[i]!=0))return false;
            uint id=result[i]%1000000;
            if(Ready && protectedItems[i]!=id)return false;
            protectedItems[i]=id;
        }
        if(Pending)upgrades=new(candidates!);
        Pending=false;
        return Ready=true;
    }

    internal bool Protects(uint item)=>!Ready || upgrades==null ||
        protectedItems.Contains(item%1000000) || upgrades.Contains(item%1000000);
}
