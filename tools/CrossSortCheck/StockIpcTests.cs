using System.Text.Json;
using CrossSort;
using Stack=CrossSort.Stack;

internal static class StockIpcTests
{
    internal static void Run(Action<bool,string> test)
    {
        static Store S(string key,params Stack[] items)
        {
            var slots=new Stack?[8];
            items.CopyTo(slots,0);
            return new(key,"PrivateName",slots,DateTime.Now);
        }
        static Stack Potion(int n,bool hq=false)=>new(4552,hq,n,999,6);
        const string json="""[{"itemId":4552,"target":99}]""";
        static StockIpc.Goal[]? Parse(string? s)=>StockIpc.Parse(s,x=>x==4552);
        var goals=Parse(json)!;
        test(goals is [{ItemId:4552,Target:99}] && StockIpc.Version==1,"IPC v1 desired totals");
        string?[] invalid=[null,"","abc","[]","[null]","null",new string(' ',8500),json.Replace("99","0"),
            json.Replace("99","-1"),json.Replace("99","100000"),json.Replace("4552","4553"),
            json.Replace("4552","1004552"),json.Replace("99","1.5"),json.Replace("99","99,\"time\":2"),
            json.Replace("99","99,\"target\":1"),json.Replace("}]", "},"+json[1..])];
        test(invalid.All(s=>Parse(s)==null),"IPC rejects bad IDs, duplicates, malformed, extra or unbounded fields");
        test(StockIpc.Parse(JsonSerializer.Serialize(Enumerable.Range(1,65).Select(n=>new {itemId=n+20,target=1})),
            _=>true)==null,"IPC rejects oversized lists before game lookups");
        var bag=S("bag",Potion(35));
        var remote=S("12345678901",Potion(60),Potion(20,true)) with{Cached=true};
        var bird=S("bird",Potion(10,true),Potion(800) with{Locked=true});
        var options=new Options();
        options.Rules[4552]=new(0,Quality.HqFirst);
        var report=StockIpc.Inspect(goals,options,[bag,remote,bird],true);
        test(report.Items is [{Bag:35,TakeNq:34,TakeHq:30,Short:0,Blocked:false}] &&
            report.Items[0].Sources.Any(s=>s is {Kind:"retainer",Cached:true,Nq:60,Hq:20}),
            "IPC reports snapshot origins and applies HQ preference once per item");
        var reply=report.Reply();
        using var doc=JsonDocument.Parse(reply);
        var root=doc.RootElement;
        test(root.GetProperty("ok").GetBoolean() && root.GetProperty("incomplete").GetBoolean() &&
            root.GetProperty("items")[0].GetProperty("takeHq").GetInt32()==30 &&
            !reply.Contains("PrivateName") && !reply.Contains("12345678901"),
            "IPC surfaces incomplete scope without names or retainer IDs");
        test(StockIpc.Inspect(goals,options,[bag,bird],false).Items is [{TakeNq:0,TakeHq:10,Short:54}],
            "IPC excludes locked stacks and absent warehouses");
        var retainers=Enumerable.Range(1,10)
            .Select(n=>new Store(n.ToString(),"PrivateName",new Stack?[175],DateTime.Now)).ToArray();
        foreach(var retainer in retainers)retainer.Slots[174]=Potion(6);
        var expanded=new Store("bird","PrivateName",new Stack?[140],DateTime.Now){Cached=true};
        expanded.Slots[139]=Potion(4,true);
        var fullScope=StockIpc.Inspect(goals,options,[bag,..retainers,expanded],false).Items.Single();
        test(fullScope is {Bag:35,TakeNq:60,TakeHq:4,Short:0} &&
            fullScope.Sources.Count(s=>s is {Kind:"retainer",Nq:6})==10 &&
            fullScope.Sources.Any(s=>s is {Kind:"bird",Cached:true,Hq:4}),
            "IPC includes all ten retainer last slots and the cached expanded saddlebag last slot");
        var onlyHq=new Options();
        onlyHq.Rules[4552]=new(0,Quality.HqOnly);
        test(StockIpc.Inspect(goals,onlyHq,[bag,remote],false).Items is [{Bag:0,TakeHq:20,Short:79}],
            "IPC demand ignores NQ when HQ is required");
        var blocked=new Options();
        blocked.SetNoBag(4552,true);
        test(StockIpc.Inspect(goals,blocked,[bag,remote],false).Items is [{Blocked:true,TakeNq:0,TakeHq:0,Short:64}],
            "IPC never proposes taking an item explicitly kept out of the bag");
        RestockReview Review()=>new(report,1,2,100);
        var denied=Review();
        test(denied.Confirm(blocked,1,2,101,false)==null && denied.State=="cancelled",
            "IPC rechecks changed bag restrictions at confirmation");
        blocked.Rules[4552]=new(0,Quality.Any,false);blocked.NoBag.Clear();
        test(Review().Confirm(blocked,1,2,101,false)==null,"IPC respects disabled refill");
        var hidden=Review();
        hidden.Poll(1,2,120099,false,false);
        bool waiting=hidden.Active;
        hidden.Poll(1,2,120100,false,false);
        test(waiting && !hidden.Active && hidden.State=="expired" && hidden.Confirm(options,1,2,120101,false)==null,
            "IPC framework poll expires a hidden review and releases busy without drawing or confirming");
        var interrupted=Review();
        interrupted.Poll(1,3,101,false,false);
        test(!interrupted.Active && interrupted.State=="cancelled" &&
            !interrupted.Check(1,2,102,false),"IPC hidden review cannot revive after changing zones");
        var expired=Review();
        test(expired.Confirm(options,1,2,120100,false)==null && expired.State=="expired" &&
             Review().Confirm(options,2,2,101,false)==null && Review().Confirm(options,1,3,101,false)==null &&
             Review().Confirm(options,1,2,101,true)==null,"IPC stale, busy, cross-character or cross-zone reviews fail closed");
        var review=Review();
        var batch=review.Confirm(options,1,2,101,false)!;
        review.Poll(1,2,130100,true,true);
        test(review.Active && review.State=="running",
            "IPC confirmation deadline applies only while waiting for review");
        test(review.State=="running" && batch.External && batch.DirectNeeds().Needs[4552]==99 &&
            review.Confirm(options,1,2,102,false)==null,"IPC requires one confirmation, never replays a target");
        var changed=S("bag",Potion(89));
        var live=S(remote.Key,Potion(10));
        var path=Restock.ForNotebook([changed,live],options,batch,id=>id.ToString(),out _);
        test(path.Goal["bag"].OfType<Stack>().Sum(s=>s.Count)==99 && path.Goal[live.Key].All(x=>x==null),
            "IPC uses actual quantities at execution, not cached estimates");
        review.Finish(changed with{Cached=true},options);
        test(review.State=="running","IPC never confirms from disk");
        review.Finish(changed,options);
        review.Stop();
        test(review.State=="short","IPC reports remaining shortage after partial pickup");
        var complete=Review();
        complete.Confirm(options,1,2,101,false);complete.Finish(S("bag",Potion(99,true)),options);
        var stop=Review();
        stop.Confirm(options,1,2,101,false);stop.Poll(1,2,102,false,false);stop.Finish(S("bag",Potion(99)),options);
        test(complete.State=="fulfilled" && stop.State=="stopped","IPC distinguishes completed and stopped requests");
    }
}
