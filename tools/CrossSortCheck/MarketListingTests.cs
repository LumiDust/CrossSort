using Stack=CrossSort.Stack;

namespace CrossSort;

internal static class MarketListingTests
{
    internal static void Run(Action<bool,string> test)
    {
        test(MarketListing.Capacity==20 && MarketListing.CanStart(20,0) && MarketListing.CanStart(1,19) &&
            !MarketListing.CanStart(2,19) && !MarketListing.CanStart(1,20) && !MarketListing.CanStart(21,0),
            "Market listing reserves one free slot per selected stack");
        test(!MarketListing.CanStart(0,0) && !MarketListing.CanStart(-1,1) &&
            !MarketListing.CanStart(1,-1) && !MarketListing.CanStart(int.MaxValue,1),
            "Market listing rejects invalid or overflowing selection counts");

        var item=new Stack(4552,true,10,999,6);
        CheckLanding(test,item);
        CheckSaleReceipt(test,item);
        var excluded=new Options();
        excluded.NoBag.Add(item.Id);
        var kit=new SupplyKit{Active=true,Items={[item.Id]=new(5)}};
        excluded.Kits.Add(kit);
        test(MarketListing.Reserved(excluded,item.Id,new(),new HashSet<uint>()),
            "Market listing preserves enabled kit items even when backpack refills are excluded");
        kit.Active=false;
        test(!MarketListing.Reserved(excluded,item.Id,new(),new HashSet<uint>()),
            "Market listing ignores an inactive list with no other reservations");
        var options=new Options();
        options.Targets[5000]=new(10,2);
        Dictionary<uint,List<Formula>> recipes=new(){[5000]=[new(10,5000,1,new(){[item.Id]=2})]};
        Store cached=new("bag","背包",[new(5000,false,2,999,6)],DateTime.Now);
        var reserved=MarketListing.Reservations(options,[item],cached,_=>true,recipes);
        test(reserved.Error=="" && reserved.Needs[item.Id]==4 && options.GearReserved(item.Id,reserved) &&
            !options.GearReserved(4999,reserved) && options.GearReserved(5000,reserved),
            "Market listing recalculates crafting reservations from live bag without a prior preview");
        var stock=new Stack?[175];
        stock[0]=cached.Slots[0];
        var sourceStore=new Store("A","A",stock,DateTime.Now);
        bool Protect(Store? store,bool include=true)=>options.GearReserved(item.Id,
            MarketListing.Reservations(options,[item],store,key=>include || key=="bag",recipes));
        test(Protect(null) && Protect(sourceStore with{Cached=true}) && Protect(sourceStore,false) &&
            Protect(sourceStore with{Slots=stock[..150]}) && !Protect(sourceStore),
            "Market listing: stale, unselected and incomplete finished stock cannot release reserved crafting materials");
        var bad=MarketListing.Reservations(options,[item],cached,_=>true,new());
        test(bad.Error!="","Market listing fails closed if a crafting target cannot be evaluated");
        var order=DisplayOrder.Create([2,1],[new(1,0),new(0,1),new(0,0)])!;
        var pick=new DepositPick(0,new(1,0),item);
        Stack?[] actual=[item,item,null];
        test(MarketListing.Matches(pick,order,actual) &&
            !MarketListing.Matches(pick with{Physical=new(0,1)},order,actual) &&
            !MarketListing.Matches(pick with{Slot=1},order,actual),
            "Market listing binds both the selected display cell and physical slot even for identical stacks");
        test(!MarketListing.Matches(pick,order,[null,item,null]) &&
            !MarketListing.Matches(pick,order,[item with{Id=5333},item,null]) &&
            !MarketListing.Matches(pick,order,[item with{Hq=false},item,null]) &&
            !MarketListing.Matches(pick,order,[item with{Count=9},item,null]) &&
            !MarketListing.Matches(pick,order,[item with{Locked=true},item,null]),
            "Market listing rejects an emptied, replaced, changed or protected source");

        SaleStack source=new(4552,true,10),part=new(4552,true,4),left=new(4552,true,6);
        SaleStack nq=new(4552,false,4),other=new(5333,true,4);
        SaleStack[] before=[part,nq,part,other,source];
        SaleStack[] reordered=[other,source,part,part,nq];
        ListingResult Check(SaleStack? remaining,SaleStack[] after)=>MarketListing.Check(source,remaining,before,after);
        test(Check(source,reordered)==ListingResult.Waiting && Check(null,reordered)==ListingResult.Waiting &&
            Check(left,reordered)==ListingResult.Waiting && Check(source,[..reordered,part])==ListingResult.Waiting,
            "Market listing waits for both source and listing updates in either order");
        test(Check(null,[..reordered,source])==ListingResult.Listed &&
            Check(left,[part,..reordered])==ListingResult.Listed,
            "Market listing verifies full and partial sales including duplicate listings and reordering");
        test(Check(left,[..reordered,nq])==ListingResult.Mismatch &&
            Check(left,[..reordered,other])==ListingResult.Mismatch &&
            Check(left,[..reordered,source])==ListingResult.Mismatch &&
            Check(null,[..reordered,part])==ListingResult.Mismatch,
            "Market listing matches the exact ID, grade and quantity removed from the selected stack");
        test(Check(left,[..reordered,part,other])==ListingResult.Mismatch &&
            Check(left,[part,nq,other,source])==ListingResult.Mismatch &&
            Check(left,[part,nq,part,other,left,left,part])==ListingResult.Mismatch &&
            Check(left,[part,nq,part,other,source with{Count=14}])==ListingResult.Mismatch,
            "Market listing rejects concurrent additions, cancellations and edits even when totals look plausible");
        test(Check(other,[..before,part])==ListingResult.Mismatch &&
            Check(left with{Hq=false},[..before,part])==ListingResult.Mismatch &&
            Check(source with{Count=11},before)==ListingResult.Mismatch &&
            Check(left with{Count=0},before)==ListingResult.Mismatch &&
            MarketListing.Check(source with{Count=0},null,[],[])==ListingResult.Mismatch,
            "Market listing rejects a replaced, growing or invalid source stack");
        var full=Enumerable.Repeat(other,20).ToArray();
        SaleStack shard=new(2,false,50),cluster=new(19,false,100);
        test(MarketListing.Check(source,null,[shard,cluster],[cluster,source,shard])==ListingResult.Listed &&
            MarketListing.Check(shard,null,[cluster],[cluster,shard])==ListingResult.Mismatch,
            "Market listing permits prior crystal offers without selecting from crystal inventory");
        test(MarketListing.Check(source,null,full,[..full,source])==ListingResult.Mismatch &&
            MarketListing.Check(source,null,full[..19],[..full[..19],source])==ListingResult.Listed,
            "Market listing accepts the last free slot but never a twenty-first sale");
    }

    private static void CheckSaleReceipt(Action<bool,string> test,Stack item)
    {
        var pick=new DepositPick(0,new(0,0),item);
        SaleStack source=new(item.Id,item.Hq,item.Count);
        var remapped=DisplayOrder.Create([3],[new(0,1),new(0,0),new(0,2)])!;
        Stack?[] bag=[item,null,null];
        test(MarketListing.Check(source,null,[],[source])==ListingResult.Listed &&
            MarketListing.ConfirmRemainder(pick,null,remapped,bag),
            "Listing receipt: completed bag offer must not wait for the emptied cell to regain its display index");
        test(!MarketListing.ConfirmRemainder(pick,null,remapped,[null,item,null]) &&
            !MarketListing.ConfirmRemainder(pick with{Physical=new(1,0)},null,remapped,bag) &&
            !MarketListing.Matches(pick,remapped,bag),
            "Listing receipt: an unrelated empty cell cannot confirm a sale or relax preflight");
        var left=source with{Count=6};
        test(MarketListing.ConfirmRemainder(pick,left,remapped,[item,item with{Count=6},null]) &&
            !MarketListing.ConfirmRemainder(pick,left,remapped,[item with{Count=6},item,null]),
            "Listing receipt: split offers verify the remainder in the approved physical cell");
        SaleStack prior=new(5333,false,5);
        var receipt=new ListingReceipt(pick,[prior],0,175);
        test(!receipt.ReportDelay(2499,0) && !receipt.ReportDelay(9000,8500) &&
            receipt.ReportDelay(11000,8500) && !receipt.ReportDelay(13500,8500),
            "Listing receipt: report one delay after dialog closure without counting manual pricing time");
        test(receipt.ExpectedOccupancy(174,null) && !receipt.ExpectedOccupancy(175,null) &&
            receipt.ExpectedOccupancy(175,left) && !receipt.ExpectedOccupancy(174,left),
            "Listing receipt: retainer occupancy follows full and partial removals independently of the roster counter");
        test(receipt.Observe(200,null,[prior,source])==ListingResult.Waiting &&
            receipt.Observe(400,null,[source,prior])==ListingResult.Listed,
            "Listing receipt: fast DR sale verifies within two polls without observing the price dialog or waiting for UI counters");
        var readings=new RetainerReadings();
        var scan=new BellScan(readings);
        var cells=Enumerable.Range(0,175).Select(i=>new SourceSlot(i/25,i%25)).ToArray();
        DisplayOrder Mapping()=>DisplayOrder.Create([25,25,25,25,25,25,25],cells)!;
        var order=Mapping();
        Stack?[] slots=Enumerable.Repeat<Stack?>(item,175).ToArray();
        slots[0]=null;
        bool Stable(Stack?[] current)=>receipt.StableRetainer(scan,"A",current,order,null);
        test(!Stable(slots) && !Stable(slots[..174]) && !Stable(slots),
            "Listing receipt: single or incomplete inventory reads cannot replace retainer cache");
        slots=slots.ToArray();
        slots[2]=item with{Count=4};
        test(!Stable(slots),"Listing receipt: changed stack elsewhere restarts retainer verification");
        (cells[3],cells[4])=(cells[4],cells[3]);
        order=Mapping();
        test(!Stable(slots) && Stable(slots),"Listing receipt: sorter and full inventory must both settle");
        var published=new Store("A","A",slots,DateTime.Now);
        readings.Commit(published);
        test(readings.OrderFor(published)==order,"Listing receipt: the confirmed snapshot remains available to the IPC bridge");
        receipt=new(pick,[prior],0,2);
        test(receipt.Observe(200,source,[source,prior])==ListingResult.Waiting && receipt.Status.Contains("来源") &&
            receipt.Observe(400,null,[source,prior])==ListingResult.Waiting &&
            receipt.Observe(600,null,[prior])==ListingResult.Waiting && receipt.Status.Contains("出售栏") &&
            receipt.Observe(800,null,[source,prior])==ListingResult.Waiting &&
            receipt.Observe(1000,null,[source,prior])==ListingResult.Listed,
            "Listing receipt: one-sided or transient changes cannot advance a batch");
        receipt=new(pick,[],0,2);
        test(receipt.Observe(200,null,[source])==ListingResult.Waiting &&
            receipt.Observe(400,left,[source with{Count=4}])==ListingResult.Waiting &&
            receipt.Observe(600,left,[source with{Count=4}])==ListingResult.Listed &&
            receipt.Observe(800,null,[source,prior])==ListingResult.Mismatch,
            "Listing receipt: a different quantity needs new evidence and concurrent sales are rejected");
    }

    private static void CheckLanding(Action<bool,string> test,Stack item)
    {
        var original=DisplayOrder.Create([3],[new(0,0),new(0,1),new(0,2)])!;
        var swapped=DisplayOrder.Create([3],[new(0,1),new(0,0),new(0,2)])!;
        var unrelated=DisplayOrder.Create([3],[new(0,1),new(0,2),new(0,0)])!;
        var next=item with{Id=4021};
        foreach(string from in new[]{"bird","A"})
        {
            Dictionary<string,Stack?[]> before=new(){{"bag",[null,null,item]},{from,[item,next]}};
            Dictionary<string,Stack?[]> goal=new(){{"bag",[item,next,item]},{from,[null,null]}};
            Transfer first=new(new(from,0),new("bag",0),item,null);
            Transfer second=new(new(from,1),new("bag",1),next,null);
            TransferRun run=new(new(before,goal,[new(from,[first,second])],0),1,1);
            run.Sent(first,0);
            Stack?[] bag=[null,item,item],remote=[null,next];
            bool Match(DisplayOrder order,Stack?[] actual,Stack?[] stock,params int[] pins)=>
                MarketListing.BindLanding(run,original,order,actual,stock,pins.ToHashSet());
            test(!Match(original,bag,remote) && !Match(unrelated,bag,remote) && !Match(swapped,bag,remote,1) &&
                 !Match(swapped,bag,before[from]) && !Match(swapped,[null,item,null],remote) &&
                 run.Pending==first && run.Current.Moves[1]==second,
                 $"Market listing {from} rejects a different landing, a reserved cell and unrelated changes");
            test(Match(swapped,bag,remote) && run.Pending?.To.Slot==1 && run.Current.Moves[1].To.Slot==0 &&
                 run.Acknowledged(bag,remote,500),
                 $"Market listing {from} follows its exact physical transit slot through empty cell remapping");
            run.Confirm(500);
            run.Sent(run.Current.Moves[run.Index],1000);
            test(run.Match([next,item,item],[null,null]) && run.Current.Moves.Count==2 &&
                 run.Path.Goal["bag"].SequenceEqual(new Stack?[]{next,item,item}),
                 $"Market listing {from} keeps the next pickup distinct without any extra inventory move");
        }
    }
}
