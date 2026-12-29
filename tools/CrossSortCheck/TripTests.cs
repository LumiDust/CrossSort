using CrossSort;
using Stack=CrossSort.Stack;
using System.Text.Json;

internal static class TripTests
{
    internal static void Run(Action<bool,string> test)
    {
        static Stack P(int n,bool high=false)=>new(200,high,n,99,6);
        static Store S(string key,params Stack?[] slots)=>new(key,key,slots,default);
        static TransferRun Pickup(InventoryJournal book,Options options,List<Store> stores,DateTime at,bool tidy=false)
        {
            var request=options.KitBatch();
            var path=tidy?TransferPlanner.Build(stores,QuickStorage.Build(stores,options,_=>"p",
                Schedule.Copy(stores.ToDictionary(s=>s.Key,s=>s.Slots)),[],[],null,null,new(){Refill=true})):
                Restock.ForNotebook(stores,options,request,_=>"p",out _);
            var run=new TransferRun(path,1,2){Notebook=tidy?null:request};
            run.Metrics.TripLists=options.TripMembers();
            book.Observe("bag",stores[0].Slots,at);
            for(;run.Visit<path.Visits.Count;run.Visit++)
            {
                run.Index=0;
                foreach(var step in run.Current.Moves)
                {
                    run.Sent(step,0);
                    book.Verified(run,1,at);
                    run.Confirm(1);
                }
            }
            return run;
        }
        var manual=new SupplyKit{Name="常备",Active=true,Items=new(){{201,new(3)}}};
        var trip=new SupplyKit{Name="出发",Items=new(){{200,new(50,0,50)}}};
        var raid=new KitProfile{Name="零式",Lists=[manual.Id,trip.Id],Space=2};
        var rules=new Options{Kits=[manual,trip],Profiles=[raid],ActiveProfile=raid.Id};
        trip.Name="已改名";
        test(rules.KitGoals().Count==2 && rules.Enabled(trip) && !trip.Active && new SortChoice().Goal(rules)?.FreeSlots==2,
            "Trip overlay follows renames without overwriting manual state");
        var copy=JsonSerializer.Deserialize<Options>(JsonSerializer.Serialize(rules))!;
        copy.NormalizeKits();
        test(copy.Trip?.Name=="零式" && copy.KitGoals()[200].Nq==50,"Trip configuration persists by stable IDs");
        copy.Kits.RemoveAt(1);copy.Kits.Add(new(){Name=trip.Name});copy.NormalizeKits();
        test(copy.Trip==null && copy.KitGoals().Count==1 && copy.Kits[0].Active,"Trip missing reference cannot bind to same name");
        var batch=rules.KitBatch();
        List<Store> scope=[S("bag",P(20),null,null,null),S("bird",P(30),null)];
        var approved=new KitApproval{Reserve=2,Scope=["bag","bird"]};
        var rehearsal=Restock.Build(scope,rules,batch.DirectNeeds(),_=>"p",0);
        approved.Include(scope,rehearsal);
        test(approved.Allows(scope,new(){{(200,false),30}}) && !approved.Allows(scope,new(){{(200,false),31}}) &&
            !approved.Allows(scope,new(){{(200,true),1}}) && !approved.Allows([..scope,S("other",P(30))],new()),
            "Departure rehearsal enforces grade, quantity and scope");
        var tree=new SupplyTree();
        tree.Crafts[200]=3;tree.Formulas[200]=new Formula(890,200,1,new(){{222,5}});
        approved.Crafts[890]=3;approved.Gather[200]=25;approved.GatherAmount[200]=5;
        approved.Check(tree,new(){{200,25}},new StockIndex([S("bag",P(20))],_=>true));
        bool more=false;
        try{approved.Check(tree,new(){{200,25}},new StockIndex([S("bag",P(16))],_=>true));}
        catch(InvalidOperationException){more=true;}
        test(more,"Trip recheck prevents a larger gathering deficit for an unchanged absolute target");
        tree.Crafts[200]=4;more=false;
        try{approved.Check(tree);}catch(InvalidOperationException){more=true;}
        test(more,"Trip recheck refuses extra crafting");
        var path=Restock.ForNotebook(scope,rules,batch with{Approval=approved},_=>"p",out _);
        var job=new TransferRun(path,1,2){Notebook=batch};
        job.Metrics.TripLists=rules.TripMembers();
        var journal=new InventoryJournal{Owner=1};
        var now=DateTime.UtcNow;
        var splitBook=new InventoryJournal{Owner=1};
        Pickup(splitBook,rules,[S("bag",P(20),null,null,null),S("bird",P(99),null)],now);
        var splitTrend=StockTrends.Read(splitBook,now,new HashSet<string>{"bag","bird"})[200];
        test(splitBook.Receipts.Single() is {Taken:30,Before:20,Last:50,Remaining:30} &&
            splitTrend is {Median:30,Picked:30,Picks:1} && splitTrend.All.Total==0 &&
            splitBook.Events.Any(e=>e.Count==99) && splitBook.Events.Any(e=>e.Count==69),
            "Trip partial stack keeps raw history but counts only verified net pickup in receipts and trends");
        var resumeApproval=new KitApproval{Scope=["bag","bird"]};
        List<Store> firstRead=[S("bag",null,null,null,null),S("bird",P(99),null)];
        resumeApproval.Include(firstRead,Restock.Build(firstRead,rules,batch.DirectNeeds(),_=>"p",0));
        // By the time the job starts 20 are already held. The 50-unit review
        // is still an upper bound, including pickups after an interruption.
        List<Store> changed=[S("bag",P(20),null,null,null),S("bird",P(99),null)];
        var interrupted=new InventoryJournal{Owner=1};
        var resumedPath=Restock.ForNotebook(changed,rules,batch,_=>"p",out _);
        var resumed=new TransferRun(resumedPath,1,2){Notebook=batch};
        resumed.Metrics.TripLists=rules.TripMembers();
        var firstMove=resumed.Current.Moves[0];
        var midnight=now.ToLocalTime().Date.ToUniversalTime();
        resumed.Sent(firstMove,0);
        interrupted.Verified(resumed,1,midnight.AddSeconds(-1));
        resumeApproval.Confirm([firstMove]);
        resumed.Confirm(1);
        test(interrupted.Receipts.Single() is {Taken:99,Last:119} &&
             !resumeApproval.Allows(changed,new(){{(200,false),1}}),
             "Trip interruption records the in-hand stack and blocks extra pickup until confirmed split");
        var tail=resumedPath.Visits.SelectMany(x=>x.Moves).Skip(1).ToList();
        resumed=resumed.Resume(new(resumed.Expected,resumedPath.Goal,[new("bird",tail)],0));
        foreach(var step in tail)
        {
            resumed.Sent(step,2);
            interrupted.Verified(resumed,1,midnight.AddSeconds(1));
            resumeApproval.Confirm([step]);
            resumed.Confirm(3);
        }
        var resumedTrends=StockTrends.Read(interrupted,midnight.AddMinutes(1),new HashSet<string>{"bag","bird"});
        test(interrupted.Receipts.Single() is {Taken:30,Before:20,Last:50,Remaining:30} &&
            resumedTrends[200] is {Picks:1,Picked:30} && resumeApproval.Allows(changed,new(){{(200,false),20}}) &&
            !resumeApproval.Allows(changed,new(){{(200,false),21}}),
            "Trip cumulative approval and net pickup reconcile after splitting across midnight and resuming");
        var overnight=new InventoryJournal{Owner=1};
        var overnightId=Guid.NewGuid();
        StockEvent Entry(int sec,string from,string to,int amount)=>
            new(midnight.AddSeconds(sec),200,false,from,to,amount,0,0,"",true)
                {Run=overnightId,Action=StockAction.Pickup};
        overnight.Events.AddRange([Entry(-1,"A","bag",99),Entry(1,"A","bag",99)]);
        StockTrend Overnight()=>StockTrends.Read(overnight,midnight.AddMinutes(1),new HashSet<string>{"bag","A"})[200];
        test(Overnight() is {Picks:2,Picked:198,Median:99,Visits:2},
            "Trip two pickups spanning midnight retain both original dates in one run and store");
        overnight.Events.AddRange([Entry(2,"bag","A",69),Entry(3,"bag","excluded",20)]);
        test(Overnight() is {Picks:2,Picked:109,Median:55} &&
            StockTrends.Read(overnight,midnight.AddDays(13),new HashSet<string>{"bag","A"})[200].Picked==10,
            "Trip same and other warehouse returns offset the latest pickup before date and scope filters");
        var sharedBook=new InventoryJournal{Owner=1,Receipts=[
            new(Guid.NewGuid(),200,false,0,20,20,now,[trip.Id,Guid.NewGuid()]){Taken=20}]};
        Pickup(sharedBook,rules,[S("bag",P(20),null,null,null),S("bird",P(99),null)],now);
        test(sharedBook.Receipts is [{Taken:30,Before:20,Remaining:30}],
            "Trip replacing a formerly shared grade leaves a single receipt with the net pickup");
        var tidyBook=new InventoryJournal{Owner=1};
        Pickup(tidyBook,rules,[S("bag",P(20),null,null,null),S("bird",P(99),null)],now,true);
        tidyBook.Events=tidyBook.Events.Select(e=>e with{Activity="changed display text"}).ToList();
        var labeled=JsonSerializer.Deserialize<InventoryJournal>(JsonSerializer.Serialize(tidyBook))!;
        test(StockTrends.Read(labeled,now,new HashSet<string>{"bag","bird"})[200] is {Median:30,Picked:30} &&
            labeled.Receipts.Single().Taken==30,"Backpack top-up remains a net pickup across label changes and reload");
        var qualityBook=new InventoryJournal{Owner=1};
        var highKit=new SupplyKit{Active=true,Items=new(){{200,new(10,10,0)}}};
        var normalKit=new SupplyKit{Active=true,Items=new(){{200,new(10,0,10)}}};
        var high=Pickup(qualityBook,new(){Kits=[highKit]},[S("bag",null,null,null),S("bird",P(10,true),null)],now);
        var normal=Pickup(qualityBook,new(){Kits=[highKit,normalKit]},
            [S("bag",P(10,true),null,null),S("bird",P(10),null)],now.AddMinutes(1));
        test(qualityBook.TripItems(highKit) is [{Hq:true,Taken:10}] && qualityBook.LatestTrip(highKit.Id)==high.Metrics.TripRun &&
            qualityBook.TripItems(normalKit) is [{Hq:false,Taken:10}] && qualityBook.LatestTrip(normalKit.Id)==normal.Metrics.TripRun,
            "Trip quality-specific pickup cannot retire a satisfied opposite-grade list");
        journal.Observe("bag",scope[0].Slots,now);
        foreach(var m in job.Current.Moves)
        {
            job.Sent(m,0);
            approved.Confirm([m]);
            journal.Verified(job,1,now);
            job.Confirm(1);
        }
        test(!approved.Allows(scope,new(){{(200,false),1}}),"Departure cannot reuse pickup authorization after partial recovery");
        rules.ActiveProfile=Guid.Empty;
        test(journal.Receipts.Single() is {Before:20,Remaining:30,Last:50} && !rules.Enabled(trip) && manual.Active,
            "Trip journals only verified incremental stock");
        var live=new Stack?[]{P(38),P(9,true),null,null};
        journal.Observe("bag",live,now);
        var goal=journal.ReturnGoal(trip,live)!;
        Plan Return(Stack?[] bag)
        {
            List<Store> stores=[S("bag",bag),S("bird",null,null)];
            return QuickStorage.Build(stores,rules,_=>"p",Schedule.Copy(stores.ToDictionary(s=>s.Key,s=>s.Slots)),
                [],[],null,null,goal);
        }
        var result=Return(live);
        test(result.Result["bag"][0]?.Count==20 && result.Result["bag"][1]?.Count==9 &&
            result.Result["bird"][0]?.Count==18,"Trip returns 18 of 38, protecting initial 20 and opposite grade");
        manual.Items[200]=new(30);
        test(Return(live).Result["bag"][0]?.Count==21,"Trip shares flexible retention with the nine protected HQ items");
        manual.Items[200]=new(30,0,30);
        test(Return(live).Result["bag"][0]?.Count==30,"Trip preserves larger active kit demand");
        test(Return([P(41),null]).Result["bag"][0]?.Count==41,"Trip return rejects increases after preview");
        var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try
        {
            journal.Save(file);var loaded=InventoryJournal.Load(file,1);
            test(loaded.ReturnGoal(trip,live)?.Limits?[(200,false)].Keep==20,"Trip verified receipts survive reload");
            loaded.Observe("bag",result.Result["bag"],now.AddMinutes(1));
            test(loaded.ReturnGoal(trip,result.Result["bag"])==null,"Trip repeated return has no surplus");
        }
        finally{File.Delete(file);}
        var draft=new TripReturnDraft(journal,trip,rules,live,new(),false);
        test(draft.Rows.Single() is {Amount:8,Current:38,Receipt.Taken:30} &&
            draft.SelectedGoal()?.Limits?[(200,false)].Keep==30,"Trip receipt compares actual take and current rule-adjusted return");
        var oldId=Guid.NewGuid();
        var latestId=Guid.NewGuid();
        var both=new SupplyKit{Items=new(){{200,new(20,10,10)}}};
        var hold=new Options{Kits=[both,new(){Active=true,Items=new(){{200,new(10)}}}]};
        var exchange=new InventoryJournal{Owner=1,Receipts=[
            new(latestId,200,true,0,10,10,now,[both.Id]){Taken=10},
            new(latestId,200,false,0,10,10,now,[both.Id]){Taken=10}]};
        var swap=new TripReturnDraft(exchange,both,hold,[P(10,true),P(10),null],new(),false);
        test(swap.Selected.SetEquals([(200,true)]) && swap.Rows.Single(r=>!r.Receipt.Hq).Amount==0,
            "Trip starts with one returnable grade when both share a ten-unit floor");
        swap.Select([]);
        test(swap.Rows.Single(r=>!r.Receipt.Hq).Amount==10 && swap.SelectedGoal()==null,
            "Trip clearing HQ credits the kept grade and enables a ten-unit NQ return");
        swap.Select([(200,false)]);
        test(swap.Rows.Single(r=>r.Receipt.Hq) is {Amount:0,Reason:"规则保留"} && swap.SelectedGoal() is {Limits.Count:1} nq &&
            nq.Allows(P(1)) && !nq.Allows(P(1,true)) && nq.Limits![(200,false)].Keep==0,
            "Trip changing grade preserves the flexible quota and excludes unchecked HQ");
        var older=new InventoryJournal{Owner=1,Receipts=[
            new(oldId,200,false,20,18,38,now,[trip.Id]),
            new(latestId,201,false,0,2,2,now.AddMinutes(1),[trip.Id])]};
        test(older.ReturnGoal(trip,live)==null,"Trip removing latest item cannot reactivate older pickup");
        var companion=new SupplyKit{Items=new(){{200,new(60)},{202,new(8)}}};
        var common=new SupplyKit{Items=new(){{200,new(20)}},Active=true};
        var grouped=new Options{Kits=[trip,companion,common]};
        var groupJournal=new InventoryJournal{Owner=1,Receipts=[
            new(latestId,200,false,0,15,15,now,[trip.Id,companion.Id]){Taken=15},
            new(latestId,200,true,20,5,25,now,[companion.Id]){Taken=5},
            new(latestId,202,false,0,8,8,now,[companion.Id]){Taken=8}]};
        var pack=new Stack?[]{P(15),P(25,true),new Stack(202,false,8,99,6),null};
        var one=new TripReturnDraft(groupJournal,trip,grouped,pack,new(),false);
        test(one.HasOthers && one.Rows.Single().Amount==15,"Trip default stays on one list even for shared receipts");
        var combined=new TripReturnDraft(groupJournal,trip,grouped,pack,new(),true);
        test(combined.Rows.Count==3 && combined.Rows.Sum(x=>x.Amount)==28,
            "Trip combined return counts shared items once and credits the original 20 HQ toward the active goal");
        combined.Select(combined.Selected.Where(key=>key!=(200u,true)));
        var partialGoal=combined.SelectedGoal()!;
        test(!partialGoal.Allows(P(1,true)) && partialGoal.Allows(P(1)) &&
            groupJournal.CanReturn(partialGoal,pack),"Trip keeps unchecked grades out of the final goal");
        List<Store> pickup=[S("bag",pack),S("bird",null,null,null,null)];
        var prior=pickup.ToDictionary(s=>s.Key,s=>s.Slots);
        var planned=QuickStorage.Build(pickup,grouped,_=>"p",Schedule.Copy(prior),[],[],null,null,partialGoal);
        var scheduled=QuickStorage.ScheduleInbound(prior,planned);
        test(scheduled.Target?.ReceiptRun==latestId && scheduled.Goal["bag"][1]?.Count==25 &&
            scheduled.Goal["bird"].OfType<Stack>().Sum(x=>x.Count)==23,
            "Trip selected return survives scheduling and credits protected holdings");
        combined.Select([]);
        test(combined.SelectedGoal()==null,"Trip empty selection cannot expand to a full return");
        companion.Active=true;
        test(!new TripReturnDraft(groupJournal,trip,grouped,pack,new(),true).HasOthers,
            "Trip active companion never joins the selected list");
        groupJournal.Observe("bag",[P(19),pack[1],pack[2],null],now);
        groupJournal.Observe("bag",pack,now);
        test(!groupJournal.CanReturn(partialGoal,pack),"Trip rejects mixed stock even after count falls back to preview");
        journal.Observe("bag",[P(39),null,null,null],now.AddMinutes(2));
        test(journal.ReturnGoal(trip,live)==null,"Trip unrelated increase invalidates prior receipt");
    }
}
