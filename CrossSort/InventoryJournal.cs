using System.Text.Json;
namespace CrossSort;

// Observe only matching, complete snapshots taken on separate polls.
internal sealed class JournalBag
{
    private Stack?[]? previous;
    internal void Clear()=>previous=null;
    internal bool Accept(Stack?[]? current)
    {
        if(current is not {Length:140}){Clear();return false;}
        bool ready=previous!=null && current.SequenceEqual(previous);
        previous=ready?null:current.ToArray();
        return ready;
    }
}

public sealed record StockBand(int Low,int High)
{
    internal bool Valid=>Low>=1 && High>=Low && High<=99999;
}
public sealed partial class Options
{
    public Dictionary<uint,StockBand> StockBands {get;set;}=[];
    public int IdleDays {get;set;}=30;
    internal Dictionary<uint,KitAmount> BagGoals(Stack?[] bag)
    {
        var goals=KitGoals();
        foreach(var (id,band) in StockBands)
        {
            if(NoBag.Contains(id) || !band.Valid)continue;
            Quality quality=Rules.GetValueOrDefault(id)?.Quality??Quality.Any;
            int held=bag.OfType<Stack>().Where(x=>x.Id==id && !x.Locked && StockIndex.Allowed(x,quality)).Sum(x=>x.Count);
            int keep=Math.Min(held,band.High);
            if(keep<=0)continue;
            var floor=new KitAmount(keep,quality==Quality.HqOnly?keep:0,quality==Quality.NqOnly?keep:0);
            goals[id]=goals.TryGetValue(id,out var k)?k.Union(floor):floor;
        }
        return goals;
    }
}
internal enum StockAction { Legacy=0, Observed=1, StorageOpen=2, Move=3, Pickup=4 }

internal sealed record StockEvent(DateTime At,uint Id,bool Hq,string From,string To,int Count,
    int Before,int After,string Activity,bool Verified)
{
    internal const string StorageChange="仓库交互中";
    // The same verified action may be split across visits or replanned after a stop.
    // Keep physical movement rows intact and reconcile them by run and grade.
    public Guid Run {get;init;}
    public StockAction Action {get;init;}
    // Only rows produced before stable action types need their display text interpreted.
    internal StockAction EffectiveAction=>Action!=StockAction.Legacy?Action:
        !Verified?Activity==StorageChange?StockAction.StorageOpen:StockAction.Observed:
        Activity is "清单补货" or "库存补货" or "备料"?StockAction.Pickup:StockAction.Move;
    internal static int Delta(string from,string to,int count)=>
        from==to?0:to=="bag"?count:from=="bag"?-count:0;
    internal int BagChange=>Delta(From,To,Count);
    internal bool Deposit=>Verified?From=="bag":From=="";
    internal string Warehouse=>Deposit?To:From;
}
internal sealed record StockObservation(uint Id,bool Hq,int Count,DateTime Since)
{
    public DateTime? FirstSeen {get;init;}
}
internal sealed record StockSnapshot(DateTime Seen,int Capacity,StockObservation[] Items);

internal sealed partial class InventoryJournal
{
    public ulong Owner {get;set;}
    public Dictionary<string,StockSnapshot> Latest {get;set;}=[];
    public List<StockEvent> Events {get;set;}=[];
    public DateTime? TrimmedThrough {get;set;}
    private readonly Dictionary<string,Dictionary<(uint,bool),StockObservation>> index=[];
    internal int Revision {get;private set;}
    internal bool Dirty {get;private set;}
    internal static InventoryJournal Load(string path,ulong owner)
    {
        if(!File.Exists(path))return new(){Owner=owner};
        if(new FileInfo(path).Length>16777216)throw new InvalidDataException();
        var journal=JsonSerializer.Deserialize<InventoryJournal>(File.ReadAllBytes(path));
        if(journal==null || journal.Owner!=owner || journal.Latest==null || journal.Events==null ||
           journal.Events.Count>6000 || journal.Events.Any(x=>x==null || x.From==null || x.To==null || x.Count<=0))
            throw new InvalidDataException();
        journal.Receipts??=[];
        journal.Receipts.RemoveAll(r=>r==null || r.Lists==null || r.Run==Guid.Empty || r.Before<0 ||
            r.Remaining<0 || r.Last<0 || r.Id<=19);
        foreach(var (key,snapshot) in journal.Latest)
            journal.index[key]=snapshot.Items.ToDictionary(x=>(x.Id,x.Hq));
        return journal;
    }
    internal void Save(string path)
    {
        if(!Dirty)return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+".tmp";
        File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(this));
        File.Move(temp,path,true);
        Dirty=false;
    }
    private void Append(StockEvent row)
    {
        Events.Add(row);
        if(Events.Count>6000)
        {
            int remove=Events.Count-5800;
            TrimmedThrough=Events[remove-1].At;
            Events.RemoveRange(0,remove);
        }
        Revision++;Dirty=true;
    }
    // Snapshots never infer a transfer between two windows. Reordering a
    // page is a no-op. A capacity change establishes a fresh baseline.
    internal void Observe(string key,Stack?[] slots,DateTime now,bool changes=true,bool storageOpen=false)
    {
        if(!Latest.TryGetValue(key,out var last) || last.Capacity!=slots.Length)changes=false;
        if(last!=null && now<last.Seen)return;
        var old=last?.Capacity==slots.Length?index[key]:new Dictionary<(uint,bool),StockObservation>();
        var next=new Dictionary<(uint,bool),StockObservation>();
        foreach(var group in slots.OfType<Stack>().GroupBy(x=>(x.Id,x.Hq)))
        {
            var (id,hq)=group.Key;
            int count=group.Sum(x=>x.Count);
            var prior=old.GetValueOrDefault(group.Key);
            next[group.Key]=new(id,hq,count,prior?.Count==count?prior.Since:now)
                {FirstSeen=prior?.FirstSeen??prior?.Since??now};
            if(changes && prior?.Count!=count)Diff(id,hq,prior?.Count??0,count);
        }
        if(changes)foreach(var (item,row) in old)
            if(!next.ContainsKey(item))Diff(row.Id,row.Hq,row.Count,0);
        void Diff(uint id,bool hq,int before,int after)=>Append(new(now,id,hq,before>after?key:"",
            before>after?"":key,Math.Abs(after-before),before,after,storageOpen?StockEvent.StorageChange:"观察变化",false)
            {Action=storageOpen?StockAction.StorageOpen:StockAction.Observed});
        if(key=="bag")ObserveReceipts(next);
        Latest[key]=new(now,slots.Length,next.Values.ToArray());index[key]=next;
        Revision++;Dirty=true;
    }

    internal void Verified(TransferRun job,int number,DateTime now)
    {
        var keys=new HashSet<string>();
        List<StockEvent> confirmed=[];
        for(int i=0;i<number;i++)
        {
            var move=job.Current.Moves[job.Index+i];
            if(move.From.Key==move.To.Key)continue;
            keys.Add(move.From.Key);keys.Add(move.To.Key);
            var item=move.Item;
            var store=move.From.Key=="bag"?move.To.Key:move.From.Key;
            int after=job.Expected[store].OfType<Stack>().Where(x=>Transfer.SameKind(x,item)).Sum(x=>x.Count);
            // A batch may contain several independent slots of the same item.
            for(int j=i+1;j<number;j++)
            {
                var later=job.Current.Moves[job.Index+j];
                if(later.From.Key==later.To.Key || !Transfer.SameKind(later.Item,item))continue;
                if(later.From.Key==store)after+=later.Item.Count;
                if(later.To.Key==store)after-=later.Item.Count;
            }
            int before=after+(move.From.Key==store?item.Count:-item.Count);
            var row=new StockEvent(now,item.Id,item.Hq,move.From.Key,move.To.Key,item.Count,before,after,
                RunMetrics.Kind(job),true){Run=job.Metrics.TripRun,Action=RunMetrics.ActionFor(job)};
            Append(row);
            confirmed.Add(row);
        }
        if(keys.Contains("bag"))TrackTrip(job,confirmed,now);
        foreach(string key in keys)Observe(key,job.Expected[key],now,false);
    }

    internal int Days(string key,uint id,bool hq,int count)
    {
        if(!Latest.TryGetValue(key,out var store) || index[key].GetValueOrDefault((id,hq)) is not {} row ||
            row.Count!=count)return 0;
        return Math.Max(0,(store.Seen-row.Since).Days);
    }

    internal int HeldDays(string key,uint id,bool hq,int count,DateTime now)
    {
        if(!Latest.TryGetValue(key,out var store) || index[key].GetValueOrDefault((id,hq)) is not {} row ||
           row.Count!=count || store.Seen>now || now-store.Seen>TimeSpan.FromDays(1))return 0;
        var first=row.FirstSeen??row.Since;
        if(TrimmedThrough is {} cut && cut>first)first=cut;
        return Math.Max(0,(store.Seen-first).Days);
    }
}
