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
        var roundTrip=review with{};
        test(!roundTrip.Valid(123,178,GearNavigation.Auto,review.Started+1100,true) && !Valid(roundTrip,3000),
            "Dresser area change invalidates old consent even on a quick return to the same room");
        var loading=review with{};
        test(loading.ObserveSession(123,179,true) && !loading.ObserveSession(123,179,false) && !Valid(loading,3000),
            "Dresser area transition with unchanged territory id permanently invalidates consent");

        DresserSlot[] unsafeSlots=[a with{Stain0=1},a with{Stain1=9},a with{OutfitId=9123},a with{Referenced=true},
            a with{Hq=true},a with{Hq=null},a with{Referenced=null},a with{Stain0=null},a with{Stain1=null}];
        bool Invalid(DresserReview r)=>!Valid(r) && Refused(()=>new DresserTransfer(r));
        test(unsafeSlots.All(s=>DresserReview.Block(s,1,0,false,false,false)!="" && Invalid(review with{Slots=[s]})) &&
            Invalid(review with{Slots=[]}) && Invalid(review with{Free=0}) &&
            Invalid(review with{Slots=[a,b with{Id=a.Id}]}) && Invalid(review with{Slots=[a,b with{Slot=a.Slot}]}),
            "Dresser rejects unsafe dyes, outfits, plates, quality, unknown metadata, duplicate IDs or slots and insufficient room");
        var one=review with{Free=1};
        test(Valid(one) && one.EstimatedWaves==2 && review.EstimatedWaves==1,
            "Dresser can approve more items than free slots and estimates the number of cabinet visits");
        test(DresserReview.Block(a,1,0,false,false,false)=="" && DresserReview.Block(a,2,0,false,false,false)!="" &&
            DresserReview.Block(a,1,1,false,false,false)!="" && DresserReview.Block(a,1,0,true,false,false)!="" &&
            DresserReview.Block(a,1,0,false,true,false)!="" && DresserReview.Block(a,1,0,false,false,true)!="",
            "Dresser blocks duplicate, carried, stored, gearset and protected items");
        var settings=new Options{StockBands={{a.Id,new(1,1)}}};
        var supplies=new SupplyTree();
        HashSet<uint> temporary=[];
        bool Allowed()=>DresserReview.Block(a,1,0,false,false,settings.GearReserved(a.Id,supplies,temporary))=="";
        test(!Allowed(),"Stock band on a dresser-only item prevents transfer before withdrawal");
        settings.NoBag.Add(a.Id);
        test(Allowed(),"Dresser ignores suspended stock bands");
        settings.NoBag.Clear();settings.StockBands[a.Id]=new(2,1);
        test(Allowed(),"Dresser ignores invalid stock bands");
        temporary.Add(a.Id);
        test(!Allowed(),"Dresser rechecks temporary protection");
        temporary.Clear();supplies.Required[a.Id]=1;
        test(!Allowed(),"Dresser protects equipment reserved as an ingredient");
        supplies.Required.Clear();
        var kit=new SupplyKit{Items={{a.Id,new(1)}}};
        var trip=new KitProfile{Lists=[kit.Id]};
        settings.Kits.Add(kit);settings.Profiles.Add(trip);settings.ActiveProfile=trip.Id;
        test(!Allowed(),"Dresser respects active trip despite unchecked manual list");
        settings.ActiveProfile=Guid.Empty;
        test(Allowed(),"Dresser allows an item after the last reservation expires");
    }

    // Simulate a bag in which only a few slots are available. A confirmed
    // deposit frees its exact cell. Skips and deferred repairs keep that cell.
    private sealed class Scenario
    {
        internal readonly DresserSlot[] Slots;
        internal readonly GearOrder[] Orders;
        internal readonly DresserReview Review;
        internal readonly DresserTransfer Batch;
        internal readonly HashSet<uint> Deposited=[];
        internal readonly Dictionary<uint,int> Carried=[];
        internal readonly Dictionary<uint,GearPiece> Bag=[];
        internal int Free=>Review.Free-Bag.Count;
        internal DresserSlot[] Live=>Slots[Batch.Index..];

        internal Scenario(int total,int capacity)
        {
            Slots=Enumerable.Range(0,total).Select(i=>new DresserSlot(40+i,(uint)(100+i),0,0,0,false,false)).ToArray();
            Orders=Slots.Select(Order).ToArray();
            Review=new(123,179,5000,GearNavigation.Auto,Slots,capacity,true);
            Batch=new(Review);
        }

        internal void Restore(bool worn=false)
        {
            int index=Batch.Index;
            var item=Slots[index];
            if(Batch.Current!=item || !Batch.CanRequest(Live,Carried,Free))
                throw new Exception($"Dresser blocked expected restore {index} in wave {Batch.Wave}");
            Batch.BeginRequest(item);
            int slot=Enumerable.Range(0,Review.Free).First(i=>Bag.Values.All(p=>p.Slot!=i));
            var piece=new GearPiece(item.Id,0,slot,false,0,(ushort)(worn?29999:30000),0);
            Bag.Add(item.Id,piece);Carried.Add(item.Id,1);
            Batch.Accept(Slots[(index+1)..],1,piece);
        }

        internal CabinetRun Bind()
        {
            Batch.CheckRestored(Live,Carried);
            return Batch.BindStorage(Orders,id=>Bag[id]);
        }

        internal void Store(CabinetRun queue)
        {
            var order=queue.Current;
            uint id=order.Item.Id;
            if(!queue.Allows(order,GearAction.Store,0,[Bag[id]],77) || !Deposited.Add(id))
                throw new Exception($"Dresser unauthorized or repeated deposit of {id}");
            Bag.Remove(id);Carried.Remove(id);
            queue.Advance(false);
        }
    }

    private static void Waves(Action<bool,string> test)
    {
        var partial=new Scenario(6,5);
        for(int i=0;i<5;i++)partial.Restore();
        var last=partial.Slots[5];
        bool Reject(DresserSlot[] live)=>Refused(()=>partial.Batch.CheckRestored(live,partial.Carried));
        test(Reject([last with{Slot=74}]) && Reject([last with{Stain1=2}]) && Reject([]) &&
             Reject([last,last with{Slot=75}]) && !Reject([last]),
             "Dresser rechecks the remaining selection before leaving to deposit a full wave");
        var s=new Scenario(12,5);
        var batch=s.Batch;
        test(s.Review.EstimatedWaves==3 && batch.Count==12 && batch.Index==0 && batch.Wave==1 &&
            batch.WaveStart==0 && batch.WaveEnd==5 && !batch.WaveFull && !batch.Complete,
            "Dresser starts a twelve-item transfer with five available cells");
        foreach(int start in new[]{0,5,10})
        {
            int end=Math.Min(start+5,12);
            test(batch.Wave==start/5+1 && batch.Index==start && batch.WaveStart==start && batch.WaveEnd==end,
                $"Dresser wave {batch.Wave} uses the next {end-start} approved slots");
            for(int i=start;i<end;i++)s.Restore();
            test(batch.WaveFull && batch.Complete==(end==12) && batch.Index==end &&
                s.Bag[s.Slots[start].Id].Slot==0 && !batch.CanRequest(s.Live,s.Carried,s.Free) &&
                (batch.Complete || Refused(()=>batch.BeginRequest(s.Slots[end]))),
                $"Dresser wave {batch.Wave} reuses freed cells but cannot overrun the wave");
            var queue=s.Bind();
            test(queue.Plan.Lines.SequenceEqual(s.Orders[start..end]) && Refused(()=>batch.FitWave(1)) &&
                Refused(()=>batch.BindStorage(s.Orders,id=>s.Bag[id])),
                $"Dresser binds only wave {batch.Wave} and refuses a second handoff");
            for(int i=start;i<end;i++)s.Store(queue);
            if(end==12)
            {
                test(Refused(()=>batch.AdvanceWave(queue,s.Deposited,s.Carried,s.Free)) &&
                    batch.Complete && batch.Index==12 && s.Deposited.Count==12 && s.Bag.Count==0,
                    "Dresser completes 5+5+2 without another wave or repeated deposit");
                break;
            }
            if(start!=0)
            {
                var lostHistory=new HashSet<uint>(s.Deposited);
                lostHistory.Remove(s.Slots[0].Id);
                lostHistory.Add(s.Slots[end].Id);
                test(Refused(()=>batch.AdvanceWave(queue,lostHistory,s.Carried,s.Free)),
                    "Dresser cannot substitute a future item for an earlier deposit even when totals match");
            }
            batch.AdvanceWave(queue,s.Deposited,s.Carried,s.Free);
            test(Refused(()=>batch.AdvanceWave(queue,s.Deposited,s.Carried,s.Free)) &&
                !batch.CanRequest([s.Slots[0],..s.Live],s.Carried,s.Free) &&
                !batch.CanRequest(s.Live,new Dictionary<uint,int>{{s.Slots[0].Id,1}},s.Free),
                "Dresser rejects stale cabinet completion and reappearance of a deposited piece");
        }
    }

    private static void OneCell(Action<bool,string> test)
    {
        var s=new Scenario(4,1);
        var batch=s.Batch;
        for(int i=0;i<s.Slots.Length;i++)
        {
            batch.FitWave(s.Free);
            if(batch.Wave!=i+1 || batch.WaveStart!=i || batch.WaveEnd!=i+1)
                throw new Exception("Unexpected one-cell wave");
            s.Restore();
            batch.FitWave(s.Free);
            batch.CheckReceipts(id=>s.Bag[id]);
            var queue=s.Bind();
            if(!ReferenceEquals(queue.Current,s.Orders[i]) || queue.Plan.Lines.Length!=1)
                throw new Exception("Unexpected one-cell handoff");
            s.Store(queue);
            if(!batch.Complete)batch.AdvanceWave(queue,s.Deposited,s.Carried,s.Free);
        }
        test(s.Review.EstimatedWaves==4 && batch.Wave==4 && batch.Complete && s.Free==1 &&
            s.Deposited.SetEquals(s.Slots.Select(slot=>slot.Id)) && batch.Received.All(p=>p.Slot==0) &&
            Refused(()=>batch.BeginRequest(s.Slots[0])),
            "Dresser makes four single-slot trips under one approval without replaying a receipt");

        var growth=new Scenario(6,5);
        growth.Batch.FitWave(1);
        growth.Restore();
        var first=growth.Bind();
        growth.Store(first);
        growth.Batch.AdvanceWave(first,growth.Deposited,growth.Carried,growth.Free);
        test(growth.Batch.WaveStart==1 && growth.Batch.WaveEnd==6 &&
            !growth.Batch.CanRequest([growth.Slots[1] with{Stain1=2},..growth.Slots[2..]],growth.Carried,5) &&
            !growth.Batch.CanRequest([growth.Slots[1] with{Referenced=true},..growth.Slots[2..]],growth.Carried,5),
            "Dresser resizes after a trip but rejects changed dye or plate references on return");
    }

    private static void CapacityChanges(Action<bool,string> test)
    {
        var s=new Scenario(6,3);
        var batch=s.Batch;
        test(Refused(()=>batch.FitWave(0)),"Dresser needs at least one free slot at the start of a wave");
        batch.FitWave(1);
        test(batch.WaveEnd==1,"Dresser reduces capacity before the first request");
        batch.FitWave(3);
        test(batch.WaveEnd==3,"Dresser recalculates capacity before any receipt");
        s.Restore(worn:true);s.Restore();s.Restore();
        var queue=s.Bind();
        queue.Advance(false,deferred:1);
        queue.Advance(true);
        test(Refused(()=>batch.AdvanceWave(queue,s.Deposited,s.Carried,1)) && batch.Wave==1,
            "Dresser cannot advance an unfinished cabinet queue");
        s.Store(queue);
        uint worn=s.Slots[0].Id,skipped=s.Slots[1].Id,stored=s.Slots[2].Id;
        test(queue.Deferred==1 && queue.Skipped==1 && queue.Stored==1 && s.Free==1 &&
            Refused(()=>batch.AdvanceWave(queue,s.Deposited,new Dictionary<uint,int>{{worn,1}},1)) &&
            Refused(()=>batch.AdvanceWave(queue,s.Deposited,new Dictionary<uint,int>{{skipped,1}},1)) &&
            Refused(()=>batch.AdvanceWave(queue,s.Deposited,new Dictionary<uint,int>(s.Carried){{stored,1}},1)) &&
            Refused(()=>batch.AdvanceWave(queue,new HashSet<uint>(),s.Carried,1)) && batch.Wave==1,
            "Dresser checks retained, deferred and actually deposited IDs against live inventory before advancing");
        batch.AdvanceWave(queue,s.Deposited,s.Carried,s.Free);
        test(batch.Wave==2 && batch.WaveStart==3 && batch.WaveEnd==4 && batch.Index==3 &&
            !batch.CanRequest(s.Live,new Dictionary<uint,int>{{skipped,1}},1),
            "Dresser shrinks the next wave when a skipped piece and worn gear still occupy two cells");
        s.Restore(worn:true);
        var next=s.Bind();
        next.Advance(false,deferred:1);
        test(s.Free==0 && Refused(()=>batch.AdvanceWave(next,s.Deposited,s.Carried,0)) &&
            batch.Wave==2 && batch.Index==4 && !batch.Complete && !batch.CanRequest(s.Live,s.Carried,0),
            "Dresser stops with two unrequested items when all available cells hold retained gear");

        var partial=new Scenario(4,3);
        partial.Restore();
        partial.Batch.FitWave(1);
        partial.Batch.FitWave(3);
        test(partial.Batch.WaveEnd==2 && !partial.Batch.WaveFull,
            "Dresser shrinks an active wave without expanding it again mid-transfer");
        partial.Batch.FitWave(0);
        test(partial.Batch.WaveFull && partial.Bind().Plan.Lines.SequenceEqual(partial.Orders[..1]),
            "Dresser can hand over an already received piece after losing all remaining space");
    }

    internal static void Run(Action<bool,string> test)
    {
        Waves(test);
        OneCell(test);
        CapacityChanges(test);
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
        test(batch.Pending && !batch.CanRequest([b,a],carried,2) && Refused(()=>batch.FitWave(1)) &&
            Refused(()=>batch.BeginRequest(a)) &&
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
