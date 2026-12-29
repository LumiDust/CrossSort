using CrossSort;

internal static class DresserTransferTests
{
    private static bool Refused(Action action)
    {
        try{action();return false;}
        catch(InvalidOperationException){return true;}
    }

    private static GearOrder Order(DresserSlot slot)
    {
        var use=new GearUse(slot.Id,"装备"+slot.Id,"所有职业",new CabinetEntry(slot.Id+10,"节庆"),[]);
        var advice=new GearAdvice(slot.Id,false,false,1,"",[use]);
        return new(advice,use,null,[use],null,new Cell("dresser",slot.Slot),new(slot.Id,false,1,1,2),null);
    }

    private static void Approval(DresserReview review,Action<bool,string> test)
    {
        var a=review.Slots[0];var b=review.Slots[1];
        bool Valid(DresserReview r,long age=1000)=>r.Valid(123,179,GearNavigation.Auto,review.Started+age,true);
        test(!Valid(review,999) && Valid(review) && Valid(review,89999) && !Valid(review,90000) &&
            !review.Valid(123,179,GearNavigation.Auto,review.Started+1000,false) &&
            !Valid(review with{Owner=124}) && !Valid(review with{Zone=177}) && !Valid(review with{Path=GearNavigation.Manual}),
            "Dresser approval expires and binds character, zone, navigation and explicit consent");

        DresserSlot[] unsafeSlots=[a with{Stain0=1},a with{Stain1=9},a with{OutfitId=9123},a with{Referenced=true},
            a with{Hq=true},a with{Hq=null},a with{Referenced=null},a with{Stain0=null},a with{Stain1=null}];
        bool Invalid(DresserReview r)=>!Valid(r) && Refused(()=>new DresserTransfer(r));
        test(unsafeSlots.All(s=>DresserReview.Block(s,1,0,false,false,false)!="" && Invalid(review with{Slots=[s]})) &&
            Invalid(review with{Slots=[]}) && Invalid(review with{Free=1}) &&
            Invalid(review with{Slots=[a,b with{Id=a.Id}]}) && Invalid(review with{Slots=[a,b with{Slot=a.Slot}]}),
            "Dresser rejects unsafe dyes, outfits, plates, quality, unknown metadata, duplicate IDs or slots and insufficient room");
        test(DresserReview.Block(a,1,0,false,false,false)=="" && DresserReview.Block(a,2,0,false,false,false)!="" &&
            DresserReview.Block(a,1,1,false,false,false)!="" && DresserReview.Block(a,1,0,true,false,false)!="" &&
            DresserReview.Block(a,1,0,false,true,false)!="" && DresserReview.Block(a,1,0,false,false,true)!="",
            "Dresser blocks duplicate, carried, stored, gearset and protected items");
    }

    internal static void Run(Action<bool,string> test)
    {
        // The user chose the last slot first. The live list is in physical order.
        var a=new DresserSlot(799,101,0,0,0,false,false);
        var b=new DresserSlot(0,202,0,0,0,false,false);
        var review=new DresserReview(123,179,5000,GearNavigation.Auto,[a,b],2,true);
        Approval(review,test);
        var batch=new DresserTransfer(review);
        review.Slots[0]=b;
        Dictionary<uint,int> carried=[];
        var first=new GearPiece(a.Id,0,8,false,77,30000,12);
        var second=new GearPiece(b.Id,1,8,false,88,30000,19);
        var x=Order(a);var y=Order(b);
        GearPiece Read(uint id)=>id==a.Id?first:second;
        test(batch.Current==a && batch.CanRequest([b,a],carried,2) && !batch.CanRequest([b,a],carried,1) &&
            !batch.CanRequest([a],carried,2) && !batch.CanRequest([a,b with{Stain1=4}],carried,2) &&
            !batch.CanRequest([b,a,a with{Slot=53}],carried,2) && !batch.CanRequest([b,a with{Slot=53}],carried,2) &&
            Refused(()=>batch.BeginRequest(b)) && batch.Check([b],1)==RestoreResult.Mismatch,
            "Dresser freezes selected order independently of display order, checks every slot and refuses unsolicited results");
        batch.BeginRequest(a);
        test(batch.Pending && !batch.CanRequest([b,a],carried,2) && Refused(()=>batch.BeginRequest(a)) &&
            Refused(()=>batch.BeginRequest(b)) && batch.Check([a,b],0)==RestoreResult.Waiting &&
            batch.Check([b],0)==RestoreResult.Waiting && batch.Check([a,b],1)==RestoreResult.Waiting &&
            Refused(()=>batch.Accept([b],0,first)) && Refused(()=>batch.Accept([a,b],1,first)) && batch.Index==0,
            "Dresser waits for both removal and receipt without retries or parallel requests");
        test(batch.Check([b,a with{Slot=3}],1)==RestoreResult.Mismatch &&
            batch.Check([b,a with{Id=303}],1)==RestoreResult.Mismatch && batch.Check([b],2)==RestoreResult.Mismatch &&
            Refused(()=>batch.Accept([b],1,second)) && Refused(()=>batch.Accept([b],1,first with{Hq=true})) &&
            Refused(()=>batch.Accept([b],1,first with{Slot=-1})) && batch.Check([b],1)==RestoreResult.Received,
            "Dresser detects replaced or moved slots, duplicate arrivals, wrong items, HQ and missing destination");
        batch.Accept([b],1,first);
        test(!batch.Pending && !batch.Complete && batch.Current==b && !batch.CanRequest([b],carried,1) &&
            Refused(()=>batch.BindStorage([x,y],Read)) && Refused(()=>batch.BeginRequest(a)),
            "Dresser prevents partial handoff and refuses to proceed if an earlier receipt is missing");
        test(Refused(()=>batch.CheckRestored([b],carried)) &&
            Refused(()=>batch.CheckReceipts(_=>first with{Slot=4})),
            "Dresser rechecks previous receipts before taking another item or closing early");
        carried[a.Id]=1;
        test(!batch.CanRequest([a,b],carried,1) && !batch.CanRequest([b,a with{Id=303}],carried,1) &&
            !batch.CanRequest([b],new Dictionary<uint,int>{{a.Id,1},{b.Id,1}},1) && batch.CanRequest([b],carried,1),
            "Dresser detects slot reuse, returned items and pre-existing copies before the next request");
        batch.BeginRequest(b);
        test(Refused(()=>batch.Accept([],1,second with{Container=first.Container})) && batch.Pending,
            "Dresser cannot assign two receipts to the same physical inventory cell");
        batch.Accept([],1,second);
        test(batch.Complete && !batch.Pending && batch.Received.SequenceEqual([first,second]) &&
            Refused(()=>batch.BeginRequest(b)) && Refused(()=>batch.Accept([],1,second)),
            "Dresser completes exactly once, accepting equal offsets on distinct inventory pages");

        test(Refused(()=>batch.CheckRestored([],carried)),"Dresser refuses to close with missing final receipt");
        carried[b.Id]=1;
        batch.CheckRestored([],carried);
        test(Refused(()=>batch.CheckRestored([b with{Id=777}],carried)) &&
            Refused(()=>batch.CheckRestored([a with{Slot=562}],carried)),
            "Dresser refuses reused slots or reappearing items after final receipt");
        GearPiece[] changed=[first with{Container=2},first with{Slot=9},first with{Crafter=78},
            first with{Condition=29999},first with{Bond=13},first with{Hq=true}];
        test(changed.All(p=>Refused(()=>batch.BindStorage([x,y],id=>id==a.Id?p:Read(id)))) &&
            Refused(()=>batch.BindStorage([x],Read)) && Refused(()=>batch.BindStorage([y,x],Read)),
            "Dresser handoff binds every received slot, quality, maker, durability and spiritbond in order");
        GearOrder[] altered=[x with{From=new("bag",a.Slot)},x with{From=new("dresser",3)},
            x with{Item=x.Item with{Locked=true}},x with{Source=x.Source with{Box=true}},
            x with{Outputs=[x.Target,y.Target]},x with{Target=y.Target,Outputs=[y.Target]},
            x with{Pickup=new([],[],[],0)},x with{Leve=new(1,"理符","刻木匠",10,"委托人",1,1,1)}];
        test(altered.All(o=>Refused(()=>batch.BindStorage([o,y],Read))),
            "Dresser refuses substituted origins, locks, boxes, extra outputs, pickup routes and leve orders");

        var queue=batch.BindStorage([x,y],Read);
        bool Store(GearOrder o,GearPiece p,uint window=77)=>queue.Allows(o,GearAction.Store,0,[p],window);
        test(queue.Bind(first) && queue.Bind(second) && !queue.Bind(first with{Id=303}) &&
            changed.All(p=>!queue.Bind(p) && !Store(x,p)) && !Store(y,second) && !Store(x,first,0) &&
            !queue.Allows(x,GearAction.Open,0,[first],77) && !queue.Allows(x,GearAction.HandIn,0,[first],77) &&
            Store(x,first) && !Store(x,first,78),
            "Dresser cabinet queue permits only the current unmodified item and verified deposit window");
        test(queue.Advance(false) && queue.Stored==1 && !queue.Bind(first) && !Store(x,first) &&
            !Store(y,first) && !Store(y,second with{Slot=9}) && Store(y,second) &&
            !queue.Advance(false) && queue.Stored==2 && !queue.Bind(second) && !Store(y,second),
            "Dresser cabinet queue cannot replay completed deposits or substitute an earlier item");
    }
}
