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
internal sealed record StockEvent(DateTime At,uint Id,bool Hq,string From,string To,int Count,
    int Before,int After,string Activity,bool Verified)
{
    internal bool Deposit=>Verified?From=="bag":From=="";
    internal string Warehouse=>Deposit?To:From;
}
internal sealed record StockObservation(uint Id,bool Hq,int Count,DateTime Since);
internal sealed record StockSnapshot(DateTime Seen,int Capacity,StockObservation[] Items);
internal sealed record UsageTip(uint Id,string? Destination,int Deposits,int Samples,int Picks,int Suggested,long Picked);

internal sealed partial class InventoryJournal
{
    public ulong Owner {get;set;}
    public Dictionary<string,StockSnapshot> Latest {get;set;}=[];
    public List<StockEvent> Events {get;set;}=[];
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
        if(Events.Count>6000)Events.RemoveRange(0,Events.Count-5800);
        Revision++;Dirty=true;
    }
    // Snapshots never infer a transfer between two windows. Reordering a
    // page is a no-op. A capacity change establishes a fresh baseline.
    internal void Observe(string key,Stack?[] slots,DateTime now,bool changes=true)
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
            next[group.Key]=new(id,hq,count,prior?.Count==count?prior.Since:now);
            if(changes && prior?.Count!=count)Diff(id,hq,prior?.Count??0,count);
        }
        if(changes)foreach(var (item,row) in old)
            if(!next.ContainsKey(item))Diff(row.Id,row.Hq,row.Count,0);
        void Diff(uint id,bool hq,int before,int after)=>Append(new(now,id,hq,before>after?key:"",
            before>after?"":key,Math.Abs(after-before),before,after,"观察变化",false));
        if(key=="bag")ObserveReceipts(next);
        Latest[key]=new(now,slots.Length,next.Values.ToArray());index[key]=next;
        Revision++;Dirty=true;
    }

    internal void Verified(TransferRun job,int number,DateTime now)
    {
        var keys=new HashSet<string>();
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
            Append(new(now,item.Id,item.Hq,move.From.Key,move.To.Key,item.Count,before,after,
                RunMetrics.Kind(job),true));
        }
        if(keys.Contains("bag"))TrackTrip(job,number,now);
        foreach(string key in keys)Observe(key,job.Expected[key],now,false);
    }

    internal int Days(string key,uint id,bool hq,int count)
    {
        if(!Latest.TryGetValue(key,out var store) || index[key].GetValueOrDefault((id,hq)) is not {} row ||
            row.Count!=count)return 0;
        return Math.Max(0,(store.Seen-row.Since).Days);
    }

    internal UsageTip[] Learn(DateTime now)
    {
        var tips=new List<UsageTip>();
        foreach(var group in Events.Where(e=>e.At>=now.AddDays(-30) && e.At<=now &&
                    e.Warehouse!="bag" && e.Warehouse!="").GroupBy(x=>x.Id))
        {
            // Count sessions, not the number of slots in a single operation.
            var deposits=group.Where(x=>x.Deposit && !x.Verified).GroupBy(x=>(x.Warehouse,x.At.Ticks/TimeSpan.TicksPerHour))
                .Select(g=>g.Last()).TakeLast(10).ToList();
            var best=deposits.GroupBy(x=>x.Warehouse).OrderByDescending(g=>g.Count()).FirstOrDefault();
            int n=best?.Count()??0;
            var picks=group.Where(x=>!x.Deposit && (!x.Verified || x.Activity is "清单补货" or "备料") &&
                    x.At>=now.AddDays(-14)).GroupBy(x=>x.At.ToLocalTime().Date)
                .Select(g=>g.Sum(x=>(long)x.Count)).Order().ToArray();
            string? preferred=n>=3 && n*4>=deposits.Count*3?best!.Key:null;
            if(preferred!=null || picks.Length>=3)
                tips.Add(new(group.Key,preferred,n,deposits.Count,picks.Length,
                    picks.Length>=3?(int)Math.Clamp((picks[(picks.Length-1)/2]+picks[picks.Length/2]+1)/2,1,99999):0,
                    picks.Sum()));
        }
        return tips.ToArray();
    }
}
