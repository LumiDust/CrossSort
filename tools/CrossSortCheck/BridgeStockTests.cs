using CrossSort;

internal static class BridgeStockTests
{
    internal static void Run(Action<bool,string> test)
    {
        Stack?[] slots=new Stack?[175];
        slots[0]=new(200,false,15,999,5);
        slots[25]=new(200,true,4,999,5);
        slots[1]=new(200,true,2,999,5,true);
        slots[2]=new(201,true,8,999,5);
        Dictionary<string,Store> live=new(){{"72",new("72","A",slots,default)}};
        Dictionary<string,string> roster=new(){{"72","A"},{"73","B"}};
        var view=new InventoryScope(live,null,roster,RosterSource.Live,70);
        var map=Enumerable.Range(0,175).Select(i=>new SourceSlot(i/25,i%25)).ToArray();
        DisplayOrder Mapping()=>DisplayOrder.Create([25,25,25,25,25,25,25],map)!;
        var original=Mapping();
        (map[0],map[25])=(map[25],map[0]);
        var readings=new RetainerReadings();
        var scan=new BellScan(readings);
        var options=new Options{NoBag=[201]};
        BridgeStock? Snapshot(InventoryScope source)=>BridgeStock.Read(9,source,readings,options);
        test(!scan.Accept("72",slots,original) && !scan.Accept("72",slots,Mapping()) &&
             scan.Accept("72",slots,Mapping()),"Stock bridge requires two matching physical mappings on active scans");
        readings.Commit(live["72"]);
        test(Snapshot(view)==null,"Stock bridge does not publish partial stock as complete");
        options.Exclude.Add("73");
        var s=Snapshot(view);
        test(s!=null && s.Owners(false).SetEquals([72UL]) && s.Owners(true).SetEquals([9UL,72UL]) &&
             s.Count(200,72,10000)==4 && s.Count(200,72,10001)==15 &&
             s.Owned(200,[10001,10000,10000,12001])==19 && s.Count(200,72,-1,true)==4,
             "Stock bridge respects physical retainer pages, HQ and selected scope");
        test(s!.Count(201,72,-1)==0 && s.Count(200,73,-1)==0 && s.Owned(200,[0,12001])==0 &&
             s.Owned(200,null)==0 && s.Total(200,false)==19,"Stock bridge excludes locks, restricted and unrelated items");
        test(Snapshot(view with{Source=RosterSource.Cached})==null && BridgeStock.Read(0,view,readings,options)==null &&
             BridgeStock.Read(9,view,new(),options)==null,
             "Stock bridge refuses legacy or unverified inventory, missing ownership or order");
        live["72"]=live["72"] with{Cached=true};
        test(Snapshot(view)==null,"Stock bridge refuses archived retainer rows");
        live["72"]=live["72"] with{Cached=false};
        var row=live["72"];
        var reclassified=slots.ToArray();
        reclassified[0]=slots[0]! with{Group=8};
        test(readings.OrderFor(row with{Slots=new Stack?[176]})==null &&
             readings.OrderFor(row with{Slots=new Stack?[174]})==null &&
             readings.OrderFor(row with{Slots=reclassified})!=null &&
             readings.OrderFor(row with{Time=row.Time.AddTicks(1)})==null,
             "Stock bridge rejects a different read or size while allowing a classification change");
        var watch=new ManualWatch(readings);
        long now=0;
        bool Observe(string key,Stack?[]? items,DisplayOrder? mapping)=>
            watch.Due(key,now+=100,true) && watch.Observe(now,items,mapping);
        void Commit(Stack?[] items)
        {
            live["72"]=new("72","A",items,new DateTime(now));
            readings.Commit(live["72"]);
            watch.Published();
        }
        test(!Observe("72",slots,original) && Snapshot(view)==null,
            "Stock bridge withdraws old stock on a single page swap even with identical displayed items");
        watch.Clear();
        test(Snapshot(view)==null && !Observe("72",slots,original) && Observe("72",slots,original) &&
             Snapshot(view)==null,"Stock bridge waits for a new complete pair and its matching inventory commit after closing");
        Commit(slots);
        test(Snapshot(view)?.Count(200,72,10000)==15 && Snapshot(view)?.Count(200,72,10001)==4,
            "Stock bridge publishes the new physical pages together with their slots");
        var depleted=new Stack?[175];
        test(!Observe("72",depleted,original),"Stock bridge does not accept the first empty result");
        watch.Clear();
        test(live["72"].Slots[0]?.Count==15 && Snapshot(view)==null,
            "Stock bridge stays unavailable after returning to the list while retaining the last known inventory");
        test(!Observe("72",depleted,original) && !Observe("73",depleted,original) &&
             !Observe("72",depleted,original) && Snapshot(view)==null &&
             Observe("72",depleted,original),"Stock bridge never combines observations across retainer switches");
        Commit(depleted);
        test(Snapshot(view)?.Count(200,72,-1)==0,"Stock bridge resumes with confirmed empty stock");
        test(!Observe("72",slots,original) && !Observe("72",slots,Mapping()) &&
             !Observe("72",null,null) && !Observe("72",slots,Mapping()) && Snapshot(view)==null &&
             Observe("72",slots,Mapping()),"Stock bridge rejects an interrupted or reordered manual read");
        Commit(slots);
        test(Snapshot(view)?.Count(200,72,10001)==15,"Stock bridge restores stock after two complete matching reads");
        var move=new Transfer(new("72",0),new("bag",0),slots[0]!,null);
        Dictionary<string,Stack?[]> before=new(){{"72",slots},{"bag",new Stack?[140]}};
        var after=Schedule.Copy(before);
        move.Apply(after);
        var run=new TransferRun(new(before,after,[new("72",[move])],0),9,1){Executing=true};
        var tour=new RetainerTour(0,9,1,[],["72"],["72"]);
        tour.Step(0,new(List:true),[new("72","A",0)]);
        tour.Step(500,new(Active:"72",Menu:true));
        scan.Clear();
        scan.Accept("72",slots,Mapping());
        scan.Accept("72",slots,Mapping());
        run.Sent(move,600);
        TourAction Frame(long at)=>tour.Step(at,new(Active:"72",Inventory:true,
            Stable:scan.Accept("72",after["72"],Mapping())));
        test(run.Acknowledged(after["bag"],after["72"],1000) && Frame(1000)==TourAction.None &&
             Snapshot(view)==null,"Stock bridge holds a successful single-frame withdrawal for final verification");
        run.Confirm(1000);
        test(Frame(1500)==TourAction.CloseInventory && run.Completed==1,
            "Stock bridge allows closing on a second matching frame without sending the move again");
        Commit(after["72"]);
        test(Snapshot(view)?.Count(200,72,-1)==4,"Stock bridge publishes verified post-transfer quantities");
        after["72"][0]=slots[0];
        test(Snapshot(view)==null,"Stock bridge rejects slot mutation after verification");
        readings.Clear();
        test(Snapshot(view)==null,"Stock bridge does not carry verification across logins");
        s.Owners(false).Clear();slots[0]=null;
        test(s.Owners(false).Count==1 && s.Total(200,false)==19 && s.Total(200,true)==4,
            "Stock bridge reads immutable totals without sharing mutable ID sets");
    }
}
