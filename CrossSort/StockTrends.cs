namespace CrossSort;

// These are observed decreases, never a claim about which game action used an item.
internal readonly record struct StockUse(int Days,long Recent,long Previous,int Span)
{
    internal long Total=>Recent+Previous;
    internal double? Daily=>Days>=3 && Span>=3 && Total>0?(double)Total/Span:null;
    internal double? Remaining(int count)=>count/Daily;
}

internal sealed record StockTrend(uint Id,StockUse All,StockUse Hq,StockUse Nq,
    int Picks,long Picked,int Median,string? Frequent,int Visits,
    string? Destination,int Deposits,int Samples,int ActiveDays,DateTime Last)
{
    internal StockUse Use(Quality quality)=>quality switch
    {
        Quality.HqOnly=>Hq,Quality.NqOnly=>Nq,_=>All
    };

    // Never infer a rate from withdrawals. Keep the old median as a fallback
    // only when at least three distinct days had real pickup activity.
    internal StockBand? Suggest(int limit)
    {
        if(limit<=1)return null;
        int cap=Math.Min(limit,99999);
        if(All.Daily is {} daily)
            return new((int)Math.Clamp(Math.Ceiling(daily*2),1,cap),
                       (int)Math.Clamp(Math.Ceiling(daily*7),1,cap));
        if(Picks<3)return null;
        int high=Math.Clamp(Median,1,cap);
        return new(Math.Max(1,high/2),high);
    }
}

internal readonly record struct StockAge(int Days,int? ActiveDays,bool Idle,bool Bulky,bool Slow)
{
    internal static StockAge Read(InventoryJournal book,uint id,Location[] active,StockTrend? history,
        DateTime now,int threshold,bool protect)
    {
        int held=int.MaxValue,unchanged=int.MaxValue;
        foreach(var g in active.GroupBy(x=>(x.Store.Key,x.Item.Hq)))
        {
            int quantity=g.Sum(x=>x.Item.Count);
            var (key,hq)=g.Key;
            held=Math.Min(held,book.HeldDays(key,id,hq,quantity,now));
            unchanged=Math.Min(unchanged,book.Days(key,id,hq,quantity));
            // An entire stack/grade may have disappeared from another warehouse.
            if(history!=null && book.Latest.TryGetValue(key,out var latest))
                unchanged=Math.Min(unchanged,Math.Max(0,(latest.Seen-history.Last).Days));
        }
        if(active.Length==0)return default;
        int? days=held>=14?history?.ActiveDays??0:null;
        return new(unchanged,days,!protect && unchanged>=threshold,!protect && active.Length>=3,
            !protect && active.Length>=2 && days<=1);
    }
}

internal static class StockTrends
{
    internal static Dictionary<uint,StockTrend> Read(InventoryJournal journal,DateTime now,IReadOnlySet<string> scope)
    {
        var today=now.ToLocalTime().Date;
        var start=today.AddDays(-13);
        var first=today.AddDays(-29).ToUniversalTime();
        var events=journal.Events.Where(e=>e.Id is >19 and <1000000 && e.At<=now).OrderBy(e=>e.At).ToArray();
        var baseline=events.FirstOrDefault(e=>e.From=="bag" || e.To=="bag")?.At??now;
        if(journal.Latest.TryGetValue("bag",out var bag))
            foreach(var row in bag.Items)
                if((row.FirstSeen??row.Since)<baseline)baseline=row.FirstSeen??row.Since;
        if(journal.TrimmedThrough is {} cut && cut>baseline)baseline=cut;
        int span=Math.Clamp((today-baseline.ToLocalTime().Date).Days+1,1,14);
        var result=new Dictionary<uint,StockTrend>();
        foreach(var group in events.GroupBy(e=>e.Id))
        {
            var local=group.Where(e=>scope.Contains(e.Warehouse) || e.Warehouse=="bag").ToArray();
            if(local.Length==0)continue;
            var remote=local.Where(e=>e.At>=first && e.Warehouse is not ("" or "bag" or "auto") && scope.Contains(e.Warehouse)).ToArray();
            var deposits=remote.Where(e=>e.Deposit && !e.Verified)
                .GroupBy(e=>(e.Warehouse,e.At.Ticks/TimeSpan.TicksPerHour)).Select(g=>g.Last()).TakeLast(10).ToList();
            var best=deposits.GroupBy(e=>e.Warehouse).OrderByDescending(g=>g.Count()).FirstOrDefault();
            int n=best?.Count()??0;
            string? preferred=n>=3 && n*4>=deposits.Count*3?best!.Key:null;
            var picks=NetPickups(group).Where(e=>scope.Contains(e.Warehouse) &&
                e.Warehouse is not ("" or "bag" or "auto") && e.At.ToLocalTime().Date>=start).ToArray();
            var pickupDays=picks.GroupBy(e=>e.At.ToLocalTime().Date)
                .Select(g=>g.Sum(e=>(long)e.Count)).Order().ToArray();
            int days=pickupDays.Length;
            int median=days==0?0:(int)Math.Clamp((pickupDays[(days-1)/2]+pickupDays[days/2]+1)/2,1,99999);
            var visits=picks.Select(e=>(e.Warehouse,e.At.ToLocalTime().Date)).Distinct()
                .GroupBy(x=>x.Warehouse).OrderByDescending(g=>g.Count()).ToArray();
            int most=visits.FirstOrDefault()?.Count()??0;
            string? frequent=most>=3 && most*4>=visits.Sum(g=>g.Count())*3?visits[0].Key:null;

            // Include *all* remote gains when ruling out a transfer, even a warehouse
            // the user subsequently deselected. Each offset can be used only once.
            var losses=BagLosses(group,start).ToArray();
            StockUse ReadGrade(bool? hq)
            {
                var amounts=losses.Where(x=>hq==null || x.Hq==hq).ToArray();
                var split=today.AddDays(-6);
                return new(amounts.Select(x=>x.Day).Distinct().Count(),
                    amounts.Where(x=>x.Day>=split).Sum(x=>(long)x.Count),
                    amounts.Where(x=>x.Day<split).Sum(x=>(long)x.Count),span);
            }
            int active=losses.Select(x=>x.Day).Union(picks.Select(e=>e.At.ToLocalTime().Date)).Count();
            result[group.Key]=new(group.Key,ReadGrade(null),ReadGrade(true),ReadGrade(false),days,pickupDays.Sum(),median,
                frequent,most,preferred,n,deposits.Count,active,local[^1].At);
        }
        return result;
    }

    // Reconcile before filtering warehouses and dates. Sending back the unused
    // part of a stack after midnight must still offset the original pickup.
    private static IEnumerable<StockEvent> NetPickups(IEnumerable<StockEvent> history)
    {
        var pickups=history.Where(e=>!e.Verified || e.EffectiveAction==StockAction.Pickup);
        foreach(var e in pickups.Where(e=>!e.Verified || e.Run==Guid.Empty))
            if(!e.Deposit && (!e.Verified || e.To=="bag"))yield return e;
        foreach(var run in pickups.Where(e=>e.Verified && e.Run!=Guid.Empty).GroupBy(e=>(e.Run,e.Hq)))
        {
            var balance=run.GroupBy(e=>e.Warehouse).ToDictionary(g=>g.Key,g=>g.Sum(e=>e.BagChange));
            int remaining=balance.Values.Sum();
            if(remaining<=0)continue;
            // Retain the earliest units up to each source's net balance and the
            // overall net. This offsets returns against the newest pickups first
            // without moving the earlier units to a later date.
            foreach(var e in run.Where(e=>e.BagChange>0))
            {
                int net=Math.Min(e.Count,Math.Min(remaining,balance[e.Warehouse]));
                if(net<=0)continue;
                yield return net==e.Count?e:e with {Count=net};
                balance[e.Warehouse]-=net;
                remaining-=net;
                if(remaining==0)break;
            }
        }
    }

    private static IEnumerable<(DateTime Day,bool Hq,int Count)> BagLosses(IEnumerable<StockEvent> history,DateTime start)
    {
        var tolerance=TimeSpan.FromMinutes(10);
        foreach(var grade in history.Where(e=>!e.Verified).GroupBy(e=>e.Hq))
        {
            var gains=grade.Where(e=>e.From=="" && e.To is not ("" or "bag")).ToArray();
            int i=0,used=0;
            foreach(var drop in grade.Where(e=>e.From=="bag" && e.To==""))
            {
                int left=drop.Count;
                while(left>0 && i<gains.Length && gains[i].At-drop.At<=tolerance)
                {
                    if(drop.At-gains[i].At<=tolerance)
                    {
                        int matched=Math.Min(left,gains[i].Count-used);
                        left-=matched;used+=matched;
                        if(used<gains[i].Count)break;
                    }
                    i++;used=0;
                }
                var day=drop.At.ToLocalTime().Date;
                if(left>0 && day>=start && drop.EffectiveAction!=StockAction.StorageOpen)
                    yield return (day,grade.Key,left);
            }
        }
    }
}
