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
        (map[0],map[25])=(map[25],map[0]);
        Dictionary<string,DisplayOrder> order=new(){{"72",DisplayOrder.Create([25,25,25,25,25,25,25],map)!}};
        var options=new Options{NoBag=[201]};
        BridgeStock? Snapshot(InventoryScope source)=>BridgeStock.Read(9,source,order,options);
        test(Snapshot(view)==null,"Stock bridge does not publish partial stock as complete");
        options.Exclude.Add("73");
        var s=Snapshot(view);
        test(s!=null && s.Owners(false).SetEquals([72UL]) && s.Owners(true).SetEquals([9UL,72UL]) &&
             s.Count(200,72,10000)==4 && s.Count(200,72,10001)==15 &&
             s.Owned(200,[10001,10000,10000,12001])==19 && s.Count(200,72,-1,true)==4,
             "Stock bridge respects physical retainer pages, HQ and selected scope");
        test(s!.Count(201,72,-1)==0 && s.Count(200,73,-1)==0 && s.Owned(200,[0,12001])==0 &&
             s.Owned(200,null)==0 && s.Total(200,false)==19,"Stock bridge excludes locks, restricted and unrelated items");
        s.Owners(false).Clear();slots[0]=null;
        test(s.Owners(false).Count==1 && s.Total(200,false)==19 && s.Total(200,true)==4,
            "Stock bridge reads immutable totals without sharing mutable ID sets");
        test(Snapshot(view with{Source=RosterSource.Cached})==null && BridgeStock.Read(0,view,order,options)==null &&
             BridgeStock.Read(9,view,new Dictionary<string,DisplayOrder>(),options)==null,
             "Stock bridge refuses legacy or unverified inventory, missing ownership or order");
        live["72"]=live["72"] with{Cached=true};
        test(Snapshot(view)==null,"Stock bridge refuses archived retainer rows");
    }
}
