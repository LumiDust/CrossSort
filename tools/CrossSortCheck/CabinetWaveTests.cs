using CrossSort;

internal static class CabinetWaveTests
{
    private static GearOrder Box(int n,int total=6,int storable=6,bool byJob=false)
    {
        uint id=(uint)(100+n);
        var uses=Enumerable.Range(0,storable).Select(i=>{
            uint output=id*100+(uint)i;
            return new GearUse(output,"部件"+i,"骑士",new CabinetEntry(output,"套装"),[]);
        }).ToArray();
        var source=new GearAdvice(id,true,byJob,total,"箱子",uses);
        return new(source,uses[0],null,uses,null,new Cell("bag",n),new CrossSort.Stack(id,false,1,1,1),null);
    }

    private static GearPiece Source(GearOrder o)=>new(o.Item.Id,0,o.From.Slot,false,0,0,0);
    private static GearPiece[] Live(GearOrder o)=>o.Outputs.Select((x,i)=>
        new GearPiece(x.Id,1,o.From.Slot*6+i,false,0,30000,0)).ToArray();

    private static void ReloadCabinet(Action<bool,string> test)
    {
        var root=Directory.CreateTempSubdirectory("CrossSortCabinet-");
        try
        {
            var cache=new CabinetCache(root.FullName,123);
            byte[] state=[1,0];
            bool Read(long now)=>cache.Observe([10,20],[10],now,true,state);
            test(!Read(100) && Read(200) && cache.ReadThisLogin && cache.CanReuse(state,true) &&
                !cache.CanReuse([2,0],true),"cabinet unchanged stable bitmap skips idle scans only");
            cache.InvalidateRead();
            test(!cache.CanReuse(state,true) && !cache.CanReuse(state,false) && !cache.ReadThisLogin &&
                cache.Contains(10)==true && !Read(300) && !cache.ReadThisLogin && !cache.CanReuse(state,true),
                "cabinet same bitmap after temporary unload starts a fresh observation without an inventory event");
            test(!Read(369) && !cache.ReadThisLogin && Read(400) && cache.ReadThisLogin && cache.CanReuse(state,true),
                "cabinet recovered bitmap requires two stable reads before becoming reusable");
            cache.InvalidateRead();
            bool first=Read(500);
            cache.InvalidateRead();
            test(!first && !Read(600) && !cache.ReadThisLogin && Read(700),
                "cabinet interruption between samples discards the first sample");
        }
        finally{root.Delete(true);}
    }

    private static void JobSwitches(Action<bool,string> test)
    {
        var knight=new GearUse(11,"骑士手套","骑士",new CabinetEntry(1,"套装"),[]);
        var warrior=new GearUse(12,"战士手套","战士",new CabinetEntry(2,"套装"),[]);
        var box=new GearAdvice(10,true,true,2,"职业箱",[knight,warrior]);
        var item=new CrossSort.Stack(box.Id,false,1,1,1,Unique:true);
        List<Store> scope=[new("bag","背包",[item,null,null],default),new("A","雇员",[item],default)];
        GearOrder[] Assign(params uint[] targets)=>CabinetCopies.Assign(box,[..targets],scope,new Dictionary<(uint,uint),Cell>());
        var pair=Assign(warrior.Id,knight.Id);
        var plan=CabinetBatch.Plan([pair[0]],scope,[],"骑士");
        List<uint> checkedJobs=[];
        string OnlyWarrior(GearUse u)
        {
            checkedJobs.Add(u.Id);
            return u==warrior?"":"无套装";
        }
        bool blocked=false;
        try{plan.CheckSwitches(pair[1..],"骑士",OnlyWarrior);}
        catch(InvalidOperationException ex){blocked=ex.Message.Contains("战士切换到骑士") && ex.Message.Contains("无套装");}
        test(blocked && checkedJobs.SequenceEqual([warrior.Id,knight.Id]),
            "cabinet copies reject missing return gearset before consuming first box");
        checkedJobs.Clear();
        var localFirst=Assign(knight.Id,warrior.Id);
        var reordered=CabinetBatch.Plan([localFirst[0]],scope,[],"骑士");
        reordered.CheckSwitches(localFirst[1..],"骑士",OnlyWarrior);
        test(checkedJobs.SequenceEqual([warrior.Id]),"cabinet current job first needs no saved set");
        checkedJobs.Clear();
        reordered.CheckSwitches(localFirst[1..],"战士",u=>{checkedJobs.Add(u.Id);return "";});
        test(checkedJobs.SequenceEqual([knight.Id,warrior.Id]),
            "cabinet confirmation checks switches from the actual current job, not the preview job");
        checkedJobs.Clear();
        reordered.CheckSwitches([],"骑士",OnlyWarrior);
        test(checkedJobs.Count==0,"cabinet plans without a job change need no saved gearset");
    }

    internal static void Run(Action<bool,string> test)
    {
        ReloadCabinet(test);
        JobSwitches(test);
        var a=Box(1);var b=Box(2);var c=Box(3);
        var plan=new CabinetBatch([a,b,c],[],null);
        test(plan.EstimateWaves(10).SequenceEqual([1,1,2]) &&
             plan.EstimateWaves(15).SequenceEqual([1,1,1]) &&
             plan.EstimateWaves(9).SequenceEqual([1,2,2]),
             "cabinet waves exact fit, one slot short and space reclaimed by deposits");
        test(CabinetBatch.Required(Box(4,6,1))==5 && CabinetBatch.Required(Box(5,16,1,true))==1,
            "cabinet waves budget non-storable outputs and job-specific boxes");
        var direct=Box(4,1,1);
        direct=direct with {Source=direct.Source with{Box=false}};
        var mixed=new CabinetBatch([direct,a,b,c],[],null);
        var warm=mixed.WithCache(10,_=>true);
        test(warm.CachedBoxes==2 && warm.Lines.SequenceEqual([a,b,direct,c]) &&
            warm.EstimateWaves(10).SequenceEqual([1,1,0,2]) && mixed.Lines[0]==direct,
            "cabinet waves mixed loose gear shares the first cached deposit");
        test(mixed.WithCache(4,_=>true)==mixed && mixed.WithCache(10,_=>false)==mixed &&
            mixed.WithCache(15,o=>o!=b).CachedBoxes==1 &&
            plan.WithCache(15,o=>o!=b).EstimateWaves(15).SequenceEqual([1,2,2]),
            "cabinet waves insufficient room and unknown cache stop fast opening");
        var remote=a with{From=new Cell("bird",1)};
        test(new CabinetBatch([remote,b],[],null).WithCache(10,_=>true).CachedBoxes==1,
            "cabinet waves reserve pickup space before opening on cache");
        var cached=new CabinetRun(warm);
        test(!cached.TryCachedStart(_=>true) && cached.Wave==0,
            "cabinet waves no cached opening before source binding");
        foreach(var row in warm.Lines)cached.Bind(Source(row));
        test(!cached.TryCachedStart(_=>false) && cached.Wave==0 &&
            cached.TryCachedStart(_=>true) && cached.CachedWave && cached.Wave==1 &&
            cached.Allows(a,GearAction.Open,0,[Source(a)],0) &&
            !cached.Allows(a,GearAction.Store,0,Live(a),90),
            "cabinet waves cached first opening without preflight never authorizes deposit");
        cached.Received(a,Live(a));cached.Received(b,Live(b));
        test(!cached.TryCachedStart(_=>true) && cached.NextBox(140)==null,
            "cabinet waves no cache reuse or crossing a confirmed prefix");
        cached.BeginDeposit();
        test(!cached.Allows(a,GearAction.Store,0,Live(a),0) &&
            cached.Allows(a,GearAction.Store,0,Live(a),33) &&
            cached.Allows(a,GearAction.Store,1,Live(a)[1..],33) &&
            cached.Advance(false,1,1) && cached.Advance(false) && cached.Duplicates==1 &&
            cached.Stored==10 && cached.Deferred==1 && !cached.CachedWave &&
            cached.Current==direct && !cached.TryCachedStart(_=>true),
            "cabinet waves duplicate and worn drops remain in inventory and are not counted");
        var walking=new CabinetRun(new CabinetBatch([a,Box(5,16,1,true)],[],null){InitialJob="骑士"}.WithCache(10,_=>true));
        foreach(var o in walking.Plan.Lines)walking.Bind(Source(o));
        test(walking.WalkingCandidate(10,"骑士")==null && walking.TryCachedStart(_=>true) &&
             walking.WalkingCandidate(4,"骑士")==null && walking.WalkingCandidate(5,"战士")==a,
             "cabinet walking requires approved early wave and sufficient space");
        walking.Received(a,Live(a));
        test(walking.WalkingCandidate(5,"战士")==null && walking.WalkingCandidate(5,"骑士")==walking.Plan.Lines[1],
             "cabinet walking never changes jobs on the move");
        var leve=new CofferUse();
        test(!leve.Ready(100,false) && !leve.Ready(1200,false) && leve.Attempts==0 && leve.Ready(1400,true),
            "coffer guard without cabinet close still waits for idle before first leve use");
        leve.Sent(1400,100);
        test(leve.Attempts==1 && !leve.RetryPending && !leve.Retry(9200,100,true,false,true),
            "coffer guard no replay after an unconfirmed first use");
        var use=new CofferUse();
        use.Closing(100);
        test(!use.Ready(500,true) && !use.Ready(1600,true) && !use.Ready(2000,false) &&
             !use.Ready(2200,true) && use.Ready(3300,true),
             "coffer guard waits past 400ms cabinet close and restarts quiet time on busy");
        use.Sent(3300,100);
        test(!use.Rejected(3500,"背包已满。") && !use.Retry(6000,100,true,false,true),
             "coffer guard no retry for silence or unrelated error");
        test(use.Rejected(3700,"现在无法操作。") && !use.Rejected(3750,"现在无法操作。") &&
             !use.Retry(3900,100,true,false,true) && !use.Retry(5800,100,true,false,false) &&
             !use.Retry(5900,100,true,false,true) && use.Retry(7000,100,true,false,true),
             "coffer guard explicit refusal waits for action and stable inventory before retry");
        use.Sent(7000,100);
        test(use.Rejected(7100,"当前无法进行该操作。") && !use.Retry(8000,100,true,false,true) &&
             !use.Retry(10000,100,true,false,true) && use.Retry(11200,100,true,false,true),
             "coffer guard longer backoff for second refusal");
        use.Sent(11200,100);
        test(use.Rejected(11300,"现在无法操作") && !use.Retry(12000,100,true,false,true) &&
             !use.Retry(18000,100,true,false,true),"coffer guard bounded to two retries");
        foreach(var sample in new[]{(false,false,100),(true,true,100),(true,false,4000)})
        {
            var uncertain=new CofferUse();
            uncertain.Sent(3300,100);
            test(!uncertain.Rejected(5400,"现在无法操作") && uncertain.Rejected(3500,"现在无法操作") &&
                 !uncertain.Retry(4100,sample.Item3,sample.Item1,sample.Item2,true) &&
                 !uncertain.Retry(7500,100,true,false,true),
                 "coffer guard never replay after source disappearance, partial rewards or inventory changes");
        }
        var jobBox=Box(6,17,1,true);
        var sameJob=Box(7,17,1,true);
        var mixedJobs=new CabinetBatch([Box(8,5,5),jobBox,sameJob],[],null){InitialJob="武士"};
        var beforeSwap=new CabinetRun(mixedJobs);
        foreach(var row in mixedJobs.Lines)beforeSwap.Bind(Source(row));
        beforeSwap.CheckWindow(_=>true);
        beforeSwap.Received(mixedJobs.Lines[0],Live(mixedJobs.Lines[0]));
        test(beforeSwap.PendingPieces==5 && beforeSwap.ContinueBox(16,"武士")==null &&
             beforeSwap.ContinueBox(16,"骑士")==jobBox && mixedJobs.EstimateWaves(20).SequenceEqual([1,2,2]) &&
             mixedJobs.WithCache(20,_=>true).CachedBoxes==1,
             "cabinet change job after five verified drops forces deposit despite 16 free slots");
        beforeSwap.BeginDeposit();
        test(beforeSwap.Advance(false) && beforeSwap.Stored==5 && beforeSwap.PendingCount==0 &&
             beforeSwap.Current==jobBox && beforeSwap.NextBox(16)==null,
             "cabinet change job leaves no undeposited items even if equip fails");
        beforeSwap.CheckWindow(_=>true);
        beforeSwap.Received(jobBox,Live(jobBox));
        test(beforeSwap.ContinueBox(16,"骑士")==sameJob && beforeSwap.ContinueBox(0,"骑士")==null,
             "cabinet change job still groups same-job coffers");
        var quiet=new CabinetReopen(100);
        test(!quiet.Settled(100,0,false,0,false) && !quiet.Settled(1750,1,false,0,false) &&
             !quiet.Settled(1800,0,false,0,false) && !quiet.Settled(2600,0,false,2450,false) &&
             quiet.Settled(3400,0,false,2450,false) && quiet.Attempts==0,
             "cabinet walking waits out lock and inventory changes without using cabinet retry");
        var run=new CabinetRun(plan);
        foreach(var o in plan.Lines)if(!run.Bind(Source(o)))throw new Exception("missing coffer");
        test(run.NextBox(140)==null && !run.Allows(a,GearAction.Open,0,[Source(a)],0),
            "cabinet waves no opening without cache or live check");
        run.CheckWindow(_=>true);
        test(run.NextBox(10)==a && run.Allows(a,GearAction.Open,0,[Source(a)],0) &&
            !run.Allows(b,GearAction.Open,0,[Source(b)],0),"cabinet waves ordered box authorization");
        run.Received(a,Live(a));
        test(run.PendingCount==1 && run.NextBox(4)==null && run.NextBox(5)==b &&
            run.Allows(b,GearAction.Open,0,[Source(b)],0) && !run.Allows(a,GearAction.Open,0,[Source(a)],0),
            "cabinet waves recheck actual free space after each coffer");
        run.Received(b,Live(b));
        test(run.PendingPieces==12 && run.NextBox(0)==null && run.Unchanged(Live) &&
            !run.Unchanged(o=>o==a?Live(o).Reverse().ToArray():Live(o)),
            "cabinet waves earlier coffer slots remain bound before reopening");
        run.BeginDeposit();
        test(run.NextBox(140)==null && !run.Allows(c,GearAction.Open,0,[Source(c)],0) &&
             !run.Allows(b,GearAction.Store,0,Live(b),91) && run.Allows(a,GearAction.Store,0,Live(a),91) &&
             run.Advance(false,1) && run.Depositing && run.Current==b &&
             !run.Allows(b,GearAction.Store,0,Live(b),92) && run.Allows(b,GearAction.Store,0,Live(b),91) &&
             run.Advance(false) && !run.Depositing && run.Stored==11 && run.Deferred==1,
             "cabinet waves one window for both boxes and worn pieces excluded");
        test(run.Current==c && run.NextBox(140)==null && run.PendingCount==0,
             "cabinet waves next wave requires fresh verification");
        run.CheckWindow(_=>true);
        run.Received(c,Live(c));run.BeginDeposit();
        test(run.Wave==2 && run.Allows(c,GearAction.Store,0,Live(c),92) && !run.Advance(false) && run.Stored==17,
            "cabinet waves finish remaining box without replay");
        var partial=new CabinetRun(plan);
        partial.CheckWindow(o=>o!=b && partial.Bind(Source(o)));
        partial.Received(a,Live(a));
        test(partial.NextBox(140)==null,"cabinet waves registered component cannot be opened in same wave");
        partial.BeginDeposit();partial.Advance(false);
        test(partial.Advance(true) && partial.Current==c && partial.Skipped==1,
            "cabinet waves skip already collected box only after deposits");
    }
}
