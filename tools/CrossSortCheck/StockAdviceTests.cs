using CrossSort;
using Stack=CrossSort.Stack;

internal static class StockAdviceTests
{
    private static readonly DateTime Now=new DateTime(2026,12,18,12,0,0,DateTimeKind.Local).ToUniversalTime();
    private static Stack M(uint id,int count,bool hq=false)=>new(id,hq,count,99,6);
    private static Store S(string key,params Stack?[] slots)=>new(key,key,slots,Now);
    private static ItemFacts Facts(uint id)=>new(id,"样品",1,99,false,58,0,0,false,1,false,0,0,315);
    private static StockEvent Drop(uint id,int day,int count,bool hq=false,string from="bag")=>
        new(Now.AddDays(-day),id,hq,from,"",count,count,0,"观察变化",false);

    internal static void Profile(Action<bool,string> test,string path,ulong owner,Options rules,List<Store> scope,Func<uint,ItemFacts> facts)
    {
        if(!File.Exists(path))return;
        var log=InventoryJournal.Load(path,owner);
        var source=scope.Where(s=>!rules.Exclude.Contains(s.Key)).ToList();
        var index=new StockIndex(source,_=>true);
        var trends=StockTrends.Read(log,DateTime.UtcNow,source.Select(s=>s.Key).ToHashSet());
        var policy=new StockPolicy(rules,index,source,new(),facts,new HashSet<uint>());
        int proposals=trends.Values.Count(t=>policy.Recommend(t)!=null);
        var rows=StockAdvice.Needs(rules,index,new(),facts).ToArray();
        test(rows.DistinctBy(r=>r.Id).Count()==rows.Length && !log.Dirty && trends.Values.All(t=>t.All.Total==t.Hq.Total+t.Nq.Total),
            $"Smart local history read only, {log.Events.Count} events, {trends.Values.Count(t=>t.All.Total>0)} observed declines, {trends.Values.Count(t=>t.All.Daily!=null)} forecasts, {proposals} home candidates");
    }

    internal static void Run(Action<bool,string> test)
    {
        var book=new InventoryJournal();
        book.Observe("bag",[M(100,70)],Now.AddDays(-15));
        book.Observe("bag",[M(100,40)],Now.AddDays(-12),storageOpen:true);
        book.Events.AddRange([
            Drop(100,10,9),Drop(100,8,2),Drop(100,2,4),Drop(100,1,4,true),
            new(Now.AddDays(-10).AddSeconds(40),100,false,"","excluded",5,0,5,"观察变化",false),
            new(Now,100,false,"bag","A",60,0,60,"整理",true),
            new(Now,100,false,"A","bag",50,60,10,"合堆",true),
            Drop(100,21,12),Drop(100,-1,88),Drop(101,1,12),Drop(101,1,1),Drop(101,1,2)
        ]);
        var scope=new HashSet<string>{"bag","A","bird"};
        var all=StockTrends.Read(book,Now,scope);
        var trend=all[100];
        test(trend.All is {Days:4,Span:14,Previous:6,Recent:8,Daily:1} && trend.Picks==0 &&
            trend.All.Remaining(7)==7 && trend.Suggest(99)==new StockBand(2,7),
            "Smart bag forecast offsets a partial deposit even outside scope, ignores sorting and storage sessions");
        test(trend.Use(Quality.HqOnly) is {Days:1,Total:4,Daily:null} && trend.Nq is {Total:10,Days:3} &&
            all[101].All.Daily==null && all[101].Suggest(99)==null && trend.Suggest(1)==null,
            "Smart sample dates not event count, quality split and no invented estimate");
        var moves=new InventoryJournal();
        for(int i=0;i<3;i++)
        {
            moves.Events.Add(new(Now.AddDays(-i),123,false,"A","bag",i+3,20,17-i,"清单补货",true));
            moves.Events.Add(Drop(124,i,3,from:"excluded"));
            moves.Events.Add(new(Now.AddDays(-i),125,false,"bag","A",30,0,30,"整理",true));
            moves.Events.Add(new(Now.AddDays(-i),126,false,"","A",10,0,10,"观察变化",false));
        }
        var picked=StockTrends.Read(moves,Now,scope);
        test(picked[123] is {Frequent:"A",Visits:3,Picks:3,Picked:12} && picked[123].All.Daily==null &&
            picked[123].Suggest(99)==new StockBand(2,4) && !picked.ContainsKey(124) &&
            picked[125].Destination==null && picked[126].Destination=="A",
            "Smart withdrawals support a median band and warehouse preference, never a consumption forecast");

        var stores=new[]{S("bag",M(100,3),M(126,3)),S("A",M(123,35),M(130,10),null),S("bird",new Stack?[1])};
        var stock=new StockIndex(stores,_=>true);
        var options=new Options();
        var tree=new SupplyTree();
        StockPolicy Policy()=>new(options,stock,stores,tree,Facts,new HashSet<uint>());
        var band=new StockChoice(100,new(2,7));
        all[130]=trend with{Id=130};
        test(Policy().Apply([],all)==0 && options.StockBands.Count==0 &&
            Policy().Apply([band with{Band=new(1,7)}],all)==0 && Policy().Apply([band],all)==1 &&
            options.StockBands.Count==1 && !options.StockBands.ContainsKey(130),
            "Smart no selection does nothing, obsolete proposal rejected, only selected band applied");
        var home=new StockChoice(123,Home:"bird");
        test(Policy().Recommend(picked[123])=="bird" && Policy().Recommend(picked[126])=="A" &&
             options.ItemHomes.Count==0,"Smart recommends bird for frequent pickups or stable deposit warehouse");
        options.Strict.Add("bird");
        test(Policy().Apply([home],picked)==0,"Smart strict bird cannot be bypassed by a single-item preference");
        options.Strict.Clear();options.Exclude.Add("bird");
        test(Policy().Apply([home],picked)==0,"Smart ignored warehouse after scope change");
        options.Exclude.Clear();
        options.Rules[123]=new(0,Quality.HqOnly,false,true,2);
        test(Policy().Apply([home],picked)==0 && options.Rules[123].Pin==2 && options.ItemHomes.Count==0,
            "Smart common and pin settings edited after recommendation win");
        options.Rules.Clear();
        options.Classes[1000]=new(){All=true,Grade=1,AfterPreset=true};
        options.Priority.Insert(0,1000);
        test(Policy().Apply([home],picked)==0,"Smart custom HQ-only supplementary group protects both grades");
        options.Classes.Clear();options.Priority.Remove(1000);
        options.Kits.Add(new(){Items=new(){{130,new(10,10)}}});
        test(Policy().Apply([band with{Id=130}],all)==0 && options.Kits[0].Items[130].Hq==10,
            "Smart disabled kit still owns its item");
        options.Kits.Clear();
        tree.Required[130]=1;
        test(Policy().Apply([band with{Id=130}],all)==0,"Smart indirect crafting requirement protected");
        tree.Required.Clear();
        picked[130]=picked[123] with{Id=130};
        test(Policy().Apply([home,home with{Id=130}],picked)==1 && options.ItemHomes[123]=="bird" &&
            Policy().Apply([home],picked)==0 && !options.ItemHomes.ContainsKey(130),
            "Smart batch reserves shared destination space and preserves existing manual preference");
        var custom=new Options{Rules=new(){{100,new(4)},{101,new(9,Quality.HqOnly,false)}},
            StockBands=new(){{100,new(5,8)},{103,new(1,4)},{104,new(3,15)}},
            Kits=[new(){Items=new(){{100,new(7,7)},{102,new(6)},{103,new(10,10)}}}]};
        var profile=new KitProfile{Lists=[custom.Kits[0].Id],Space=2};
        custom.Profiles=[profile];custom.ActiveProfile=profile.Id;
        var active=new StockIndex([S("bag",M(100,2,true),M(104,3)),S("A",M(100,4,true),M(100,10),M(103,50))],_=>true);
        var needs=StockAdvice.Needs(custom,active,new()).ToList();
        test(needs.Count==5 && needs.Single(x=>x.Id==100) is {Goal.Total:8,Demand:{Bag:2,Hq:4,Nq:2,Short:1}} &&
            needs.Single(x=>x.Id==103) is {Demand:{Nq:4,Hq:0,Short:10}} &&
            needs.Single(x=>x.Id==101) is {Blocked:true,Refill:false} &&
            !needs.Single(x=>x.Id==104).Refill,"Smart dedupes common and trip targets, preserves exact kits and threshold hysteresis");
        var ids=new HashSet<uint>{100,101};
        test(StockAdvice.Refill(needs,ids) is {FromKit:true,Pickup.Count:1} batch && batch.Pickup[100]==8 &&
            batch.Mix![100].RequiredHQ==7 && batch.Mix[100].AnyFloor==8 && custom.Trip?.Space==2,
            "Smart selected rehearsal retains grade floors, skips blocked rows and excludes unrelated trip items");
        var selected=StockAdvice.Refill(needs,ids)!;
        test(selected.FromAdvice && StockAdvice.ReservedIngredient(selected,102,custom) &&
            StockAdvice.ReservedIngredient(selected,101,custom) && StockAdvice.ReservedIngredient(selected,104,custom) &&
            !StockAdvice.ReservedIngredient(selected,999,custom),
            "Smart rehearsal protects unselected trip, common and band ingredients");
        var food=new Options{FoodKitActive=true,KitTopUp=true,Rules=new(){{301,new(2)}},StockBands=new(){{301,new(1,8)}}};
        ItemFacts Meal(uint id)=>Facts(id) with{Category=44};
        var mealStock=new StockIndex([S("bag",M(301,2)),S("A",M(301,8))],_=>true);
        var foodRow=StockAdvice.Needs(food,mealStock,new(),Meal).Single();
        test(foodRow.Demand.Take==6 && foodRow.Goal.Total==food.KitBatch(null,Meal).Pickup![301],
            "Smart food kit higher-target setting is shared with trip calculation");
        food.FoodKitActive=false;
        test(!StockAdvice.Needs(food,mealStock,new(),Meal).Single().Refill,
            "Smart disabled food kit respects common rule and band hysteresis");
        var grades=new Options{Rules=new(){{302,new(3,Quality.HqOnly)}},StockBands=new(){{302,new(1,10)}}};
        var both=new Stack?[]{M(302,15,true),M(302,20)};
        var extra=StockAdvice.Needs(grades,new([S("bag",both)],_=>true),new()).Single();
        var amounts=QuickStorage.ProtectedAmounts(both,grades,[],new(),extra.ReturnGoal(grades),out _);
        test(extra.Excess && amounts.SequenceEqual(new[]{5,0}),"Smart return excess keeps the opposite quality untouched");
        custom.SetNoBag(100,true);
        test(StockAdvice.Refill(StockAdvice.Needs(custom,active,new()),ids)==null,
            "Smart changed restrictions cancel rehearsal instead of switching to the entire list");

        var merge=new MergePlan(new(),new(),new(),new(){
            [new(100,false)]=1,[new(100,true)]=0,[new(103,false)]=1});
        var manual=new Dictionary<MergeKey,string>{{new(100,false),"A"},{new(103,false),"bird"}};
        var chosen=StockAdvice.MergeTargets(merge,new HashSet<uint>{100},manual,"auto");
        test(chosen.Count==1 && chosen[new(100,false)]=="A" && manual.Count==2,
            "Smart cleanup only submits checked grades that save slots, keeps manual merge destinations");
        var cleanup=new HashSet<uint>{100,103};
        StockAdvice.FilterCleanup(cleanup,[100]);
        StockAdvice.FilterCleanup(cleanup,[]);
        var available=StockAdvice.FilterCleanup(cleanup,[100,103]);
        test(available.Count==2 && StockAdvice.MergeTargets(merge,cleanup,manual,"auto").Count==0,
            "cleanup selection stays empty after clearing a search that returned no rows");
        var idle=new InventoryJournal();
        var slots=new Stack?[]{M(500,2),M(500,2),M(500,3,true)};
        var snap=new StockIndex([S("A",slots)],_=>true).Find(500).ToArray();
        StockAge Age(bool protect=false)=>StockAge.Read(idle,500,snap,StockTrends.Read(idle,Now,scope).GetValueOrDefault(500u),Now,30,protect);
        idle.Observe("A",slots,Now.AddDays(-38));
        test(Age() is {Idle:false,Bulky:true,Slow:false,ActiveDays:null},"Smart large footprint is not evidence of idle stock");
        idle.Observe("A",slots,Now);
        test(Age() is {Idle:true,Days:38,Bulky:true,Slow:true,ActiveDays:0} &&
             Age(true) is {Idle:false,Bulky:false,Slow:false},"Smart idle days use repeated reads and exclude protected cleanup");
        idle.Events.Add(Drop(500,1,1,from:"bird"));
        test(Age() is {Idle:false,ActiveDays:1,Slow:true},"Smart depletion of entire warehouse breaks idle streak");
        idle.Events.Add(Drop(500,2,1));
        test(Age() is {Slow:false,ActiveDays:2},"Smart distinct pickup and bag-use days count for turnover");
        var history=new InventoryJournal();
        history.Observe("A",slots,Now.AddDays(-21));
        history.Observe("A",[M(500,2),M(500,3),M(500,3,true)],Now.AddDays(-2));
        history.Observe("A",slots,Now);
        test(history.HeldDays("A",500,false,4,Now)==21 && history.Days("A",500,false,4)==0 &&
            history.HeldDays("A",500,false,4,Now.AddDays(2))==0,"Smart holding span survives quantity changes, stale reads cannot certify turnover");
        history.Observe("A",new Stack?[3],Now);
        history.Observe("A",slots,Now);
        test(history.HeldDays("A",500,false,4,Now)==0,"Smart empty then reacquired starts a fresh holding span");
        idle.TrimmedThrough=Now.AddDays(-1);
        test(Age() is {Slow:false,ActiveDays:null},"Smart cropped journal cannot prove low turnover");
    }
}
