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
        {
            var prefs=new Options();
            var local=S("bag",Potion(10),Potion(56,true));
            var retainer=S("A",Potion(30),Potion(50) with{Locked=true});
            var saddle=S("bird",Potion(4,true),Potion(2));
            var nq=QuickQuote.Read(Potion(1),local,[retainer with{Cached=true},saddle],prefs);
            var hq=QuickQuote.Read(Potion(1,true),local,[retainer,saddle],prefs);
            test(nq is {Before:10,Available:32,Maximum:32,Cached:true} && hq is {Before:56,Maximum:4},
                "Quick pickup splits grade totals and skips protected stock");
            RestockReview Quick(bool high,int amount)=>new(new StockIpc.Report(false,[]),1,2,100)
                {Local=true,Quick=new(nq,hq,high,true){Quantity=amount}};
            var history=QuickPickup.FromHistory(nq,5,false)!;
            var historyReview=new RestockReview(new(false,[]),1,2,100){Quick=history,Local=true};
            test(history.Selected.Maximum==5 && history.Quantity==5 && history.Hq.Maximum==0 &&
                historyReview.Confirm(prefs,1,2,101,false,S("bag",Potion(6)))==null &&
                QuickPickup.FromHistory(hq,5,false) is {High:true,Quantity:4},
                "History return caps the original grade and rejects drift from 10 to 6");
            var take=Quick(false,5);
            var order=take.Confirm(prefs,1,2,101,false,local)!;
            var plan=Restock.ForNotebook([local,retainer,saddle],prefs,order,x=>x.ToString(),out _);
            test(plan.Goal["bag"][0]?.Count==15 && plan.Goal["bag"][1]?.Count==56 &&
                plan.Goal["A"][0]?.Count==25 && plan.Goal["A"][1]?.Count==50 && !plan.Goal.ContainsKey("bird") &&
                order.Pickup![4552]==15 && order.Mix![4552].RequiredNQ==15,
                "Quick pickup adds five to ten without touching other quality or unrelated stores");
            var after=local with{Slots=plan.Goal["bag"]};
            take.Finish(after,prefs);
            test(take.State=="fulfilled" && Restock.ForNotebook([after,retainer],prefs,order,x=>x.ToString(),out _).Count==0,
                "Quick pickup retry never withdraws twice");
            var birdBatch=Quick(true,4).Confirm(prefs,1,2,101,false,local)!;
            var checks=Restock.CheckSources(birdBatch,prefs,local,[retainer,saddle],new Dictionary<string,Store>(),["A","bird"]);
            var birdPlan=Restock.ForNotebook([local,saddle],prefs,birdBatch,x=>x.ToString(),out _);
            test(checks.SetEquals(["bird"]) && birdPlan.Goal["bag"][1]?.Count==60 && birdPlan.Goal["bag"][0]?.Count==10 &&
                birdPlan.Goal["bird"][0]==null && birdPlan.Goal["bird"][1]?.Count==2,
                "Quick pickup exact HQ uses saddlebag alone without a retainer");
            var enough=S("bird",Potion(6));
            var tie=Restock.CheckSources(order,prefs,local,[retainer,enough],new Dictionary<string,Store>(),["A","bird"]);
            var tiePlan=Restock.ForNotebook([local,retainer,enough],prefs,order,x=>x.ToString(),out _);
            test(tie.SetEquals(["bird"]) && !tiePlan.Goal.ContainsKey("A") && tiePlan.Goal["bag"][0]?.Count==15,
                "Quick pickup prefers bird when both sources cover the entire request");
            var shortPlan=Restock.ForNotebook([local,S("A",Potion(3),Potion(99,true))],prefs,order,x=>x.ToString(),out var shortages);
            test(shortPlan.Goal["bag"][0]?.Count==13 && shortPlan.Goal["bag"][1]?.Count==56 && shortages.Count==1,
                "Quick pickup takes only available stock of confirmed quality after cache drift");
            test(Quick(false,33).Confirm(prefs,1,2,101,false,local)==null &&
                Quick(false,5).Confirm(prefs,1,2,101,false,local with{Cached=true})==null &&
                Quick(false,5).Confirm(prefs,1,2,101,false,S("bag",Potion(9)))==null &&
                Restock.Build([S("bag",Potion(9)),retainer],prefs,order.DirectNeeds(),x=>x.ToString())
                    .Warnings.Any(w=>w.Contains("超量取货")),
                "Quick pickup rejects stale amounts before and during replanning");
            prefs.NoBag.Add(4552);
            test(Quick(false,5).Confirm(prefs,1,2,101,false,local)==null &&
                QuickQuote.Read(Potion(1),local,[retainer],prefs).Maximum==0,"Quick pickup respects no-bag restrictions");
            prefs.NoBag.Clear();
            prefs.Rules[143]=new(Pin:1);
            var tight=new Store("bag","背包",[Potion(998),null],DateTime.Now);
            test(QuickQuote.Read(Potion(1),tight,[retainer],prefs).Maximum==1 &&
                QuickQuote.Read(Potion(1) with{Unique=true},tight,[retainer],prefs).Maximum==0,
                "Quick pickup reserves pinned slots and uses existing stack space");
        }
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
        var many=StockIpc.Parse("[4552,4553]",_=>true,StockIpc.Query.Batch);
        test(many is [{ItemId:4552,Target:0},{ItemId:4553,Target:0}] &&
            StockIpc.Parse("[4552,4552]",_=>true,StockIpc.Query.Batch)==null &&
            StockIpc.Parse(json,_=>true,StockIpc.Query.Batch)==null &&
            StockIpc.Parse("[4552,4553]",_=>true)==null &&
            StockIpc.Inspect(many!,options,[bag,remote],false).Items.All(row=>row.TakeNq+row.TakeHq==0),
            "IPC batch query is read only, rejects duplicates and cannot be used as a refill");
        const string exactJson="""[{"itemId":4552,"hq":10,"nq":42}]""";
        static StockIpc.Goal[]? Exact(string text)=>StockIpc.Parse(text,id=>id==4552,StockIpc.Query.Quality);
        var required=Exact(exactJson)!;
        test(required is [{ItemId:4552,Target:52}] && Parse(exactJson)==null && Exact(json)==null &&
            Exact(exactJson.Replace("10","-1"))==null && Exact(exactJson.Replace("42","2147483647"))==null &&
            Exact(exactJson.Replace("10","0").Replace("42","0"))==null &&
            Exact(exactJson.Replace(",\"nq\":42",""))==null && Exact(exactJson.Replace("42","42,\"nq\":2"))==null,
            "IPC quality requires both explicit floors, bounded sum and original strict parsing");
        var graded=StockIpc.Inspect(required,options,[bag,remote,bird],true);
        test(graded.Items is [{TakeNq:7,TakeHq:10,Short:0}] &&
            graded.Reply().Contains("\"requiredHq\":10") && !reply.Contains("requiredHq") &&
            !graded.Reply().Contains("PrivateName") && !graded.Reply().Contains(remote.Key),
            "IPC quality exact counts override preference without modifying the v1 payload or exposing retainers");
        var gradedReview=new RestockReview(graded,1,2,100);
        var approved=gradedReview.Confirm(options,1,2,101,false)!;
        var pickup=Restock.Build([bag,remote with{Cached=false}],options,approved.DirectNeeds(),id=>id.ToString());
        test(approved.Mix![4552].RequiredHQ==10 && pickup.Result["bag"].Contains(Potion(42)) &&
            pickup.Result["bag"].Contains(Potion(10,true)) && gradedReview.Confirm(options,1,2,102,false)==null,
            "IPC quality approval transfers only missing grades and cannot be replayed");
        gradedReview.Finish(S("bag",Potion(52)),options);
        test(gradedReview.State=="short","IPC quality same total with the wrong grade never reports success");
        var protectedOptions=new Options{Rules=new(){{4552,new(0,Quality.NqOnly)}}};
        test(StockIpc.Inspect(required,protectedOptions,[bag,remote],true).Items is [{TakeHq:0,TakeNq:7,Short:10}],
            "IPC quality never bypasses the player's grade restriction");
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
