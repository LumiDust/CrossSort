using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrossSort;

// Public payloads are primitives / JSON only. Never serialize Store, Options,
// the character, retainer keys or slot positions into another plugin.
internal static class StockIpc
{
    internal const int Version=1;
    internal const int MaxItems=64;
    internal const int MaxTarget=99999;
    private static readonly JsonSerializerOptions Json=new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=8,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,AllowDuplicateProperties=false
    };
    internal sealed record Goal(uint ItemId,int Target)
    {
        internal MaterialMix? Exact {get;init;}
    }
    private sealed record QualityGoal([property:JsonRequired]uint ItemId,
        [property:JsonRequired]int Hq,[property:JsonRequired]int Nq);
    internal sealed record Source(string Kind,bool Cached,DateTime ReadAtUtc,int Nq,int Hq);
    internal sealed record Row(uint ItemId,int Target,int Bag,int TakeNq,int TakeHq,int Short,
        bool Blocked,Source[] Sources)
    {
        internal MaterialMix? Exact {get;init;}
        [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
        public int? RequiredHq=>Exact?.RequiredHQ;
        [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
        public int? RequiredNq=>Exact?.RequiredNQ;
    }
    internal sealed record Report(bool Incomplete,Row[] Items)
    {
        internal string Reply(string? requestId=null)=>Serialize(new{ok=true,requestId,Incomplete,Items});
    }

    private static string Serialize<T>(T value)=>JsonSerializer.Serialize(value,Json);
    internal static string Error(string error)=>Serialize(new{ok=false,error});
    internal enum Query { Totals, Batch, Quality }
    internal static Goal[]? Parse(string? input,Func<uint,bool> validItem,Query query=Query.Totals)
    {
        if(input is not {Length:>0 and <=8192})return null;
        try
        {
            Goal[]? goals;
            if(query==Query.Batch)
            {
                var batch=JsonSerializer.Deserialize<uint[]>(input,Json);
                if(batch is not {Length:>0 and <=MaxItems})return null;
                goals=batch.Select(id=>new Goal(id,0)).ToArray();
            }
            else if(query==Query.Quality)
            {
                var exact=JsonSerializer.Deserialize<QualityGoal[]>(input,Json);
                if(exact is not {Length:>0 and <=MaxItems} ||
                    exact.Any(g=>g==null || g.Hq<0 || g.Nq<0 || (long)g.Hq+g.Nq>MaxTarget))return null;
                goals=exact.Select(g=>new Goal(g.ItemId,g.Hq+g.Nq){Exact=new(g.Hq,g.Nq,0,0)}).ToArray();
            }
            else goals=JsonSerializer.Deserialize<Goal[]>(input,Json);
            if(goals is not {Length:>0 and <=MaxItems})return null;
            var ids=new HashSet<uint>();
            foreach(var goal in goals)
                if(goal==null || goal.ItemId is <=19 or >=1000000 || (query!=Query.Batch && goal.Target is <1 or >MaxTarget) ||
                   !ids.Add(goal.ItemId) || !validItem(goal.ItemId))return null;
            return goals;
        }
        catch(JsonException){return null;}
    }

    internal static bool Blocked(Options options,uint id)=>!options.CanRefill(id);

    // The caller supplies only in-scope stores. The presence of a snapshot
    // does not mean a warehouse was verified for a transfer.
    internal static Report Inspect(Goal[] goals,Options options,Store[] scope,bool incomplete)
    {
        var stock=new StockIndex(scope,_=>true);
        Row Describe(Goal goal)
        {
            var (id,target)=goal;
            var demand=Restock.Count(stock,options,id,target,goal.Exact);
            bool blocked=Blocked(options,id);
            var sources=stock.Find(id).GroupBy(x=>x.Store).Select(group=>
            {
                var store=group.Key;
                return new Source(store.Key is "bird" or "bag"?store.Key:"retainer",store.Cached,
                    store.Time.ToUniversalTime(),group.Where(x=>!x.Item.Hq).Sum(x=>x.Item.Count),
                    group.Where(x=>x.Item.Hq).Sum(x=>x.Item.Count));
            }).ToArray();
            return new(id,target,demand.Bag,blocked?0:demand.Nq,blocked?0:demand.Hq,
                demand.Short,blocked,sources){Exact=goal.Exact};
        }
        return new(incomplete,goals.Select(Describe).ToArray());
    }
}

// One review at a time. A token is never a capability to approve or retry.
internal sealed class RestockReview(StockIpc.Report report,ulong owner,uint zone,long created)
{
    internal readonly string Id=Guid.NewGuid().ToString("N");
    internal StockIpc.Report Report {get;private set;}=report;
    internal QuickPickup? Quick {get;init;}
    internal bool Local {get;init;}
    internal string State {get;private set;}="review";
    internal bool Active=>State is "review" or "running";
    internal void Poll(ulong current,uint territory,long now,bool busy,bool running)
    {
        if(State=="running")
        {
            if(!running)Stop();
            return;
        }
        Check(current,territory,now,busy);
    }
    internal bool Check(ulong current,uint territory,long now,bool busy)
    {
        if(State!="review")return false;
        if(current!=owner || territory!=zone || busy)State="cancelled";
        else if(now-created>=120000)State="expired";
        return State=="review";
    }
    internal void Stop()
    {
        if(Active)State=State=="review"?"cancelled":"stopped";
    }
    internal RecipeBatch? Confirm(Options options,ulong current,uint territory,long now,bool busy,Store? liveBag=null)
    {
        if(!Check(current,territory,now,busy))return null;
        if(Quick is {} quick)
        {
            var pick=quick.Selected;
            if(!Local || liveBag is not {Key:"bag",Cached:false} || pick.Count(liveBag)!=pick.Before ||
               quick.Quantity<1 || quick.Quantity>pick.Maximum || !options.CanRefill(pick.Id) ||
               !StockIndex.Allowed(new(pick.Id,pick.Hq,1,1,0),options.Rules.GetValueOrDefault(pick.Id)?.Quality??Quality.Any))
            {Stop();return null;}
            Report=StockIpc.Inspect([pick.Goal(quick.Quantity)],options,[liveBag],false);
        }
        if(Report.Items.Any(x=>x.Blocked || StockIpc.Blocked(options,x.ItemId)))
        {Stop();return null;}
        State="running";
        // Pickup is a set of desired totals, never inferred slot coordinates,
        // recipe steps, or the quantities estimated from cached warehouses.
        return new RecipeBatch(new(0,0,1,new()),1)
        {
            Pickup=Report.Items.ToDictionary(x=>x.ItemId,x=>x.Target),External=true,
            Withdrawal=Quick?.Selected,
            Mix=Report.Items.Any(x=>x.Exact!=null)?Report.Items.ToDictionary(x=>x.ItemId,x=>x.Exact??default):null
        };
    }
    internal void Finish(Store bag,Options options)
    {
        if(State!="running" || bag.Key!="bag" || bag.Cached)return;
        var stock=new StockIndex([bag],_=>true);
        State=Report.Items.All(x=>Restock.Count(stock,options,x.ItemId,x.Target,x.Exact).Short==0)
            ?"fulfilled":"short";
    }
}
