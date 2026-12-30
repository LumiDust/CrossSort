using CrossSort;

internal static class CollectionSpaceTests
{
    internal static void Run(Action<bool,string> test)
    {
        const uint id=201;
        var item=new DresserSlot(0,id,0,0,0,false,false);
        var ready=new CollectionCheck(true,false,true,false,true,"");
        var now=DateTime.UtcNow;
        Store Warehouse(string key,bool cached=false,bool locked=false)=>
            new(key,key,[new(id,false,1,1,7,locked)],now){Cached=cached};
        CollectionSpace View(DresserSlot[] slots,bool live=true,Store[]? stock=null,
            bool stale=false,bool carried=false,bool stored=false)=>
            new(new CollectionIndex(new StockIndex(stock??[],_=>true),stale,
                carried?[(id,"兵装库")]:[],new(now,slots),live,stored?[id]:[],true,null));

        var clean=View([item]);
        test(clean.Inspect(id,ready) is {Read:1,Cached:0,Slot:0,Savings:1,Reason:""},
            "Collection space counts a verified standalone dresser slot, including physical slot zero");
        test(clean.Inspect(id,ready with{Stored=null}).Savings==0 &&
            clean.Inspect(id,ready with{CabinetChecked=false}).Savings==0 &&
            clean.Inspect(id,ready with{Eligible=false}).Savings==0 &&
            clean.Inspect(id,ready with{Stored=true}).Savings==0 &&
            View([item],stored:true).Inspect(id,ready).Savings==0,
            "Collection space requires a verified, eligible and unoccupied cabinet entry");
        test(clean.Inspect(id,ready with{BagSpace=false}).Savings==0 &&
            clean.Inspect(id,ready with{BagSpace=null}).Savings==0 &&
            clean.Inspect(id,ready with{TransferBlock=null}).Savings==0,
            "Collection space denies incomplete transfer checks and a full or unread bag");
        var registered=DresserReview.Block(item,1,0,false,true,false);
        var protectedGear=new Options{ProtectedGear=[id]};
        test(clean.Inspect(id,ready with{TransferBlock=registered}).Reason==registered &&
            clean.Inspect(id,ready with{Reserved=protectedGear.GearReserved(id)}).Savings==0 &&
            clean.Inspect(id,ready with{TransferBlock=DresserReview.Block(item,1,1,false,false,false)}).Savings==0,
            "Collection space respects normal protection, gearset registration and carried-item checks");
        DresserSlot[] blocked=[item with{Stain0=1},item with{Stain1=3},item with{Stain0=null},
            item with{Stain1=null},item with{Referenced=true},item with{Referenced=null},item with{Hq=true},
            item with{Hq=null},item with{Slot=DresserCache.Capacity},item with{OutfitId=700}];
        test(blocked.All(slot=>View([slot]).Inspect(id,ready) is {Savings:0,Reason.Length:>0}),
            "Collection space excludes dyed, unknown, plate-referenced, HQ, invalid and outfit entries");
        var second=item with{Slot=1,Id=202};
        var mixed=View([item,second,new(2,203,880),new(2,204,880),item with{Slot=3,Id=205,Stain0=2}]);
        test(mixed.Candidates([id,id,202,203,204,205,206],_=>ready).SetEquals([id,202u]) &&
            mixed.Candidates([id,202],i=>ready with{Reserved=i==202}).SetEquals([id]) &&
            View([item,item with{Slot=4}]).Inspect(id,ready).Savings==0 &&
            View([item,second with{Slot=0}]).Candidates([id,202],_=>ready).Count==0,
            "Collection space filters by ID once and never counts a shared or ambiguous physical slot");

        var cached=View([item],false,[Warehouse("A",true),Warehouse("B",true)]);
        test(cached.Index.Multiple(id) && cached.Inspect(id,ready) is {Read:0,Cached:3,Savings:0} &&
            View([item],false).Inspect(id,ready).Savings==0 &&
            View([item],stock:[Warehouse("A",true)]).Inspect(id,ready) is {Read:1,Cached:1,Savings:0} &&
            View([item],stock:[Warehouse("A")],stale:true).Inspect(id,ready).Savings==0,
            "Collection space treats cross-cache and stale sightings as leads only");
        var remote=View([item],stock:[Warehouse("A"),Warehouse("B")]);
        test(remote.Inspect(id,ready) is {Read:3,Cached:0,Savings:1} &&
            View([],stock:[Warehouse("A"),Warehouse("B")]).Inspect(id,ready).Savings==0 &&
            View([item],stock:[Warehouse("A",locked:true)]).Inspect(id,ready).Savings==0 &&
            View([item],stock:[Warehouse("bag")]).Inspect(id,ready).Savings==0 &&
            View([item],carried:true).Inspect(id,ready).Savings==0,
            "Collection space counts only the dresser slot, never duplicate warehouse or equipped copies");
        test(remote.Index.Dresser!.UsedSlots==1 && remote.Index.Find(id).Count==3 &&
            remote.Index.Find(id).Count(x=>x.Storage?.Included==true)==2,
            "Collection space leaves the source index and warehouse participation untouched");
    }
}
