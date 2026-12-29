using System.Text.Json;

namespace CrossSort;

// An outfit occupies one physical slot. Its stain bytes are not evidence
// about an individual piece. Old archives have no quality or safety metadata.
internal readonly record struct DresserSlot(int Slot,uint Id,uint OutfitId=0,byte? Stain0=null,byte? Stain1=null,
    bool? Referenced=null,bool? Hq=null)
{
    internal bool Restorable=>RestoreBlock=="";
    internal string RestoreBlock=>
        Slot is <0 or >=DresserCache.Capacity || Id is 0 or >=500_000?"投影台格位或物品编号无效":
        OutfitId!=0?"套装部件需在游戏内手动取出":
        Hq==null?"品质未知，请重新打开投影台":
        Stain0 is >0 || Stain1 is >0?"已染色，跳过取出":
        Stain0==null || Stain1==null?"染色状态未知，请重新打开投影台":
        Referenced==true?"同款装备被投影模板引用":
        Referenced==null?"投影模板未核实，请查看模板后返回投影台":"";
}
internal sealed record DresserSnapshot(DateTime Seen,IReadOnlyList<DresserSlot> Items)
{
    internal int UsedSlots {get;}=Items.Select(x=>x.Slot).Distinct().Count();
    private readonly Dictionary<uint,int> counts=Items.CountBy(x=>x.Id).ToDictionary();
    internal int Count(uint id)=>counts.GetValueOrDefault(id);
}

internal sealed class DresserCache(string directory,ulong owner)
{
    internal const int Capacity=800;
    private const int Parts=11;
    private sealed record Archive(int Version,ulong Owner,DateTime Seen,int UsedSlots,DresserSlot[] Items);
    private string FileName=>Path.Combine(directory,"dresser",owner+".json");
    private DresserSlot[]? candidate;
    private long candidateSince;
    internal ulong Owner=>owner;
    internal DresserSnapshot? Snapshot {get;private set;}
    internal bool Live {get;private set;}
    internal bool Legacy {get;private set;}

    // Plates store item IDs rather than box slots. Protect every copy of a
    // referenced base ID, including when the plate and box disagree on HQ.
    internal static HashSet<uint>? PlateIds(ReadOnlySpan<uint> ids)
    {
        if(ids.Length!=20*12)return null;
        HashSet<uint> referenced=[];
        foreach(uint raw in ids)
        {
            if(raw==0)continue;
            uint id=raw>=1_000_000?raw-1_000_000:raw;
            if(id is 0 or >=500_000)return null;
            referenced.Add(id);
        }
        return referenced;
    }

    internal bool CanRestore(DresserSlot expected,DresserSlot[] current)=>
        Live && Snapshot!=null && expected.Restorable && Snapshot.Items.SequenceEqual(current) && current.Contains(expected);

    // Read the full (unfiltered) physical array. A set row alone cannot prove
    // ownership of all its members. Query only the populated sheet columns.
    internal static DresserSlot[]? Capture(ReadOnlySpan<uint> ids,int used,
        Func<uint,uint[]?> outfit,Func<uint,int,bool> unlocked,
        ReadOnlySpan<byte> stain0=default,ReadOnlySpan<byte> stain1=default,IReadOnlySet<uint>? plates=null)
    {
        if(ids.Length!=Capacity || used is <0 or >Capacity)return null;
        var items=new List<DresserSlot>(used);
        int occupied=0;
        for(int i=0;i<ids.Length;i++)
        {
            uint id=ids[i];
            if(id==0)continue;
            if(id>=1_000_000)id-=1_000_000; // HQ
            if(id is 0 or >=500_000 || ++occupied>used)return null;
            if(outfit(id) is not {} parts)
            {
                items.Add(new(i,id,0,stain0.Length==Capacity?stain0[i]:null,
                    stain1.Length==Capacity?stain1[i]:null,plates?.Contains(id),ids[i]>=1_000_000));
                continue;
            }
            if(parts.Length!=Parts)return null;
            int before=items.Count;
            for(int p=0;p<parts.Length;p++)
                if(parts[p]!=0 && unlocked((uint)i,p))items.Add(new(i,parts[p],id));
            if(items.Count==before)return null;
        }
        return occupied==used?items.ToArray():null;
    }

    private static bool Valid(DresserSlot[] items)
    {
        if(items.Length>Capacity*Parts)return false;
        int first=0;
        for(int i=0;i<items.Length;i++)
        {
            var item=items[i];
            if(item.Slot is <0 or >=Capacity || item.Id is 0 or >=500_000 ||
               item.OutfitId>=500_000 || item.Id==item.OutfitId)return false;
            if(i==0 || item.Slot>items[i-1].Slot){first=i;continue;}
            if(item.Slot<items[i-1].Slot || item.OutfitId==0 || item.OutfitId!=items[first].OutfitId ||
               i-first>=Parts)return false;
            for(int p=first;p<i;p++)if(items[p].Id==item.Id)return false;
        }
        return true;
    }

    internal void Load()
    {
        ResetObservation();Snapshot=null;Legacy=false;
        if(owner==0 || !File.Exists(FileName))return;
        if(new FileInfo(FileName).Length>1048576)throw new InvalidDataException();
        var s=JsonSerializer.Deserialize<Archive>(File.ReadAllBytes(FileName));
        if(s==null || s.Version is not (1 or 2) || s.Owner!=owner || s.Seen.Kind!=DateTimeKind.Utc ||
           s.Seen==default || s.Seen>DateTime.UtcNow.AddMinutes(5) || s.Items==null || !Valid(s.Items))
            throw new InvalidDataException("投影台缓存无效。");
        if(s.Version==1)
            foreach(ref var item in s.Items.AsSpan())item=new(item.Slot,item.Id,item.OutfitId);
        var snapshot=new DresserSnapshot(s.Seen,s.Items);
        if(s.UsedSlots!=snapshot.UsedSlots)throw new InvalidDataException("投影台格数不符。");
        Snapshot=snapshot;Legacy=s.Version==1;
    }

    internal void ResetObservation(){candidate=null;Live=false;}

    // An empty dresser must stay loaded longer, since a zeroed buffer during
    // setup or teardown must never immediately replace a previous collection.
    internal bool Observe(DresserSlot[]? items,long now)
    {
        if(owner==0 || items==null || !Valid(items)){ResetObservation();return false;}
        if(candidate==null || !candidate.AsSpan().SequenceEqual(items))
        {
            candidate=items;candidateSince=now;Live=false;
            return false;
        }
        if(Live)return true;
        if(now-candidateSince<(items.Length==0?750:100))return false;
        Snapshot=new(DateTime.UtcNow,items);Legacy=false;
        var s=new Archive(2,owner,Snapshot.Seen,Snapshot.UsedSlots,items);
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        File.WriteAllBytes(FileName+".tmp",JsonSerializer.SerializeToUtf8Bytes(s));
        File.Move(FileName+".tmp",FileName,true);
        Live=true;
        return true;
    }
}
