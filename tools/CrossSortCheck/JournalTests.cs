using CrossSort;
using Stack=CrossSort.Stack;

internal static class JournalTests
{
    private static void GearPickups(Action<bool,string> test)
    {
        var task=new GearLeve(55,"理符","裁衣匠",50,"受理人",1,1,1);
        var use=new GearUse(201,"衣服","骑士",new(11,"套装"),[task]);
        var coffer=new GearAdvice(200,true,false,1,"箱子",[use]);
        List<Store> stores=[new("bag","背包",[null,null],default),
            new("A","雇员",[new Stack(200,false,1,1,7)],default)];
        var book=new InventoryJournal{Owner=19};
        foreach(bool leve in new[]{false,true})
        {
            var order=GearOrder.Create(coffer,use,leve?task:null,leve?new(42,"收货人",2,default):null,stores);
            var path=GearOrder.Pickups([order],stores,0)!;
            int prior=book.Events.Count;
            void Verified(TransferRun job,int count)
            {
                book.Verified(job,count,DateTime.UtcNow);
                // Simulate delivery of the same acknowledgement before the cursor advances.
                if(book.Events.Count==prior+1)job.Metrics.NotifyVerified(job,count);
            }
            TransferRun Start()=>TransferRun.GearPickup(path,19,2,(_,_,_)=>-1,Verified);
            var failed=Start();
            var move=failed.Current.Moves.Single();
            failed.Sent(move,0,6);
            test(!failed.Acknowledged(path.Before["bag"],path.Before["A"],500) && failed.Expired(9000) &&
                !failed.AutoRecover && !failed.Fast && !failed.CanRetry(3000) && book.Events.Count==prior,
                "Unconfirmed gear pickup does not retry or create journal entries");
            var pickup=Start();
            pickup.Sent(move,0);
            test(book.Events.Count==prior && pickup.Acknowledged(path.Goal["bag"],path.Goal["A"],500),
                "Gear pickup waits for both sides before journaling");
            pickup.Confirm(500);
            book.Observe("A",path.Goal["A"],DateTime.UtcNow);
            book.Observe("bag",path.Goal["bag"],DateTime.UtcNow);
            test(book.Events.Count==prior+1 && book.Events[^1] is
                {Verified:true,Activity:"装备取件",From:"A",To:"bag",Id:200,Count:1,Before:1,After:0} row &&
                row.Run==pickup.Metrics.TripRun && book.Events.Select(e=>e.Run).Distinct().Count()==prior+1,
                (leve?"Leve":"Cabinet")+" pickup produces exactly one verified two-sided movement per run");
        }
    }

    internal static void Run(Action<bool,string> test)
    {
        GearPickups(test);
        static Stack M(uint id,int count,bool hq=false)=>new(id,hq,count,99,6);
        static Store S(string key,params Stack?[] slots)=>new(key,key,slots,default);
        var stable=new JournalBag();
        var probeBag=new Stack?[140];probeBag[0]=M(100,10);
        test(!stable.Accept(probeBag) && !stable.Accept(new Stack?[140]) && !stable.Accept(probeBag) &&
            stable.Accept(probeBag) && !stable.Accept(probeBag) && !stable.Accept(null) && !stable.Accept(probeBag),
            "Journal ignores transient empty bag and resets after incomplete snapshots");
        var journal=new InventoryJournal{Owner=19};
        var now=new DateTime(2026,11,30,4,0,0,DateTimeKind.Utc);
        journal.Observe("A",[M(100,4),null],now.AddDays(-42));
        test(journal.Days("A",100,false,4)==0,"Journal first read has no idle time");
        journal.Observe("A",[null,M(100,4)],now.AddDays(-10));
        test(journal.Events.Count==0 && journal.Days("A",100,false,4)==32 && journal.Days("A",100,false,7)==0,
            "Journal reorder does not create a deposit or change idle days");
        journal.Observe("A",[M(100,3,true),M(100,1)],now.AddDays(-9));
        test(journal.Events.Count==2 && journal.Events.All(x=>!x.Verified && x.Count==3) &&
            journal.Events.Any(x=>x.To=="" && x.Before==4 && x.After==1) &&
            journal.Events.Any(x=>x.Hq && x.From=="" && x.After==3),"Journal snapshots distinguish grades and never invent a source");
        journal.Observe("A",[M(100,2)],now.AddDays(-8));
        test(journal.Events.Count==2 && journal.Days("A",100,false,2)==0,"Journal capacity change only resets baseline");
        for(int i=0;i<3;i++)
        {
            journal.Observe("A",[M(100,2),M(123,2)],now.AddDays(-7+i*2));
            journal.Observe("A",[M(100,2),M(123,6)],now.AddDays(-7+i*2).AddHours(1));
            journal.Observe("A",[M(100,2),M(123,2)],now.AddDays(-7+i*2).AddHours(2));
            journal.Events.Add(new(now.AddDays(-3+i),456,false,"bag","A",1,0,1,"整理",true));
        }
        test(StockTrends.Read(journal,now,new HashSet<string>{"A"}).GetValueOrDefault(123u) is {Destination:"A",Id:123,Median:4,Picks:3},"Journal history learns independent sessions and ignores automatic sorting");
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try
        {
            journal.Save(path);
            var copy=InventoryJournal.Load(path,19);
            test(journal.Events.SequenceEqual(copy.Events) && !journal.Dirty && copy.Latest["A"].Items.Length==2,"Journal round trip");
            bool refused=false;
            try{InventoryJournal.Load(path,99);}catch(InvalidDataException){refused=true;}
            test(refused,"Journal refuses other character");
        }
        finally{File.Delete(path);}
        var opts=new Options{Rules=new(){{100,new(12,Quality.NqOnly)}},
            Kits=[new(){Active=true,Items=new(){{100,new(10)}}},new(){Active=true,Items=new(){{100,new(5,5)}}}]};
        var batch=opts.KitBatch();
        var stock=new StockIndex([S("bag",new Stack?[3]),S("A",M(100,10))],_=>true);
        var demand=Restock.Count(stock,opts,100,batch.Pickup![100],batch.Mix![100]);
        test(demand.Nq==10 && demand.Hq==0 && demand.Short==5,"Journal simultaneous any-grade floor survives conflicting HQ-only goal and NQ rule");
        opts.KitTopUp=true;
        var tree=new SupplyTree();tree.Needs[100]=21;tree.Needs[102]=30;
        test(opts.KitBatch(tree).Pickup is {Count:1} higher && higher[100]==21 && opts.KitBatch().Pickup![100]==12,
            "Journal opt-in kit targets only raise matching rows");
        opts=new Options{StockBands=new(){{100,new(3,9)}}};
        int CanStore(int n)=>QuickStorage.Movable([M(100,n)],opts,[],new())[0];
        test(CanStore(5)==0 && CanStore(15)==6,"Journal protect existing stock up to high band");
        opts.NoBag.Add(100);
        test(CanStore(5)==5,"Journal no-bag rule overrides band");
        var snapshot=WarehouseValue.Read("",[S("A",M(100,13),M(105,4)),S("B",M(105,11),M(108,1))],
            _=>true,(id,_)=>id==108?null:(int)id);
        test(snapshot.Sorted("B",false,i=>i.ToString())[0] is {Id:105,Count:15} &&
            snapshot.Sorted("unit",true,i=>i.ToString())[^1].Id==108,"Journal valuation matrix sorts per warehouse with absent price last");
        var quote=new MarketQuote{ManualNq=27};
        for(int i=0;i<27;i++)quote=quote.Updated(new(){Fetched=now.AddMinutes(i),Nq=i+1});
        test(quote.Trend.Length==19 && quote.Trend[^1].Nq==26 && quote.ManualNq==27,"Journal keeps bounded listing history and manual override");
        const string json="""{"itemID":5333,"worldID":1167,"entries":[{"hq":true,"pricePerUnit":333,"quantity":33,"timestamp":1798293184},{"hq":false,"pricePerUnit":1,"quantity":0,"timestamp":123}]}""";
        test(MarketFeed.ReadHistory(json,1167,5333) is [{Quantity:33,Hq:true,Price:333}],"Journal valid sales only");
        bool wrongMarket=false;
        try{MarketFeed.ReadHistory(json,1166,5333);}catch(InvalidDataException){wrongMarket=true;}
        test(wrongMarket,"Journal rejects history from wrong world");
        var native=new NativeStock(null,new(){{123,10},{8,200}},new(){{130,5}},
            new(){{123,new(2,0,0,8)}},new());
        var raw=native.Materials();
        test(raw.Needs.Count==1 && raw.Needs[123]==10 && raw.Mix![123].RequiredHQ==2,
            "Journal native budget skips optional precrafts and crystals while preserving quality");
        var stores=new List<Store>{S("bag",M(100,5),M(101,1)),S("A",M(100,2)),S("B",M(100,1),M(101,2))};
        var result=QuickStorage.Build(stores,new(),id=>id.ToString(),
            Schedule.Copy(stores.ToDictionary(s=>s.Key,s=>s.Slots)),[],[],null,null,new(2));
        test(result.Inbound is {Count:2} && result.Inbound.All(x=>x.To.Key=="B"),
            "Journal free-space request prefers one matching warehouse covering both items");
    }
}
