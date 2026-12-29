using CrossSort;
using Stack=CrossSort.Stack;
using System.Text.Json;

internal static class TripTests
{
    internal static void Run(Action<bool,string> test)
    {
        static Stack P(int n,bool high=false)=>new(200,high,n,99,6);
        static Store S(string key,params Stack?[] slots)=>new(key,key,slots,default);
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
        combined.Selected.Remove((200,true));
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
        combined.Selected.Clear();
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
