using CrossSort;
using Stack = CrossSort.Stack;
internal static class TransferTests
{
    // Virtual clock: inventory updates are immediately available. Excludes bell
    // navigation, native row loading, frame scheduling and network latency.
    internal static long ReplayTime(Schedule path,bool fast,int width=1)
    {
        path=path with{Visits=path.Visits.Select(v=>new Batch(v.Key,[..v.Moves])).ToList()};
        var job=new TransferRun(path,123,456){Fast=fast,Executing=true,Width=width};
        var observed=Schedule.Copy(path.Before);
        long now=0;
        while(!job.Done)
        {
            var moves=job.Current.Moves;
            var remote=job.Current.Key=="bag"?null:observed[job.Current.Key];
            while(job.Index<moves.Count)
            {
                var step=moves[job.Index];
                if(job.Pending!=null || !job.Match(observed["bag"],remote))
                    throw new Exception("overlap or unexpected state");
                if(step.Merging)
                    while(!job.MergeSettled(0,0,1,1,now))now+=job.PollMs;
                var sent=new List<Transfer>();
                if(!job.TryBatch(now,BatchTests.Resolve,(op,_)=>{sent.Add(op);return 0;}))
                {
                    job.Sent(step,now);
                    sent.Add(step);
                }
                if(sent.Count>width || sent.Count!=job.PendingCount)throw new Exception("incorrect batch width");
                for(int k=sent.Count-1;k>=0;k--)sent[k].Apply(observed);
                do
                {
                    now+=job.PollMs;
                    if(job.Expired(now))throw new Exception("confirmation timeout");
                } while(!job.Acknowledged(observed["bag"],remote,now));
                bool chain=job.CanChain || job.PendingCount>1;
                job.Confirm(now);
                if(!chain && job.Index<moves.Count)now+=job.PollMs;
            }
            job.Visit++;job.Index=0;
        }
        if(!job.Verify(path.Goal) || job.Completed!=path.Count)throw new Exception("timed replay drift");
        if(width>1 && path.Count>1000 && job.Batches==0)throw new Exception("no batches submitted");
        return now;
    }

    public static void Run(Action<bool,string> check)
    {
        static Stack Item(uint n,int qty=1,bool hq=false)=>new(n,hq,qty,999,1);
        static Store Store(string k,params Stack?[] slots)=>new(k,k,slots,DateTime.Now);
        static Schedule Sim(Store[] input,params Store[] output)
        {
            var plan=new Plan(output.ToDictionary(s=>s.Key,s=>s.Slots),[]);
            var path=TransferPlanner.Build(input.ToList(),plan);
            var seen=Schedule.Copy(path.Before);
            foreach(var v in path.Visits)
            foreach(var m in v.Moves)
            {
                if(m.Remote!=null && v.Key!=m.Remote) throw new Exception("wrong retainer");
                m.Apply(seen);
            }
            foreach(var s in output) if(!seen[s.Key].SequenceEqual(s.Slots))throw new Exception("wrong result");
            return path;
        }
        var landings=Sim([Store("bag",Item(3),Item(4)),Store("A",Item(1),Item(2),null,null)],
            Store("bag",null,null),Store("A",Item(3),Item(4),Item(2),Item(1)));
        check(landings.Count==4 && landings.RetainerVisits==1,
            "full cycle chooses empty landing slots that close two short swaps instead of a long permutation");
        var pairs=Sim([Store("bag",Item(1),Item(2),Item(2),Item(3))],
            Store("bag",Item(2),Item(3),Item(1),Item(2)));
        check(pairs.Count==2 && pairs.SavedSteps==1 && pairs.SavedVisits==0,
            "close reciprocal cycles before choosing between identical copies");
        var direct=Sim([Store("bag",null,null,Item(8)),Store("A",Item(7))],
            Store("bag",null,Item(7),Item(8)),Store("A",new Stack?[1]));
        check(direct.Count==1 && direct.SavedSteps==1 && direct.Visits.Single().Moves.Single().To==new Cell("bag",1),
            "withdraw to final bag slot even when earlier slots are empty");
        var copies=Sim([Store("bag",Item(1),Item(1),null),Store("A",null,null,null)],
            Store("bag",null,null,null),Store("A",Item(1),null,Item(1)));
        check(copies.Count==2 && copies.SavedSteps==1,"deposit matching copies into distinct final slots");
        var fixedSlot=Item(42) with {Locked=true};
        var safety=Sim([Store("bag",fixedSlot,null,Item(1,2,true),Item(1,2))],
            Store("bag",fixedSlot,Item(1,2),Item(1,2,true),null));
        check(safety.Count==1 && safety.Visits.Single().Moves.All(m=>m.From.Slot!=0 && m.To.Slot!=0 && !m.Merging),
            "optimized local move keeps locked positions and quality separate");
        var swap=Sim([Store("bag",null,null),Store("A",Item(1)),Store("B",Item(2))],
            Store("bag",null,null),Store("A",Item(2)),Store("B",Item(1)));
        check(swap.RetainerVisits==3 && swap.ReuseAfterCheck(true)==swap.Visits[0].Key,
            "two full retainers exchange in three visits and can reuse the last checked inventory");
        var chain=Sim([Store("bag",Item(3),null,null,null),Store("A",Item(1)),Store("B",Item(2)),Store("C",Item(4))],
            Store("bag",Item(4),null,null,null),Store("A",Item(3)),Store("B",Item(1)),Store("C",Item(2)));
        check(chain.RetainerVisits==3 && chain.Visits.All(v=>v.Moves.Any(m=>m.From.Key==v.Key) &&
            v.Moves.Any(m=>m.To.Key==v.Key)),"handle both directions in one opening per full retainer in a chain");
        check(swap.Visits.Count>=3,"full retainers use bag staging and revisit");
        var birdSwap=Sim([Store("bag",null,null),Store("bird",Item(1)),Store("A",Item(2))],
            Store("bag",null,null),Store("bird",Item(2)),Store("A",Item(1)));
        var withBird=Sim([Store("bag",null,null),Store("A",Item(1)),Store("bird",(Stack?)null)],
            Store("bag",null,null),Store("A",(Stack?)null),Store("bird",Item(1)));
        check(withBird.ReuseAfterCheck(false)=="A" && withBird.ReuseAfterCheck(true)==null,
            "check bird first if idle, defer it and keep normal verification if bell already engaged");
        check(birdSwap.Visits.Count>=3 && birdSwap.Visits.First().Key==birdSwap.Visits.Last().Key &&
            ReplayTime(birdSwap,true,3)>0,"full saddlebag and retainer exchange via bag with a revisit");
        var routing=new TransferRun(birdSwap with{Visits=[new("A",[]),new("B",[]),new("A",[]),
            new("bird",[]),new("C",[]),new("bag",[])]},1,2);
        check(routing.NextRetainers().SequenceEqual(["A","B","A"]),"bell preserves repeated visits and stops before saddlebag");
        routing.Visit=3;
        check(routing.NextRetainers().Count==0,"saddlebag does not enter the retainer queue");
        routing.Visit=4;
        check(routing.NextRetainers().SequenceEqual(["C"]),"reopens bell after saddlebag and excludes bag-only work");
        var close=new InventoryGate(WindowTarget.Retainers,1,2,0);
        check(close.Step(0,false,true,true,false,null)==WindowAction.CloseBird &&
            close.Step(250,false,true,true,false,null)==WindowAction.Wait &&
            close.Step(500,false,false,true,false,null)==WindowAction.Wait &&
            close.Step(750,false,false,false,true,null)==WindowAction.Wait &&
            close.Step(1000,false,false,false,false,null)==WindowAction.Ready,"close once, wait for hidden agent and bell cooldown");
        var gate=new InventoryGate(WindowTarget.ReadBird,1,2,0);
        var cache=new Stack?[70];var birdUpdate=new Stack?[70];birdUpdate[3]=Item(5);
        check(gate.Step(0,false,false,false,true,cache)==WindowAction.Wait &&
            gate.Step(250,false,false,false,false,cache)==WindowAction.OpenBird &&
            gate.Step(500,false,false,false,false,cache)==WindowAction.Wait &&
            gate.Step(750,false,true,true,false,new Stack?[69])==WindowAction.Wait &&
            gate.Step(1000,false,true,true,false,cache)==WindowAction.Wait &&
            gate.Step(1250,false,true,true,false,birdUpdate)==WindowAction.Wait &&
            gate.Step(1500,false,true,true,false,birdUpdate.ToArray())==WindowAction.Ready,"open once and require two equal visible full saddle reads");
        bool timedOut=false,windowOverlap=false;
        try{gate.Step(15000,false,false,false,false,null);}catch(InvalidOperationException){timedOut=true;}
        try{gate.Step(2000,true,false,false,false,null);}catch(InvalidOperationException){windowOverlap=true;}
        check(timedOut && windowOverlap,"never proceed into overlapping windows or after timeout");
        var birdJob=new TransferRun(birdSwap,1,2);
        var altered=Schedule.Copy(birdSwap.Before);
        altered["bird"][0]=Item(3);
        check(!birdJob.Verify(altered) && !birdJob.Match(altered["bag"],altered["bird"]),"changed bird slots block preflight and first visit");
        var stress=new Random(500);
        var keys=new[]{"bag","A","B","C","D","bird"};
        int[] capacity=[140,175,175,175,175,70];
        Store[] Sample(int[] used)
        {
            var all=Enumerable.Range(1,used.Sum()).OrderBy(_=>stress.Next()).Select(i=>(Stack?)Item((uint)i)).ToArray();
            int n=0;
            return keys.Select((key,i)=>{
                var slots=new Stack?[capacity[i]];
                Array.Copy(all,n,slots,0,used[i]);n+=used[i];
                return Store(key,slots);
            }).ToArray();
        }
        var large=Sim(Sample([49,163,173,175,175,68]),Sample([42,173,174,175,175,64]));
        Console.WriteLine($"With saddlebag: {large.PreviousRetainerVisits} -> {large.RetainerVisits} retainer visits, {Route(large)}");
        check(large.PreviousRetainerVisits==29 && large.RetainerVisits<=12 &&
            large.MinimumFree>=2 && large.Visits.Count(v=>v.Key=="bird")<=3,
            "reserve room for a full next retainer in a mixed saddlebag route");
        check(large.Visits.Any(b=>b.Key=="bird") && ReplayTime(large,true,5)>0 &&
            ReplayTime(large,false)>0,"four retainers plus 68/70 saddlebag: serial and fast replay");
        var mixed=Sim([Store("bag",Item(1,80),Item(1,40,true),null,null,null,null),Store("A",Item(1,32,true)),Store("C",Item(1,75))],
            Store("bag",Item(1,72,true),Item(1,27),null,null,null,null),Store("A",(Stack?)null),Store("C",Item(1,128)));
        check(mixed.Visits.SelectMany(x=>x.Moves).Any(x=>x.Split!=0),"separate NQ/HQ, split, merge and restock");
        var locked=Item(4) with {Locked=true};
        check(Sim([Store("bag",Item(2),locked,Item(1),null)],Store("bag",Item(1),locked,null,Item(2))).Count>0,"bag rearrangement skips locked slots");
        check(Sim([Store("bag",Item(1),Item(1,999),null)],Store("bag",Item(1,999),Item(1),null)).Count==3,"same item cannot swap onto itself");
        check(Sim([Store("bag",Item(1),Item(2))],Store("bag",Item(1),Item(2))).Count==0,"already arranged");
        bool blocked=false;
        try {Sim([Store("bag",Item(1)),Store("A",Item(2))],Store("bag",Item(2)),Store("A",Item(1)));}
        catch(InvalidOperationException) {blocked=true;}
        check(blocked,"blocked before any moves without staging space");
        var scripted=Sim([Store("bag",Item(1,100),null,null,null),Store("A",(Stack?)null)],
            Store("bag",Item(1,60),null,null,null),Store("A",Item(1,40)));
        var run=new TransferRun(scripted,123,456){Executing=true,Visit=0};
        check(run.Verify(scripted.Before) && !run.Verify(scripted.Goal),"execution starts only on matching snapshot");
        var split=run.Current.Moves[0];
        run.Sent(split,0);
        check(!run.Match(scripted.Before["bag"],scripted.Before["A"]) && run.Completed==0,"pending split cannot count as acknowledged");
        Stack?[] unexpected=[Item(1,60),null,Item(1,1),Item(1,40)];
        check(!run.Match(unexpected,scripted.Before["A"]),"unexpected edit during split rejected");
        unexpected[2]=null;
        check(run.Match(unexpected,scripted.Before["A"]) && run.Current.Moves[1].From.Slot==3,"reconcile game-chosen split slot");
        run.Confirm(500);
        while(run.Index<run.Current.Moves.Count)
        {
            var step=run.Current.Moves[run.Index];
            run.Sent(step,600);
            if(!run.Match(run.Expected["bag"],run.Expected["A"]))throw new Exception("lost acknowledgement");
            run.Confirm(1000);
        }
        check(run.Executing && run.Verify(scripted.Goal) && run.Completed==3,"verified end state after redirected split");
        var unique=new Stack(888,false,1,1,1,Unique:true);
        var second=unique with {Hq=true};
        List<Store> duplicates=[Store("bag",null,null),Store("A",unique,null),Store("B",second,null)];
        var protectedPlan=Planner.Build(duplicates,new Options{Routes=new(){{1,"bag"}}},id=>id.ToString());
        check(protectedPlan.Warnings.Any(x=>x.Contains("唯一物品")) &&
            TransferPlanner.Build(duplicates,protectedPlan).Count==0,"keep duplicate UNIQUE copies on separate retainers even across HQ/NQ");
        var collision=new Transfer(new("A",0),new("bag",1),unique,null);
        var overlap=new Dictionary<string,Stack?[]>{{"bag",[second,null]},{"A",[unique]}};
        bool rejected=false;
        try {collision.Apply(overlap);}catch(InvalidOperationException){rejected=true;}
        check(rejected && overlap["A"][0]==unique && overlap["bag"][1]==null,"unique collision blocked during staging");
        var one=Sim([Store("bag",null,null),Store("A",unique)],Store("bag",unique,null),Store("A",(Stack?)null));
        check(one.Count==1,"a single unique item can still transfer");
        var delayed=new TransferRun(one,123,456){Executing=true,Completed=198};
        var withdrawal=delayed.Current.Moves[0];
        delayed.Sent(withdrawal,100,28);
        bool duplicateBlocked=false;
        try {delayed.Sent(withdrawal,150,28);}catch(InvalidOperationException){duplicateBlocked=true;}
        check(duplicateBlocked && !delayed.Acknowledged(one.Before["bag"],one.Before["A"],500)
            && delayed.Completed==198 && delayed.Result==28,"step 199 code 28 with no change never resends or advances");
        check(!delayed.Acknowledged(one.Goal["bag"],null,510),"missing retainer cannot acknowledge a withdrawal");
        bool Observe(long time)=>delayed.Acknowledged(one.Goal["bag"],one.Goal["A"],time);
        check(!Observe(600) && !delayed.Acknowledged(one.Goal["bag"],one.Before["A"],1000) && !Observe(1400),
            "remote mismatch cancels provisional acknowledgement");
        delayed.ResetObservation();
        check(!Observe(1950) && !Observe(2100) && Observe(2350),"nonzero result needs two stable observations after pending clears");
        delayed.Confirm(2350);
        check(delayed.Completed==199 && delayed.Result==0 && delayed.Pending==null,"count delayed success exactly once");
        var timeout=new TransferRun(one,123,456){Completed=198};
        timeout.Sent(withdrawal,0,28);
        check(!timeout.Expired(8999) && timeout.Expired(9000) && !timeout.Acknowledged(one.Goal["bag"],one.Goal["A"],9010)
            && timeout.Completed==198 && timeout.Pending==withdrawal,"expired operation never advances");
        var diagnostic=new Transfer(new("A",174),new("bag",35),second,null).Describe(n=>"物品"+n,k=>k);
        check(diagnostic.Contains("取出") && diagnostic.Contains("物品888 HQ ×1") && diagnostic.Contains("第 5 页 35 格") &&
            diagnostic.Contains("第 2 页 1 格"),"diagnostic uses displayed inventory pages and grade");
        var rerouted=Sim([Store("bag",Item(1,100),null,null,null),Store("A",(Stack?)null)],
            Store("bag",Item(1,60),null,null,null),Store("A",Item(1,40)));
        var splitWait=new TransferRun(rerouted,123,456);
        splitWait.Sent(rerouted.Visits[0].Moves[0],0,28);
        int originalCount=rerouted.Count;
        check(!splitWait.Acknowledged(unexpected,rerouted.Before["A"],400)
            && splitWait.Acknowledged(unexpected,rerouted.Before["A"],800)
            && rerouted.Count==originalCount+1,"late split to a different slot is routed once");
        var scale10=Item(22599,10);
        var scale35=Item(22599,35);
        var scale45=Item(22599,45);
        var deposit=Sim([Store("bag",scale10),Store("A",scale35)],
            Store("bag",(Stack?)null),Store("A",scale45));
        check(deposit.Count==1 && deposit.Visits[0].Moves[0] is {Merging:true,From.Key:"bag",To.Key:"A"},
            "10 + 35 directly tops up the full retainer without bag staging");
        var kept=Sim([Store("bag",scale10,scale35,null),Store("A",scale35)],
            Store("bag",scale35,null,null),Store("A",scale45));
        check(kept.Visits[0].Moves[0].Item==scale10,"only the surplus is deposited");
        var physical=new MoveSlots(2,20,1,10);
        int calls=0;
        int Dispatch(){calls++;return 0;}
        var cross=new TransferRun(deposit,123,456);
        cross.Sent(deposit.Visits[0].Moves[0],0,6,physical);
        cross.Acknowledged([scale10],[scale35],500);
        check(cross.RetryMerge([scale10],[scale35],physical,2200,Dispatch) &&
            !cross.Acknowledged([null],[scale45],2600) && cross.Acknowledged([null],[scale45],3000),
            "direct retainer top-up recovers automatically and requires full verification");
        TransferRun Dragon()
        {
            var pre=new Stack?[140];pre[90]=scale10;pre[45]=scale35;
            var post=new Stack?[140];post[45]=scale45;
            var schedule=Sim([Store("bag",pre),Store("A",Item(9))],
                Store("bag",post),Store("A",Item(9)));
            // Replay a bag merge while the retainer inventory is open.
            schedule.Visits[0]=new("A",schedule.Visits[0].Moves);
            return new(schedule,123,456){Completed=1};
        }
        var dragon=Dragon();
        var step2=dragon.Current.Moves[0];
        var queries=new List<uint>();
        check(!step2.RowsReady(id=>{queries.Add(id);return false;}) && queries.SequenceEqual(new uint[]{22599})
            && step2.RowsReady(id=>id==22599) && dragon.Pending==null && dragon.Completed==1,
            "wait for native item sheet on a cold merge without dispatching");
        queries.Clear();
        check(!(step2 with{Other=Item(99)}).RowsReady(id=>{queries.Add(id);return id!=99;}) &&
            queries.SequenceEqual(new uint[]{22599,99}),"require both item rows for a swap");
        check(step2.From.Slot==90 && step2.To.Slot==45 && step2.Merging &&
            !dragon.MergeSettled(2,20,1,10,0) && !dragon.MergeSettled(2,20,1,10,799)
            && !dragon.MergeSettled(2,19,1,10,800) && dragon.MergeSettled(2,19,1,10,1600),
            "dragon scales wait for stable physical slots");
        var pre=dragon.Path.Before["bag"];var post=dragon.Path.Goal["bag"];
        Stack?[] active=[Item(9)];
        dragon.Sent(step2,0,6,physical);
        dragon.Acknowledged(pre,active,450);
        calls=0;
        check(!dragon.CanRetry(1999) && dragon.RetryMerge(pre,active,physical,2000,Dispatch) &&
            !dragon.RetryMerge(pre,active,physical,5000,Dispatch) && calls==1 && dragon.Completed==1,
            "code 6 retries once only on unchanged 10 + 35 and stable retainer");
        check(!dragon.Acknowledged(post,active,2400) && dragon.Acknowledged(post,active,2800),
            "only verified merged 45 advances");
        dragon.Confirm(2800);
        check(dragon.Completed==2 && dragon.Verify(dragon.Path.Goal) && !dragon.Retried,
            "automatic recovery consumes exactly one logical step");
        TransferRun Waiting(int rc=6)
        {
            var job=Dragon();job.Sent(step2,0,rc,physical);
            job.Acknowledged(pre,active,450);
            return job;
        }
        var late=Waiting();
        check(!late.Acknowledged(post,active,1700) && !late.CanRetry(2100) && late.Acknowledged(post,active,2100),
            "late acknowledgement prevents repeat");
        var reverse=post.ToArray();reverse[90]=reverse[45];reverse[45]=null;
        var backwards=Waiting();
        check(!backwards.Acknowledged(reverse,active,1900) && backwards.Acknowledged(reverse,active,2400) &&
            backwards.Path.Count==2 && !backwards.CanRetry(2500),"reverse merge routes automatically without new merge");
        backwards.Confirm(2400);
        var correction=backwards.Current.Moves[1];
        backwards.Sent(correction,2500);
        check(!correction.Merging && correction.Item==scale45 && correction.Other==null &&
            backwards.Acknowledged(post,active,2900) && backwards.Verify(backwards.Path.Goal),
            "reverse merge returns all 45 to the intended slot");
        var repeated=Waiting();
        check(repeated.RetryMerge(pre,active,physical,2100,()=>6) &&
            !repeated.Acknowledged(pre,active,2600) && !repeated.CanRetry(5500) && repeated.Expired(11100),
            "second rejection cannot loop");
        var changed=pre.ToArray();changed[45]=scale35 with{Hq=true};
        var observed=Waiting();observed.Acknowledged(changed,active,1050);observed.Acknowledged(pre,active,1900);
        var busy=Waiting();busy.ResetObservation();busy.Acknowledged(pre,active,1050);
        var toast=Waiting();toast.ErrorToast="game declined";
        calls=0;
        check(!observed.CanRetry(4000) && !busy.CanRetry(4000) && !toast.CanRetry(4000) &&
            !Waiting(28).CanRetry(4000) && !Waiting(0).CanRetry(4000) && !Waiting().CanRetry(9000),
            "quality change, pending operation, game toast, other codes and timeout disable retry");
        check(!Waiting().RetryMerge(pre,[Item(8)],physical,2500,Dispatch) &&
            !Waiting().RetryMerge(changed,active,physical,2500,Dispatch) &&
            !Waiting().RetryMerge(pre,active,physical with{I=19},2500,Dispatch) && calls==0,
            "recheck bag, retainer and physical addresses at dispatch");
        var duplicateVisit=new RetainerTour(0,123,456,[],["A","B"],["A","B","A"]);
        var choose=duplicateVisit.Step(100,new(List:true),[new("B","乙",0),new("A","甲",1)]);
        check(choose==TourAction.Choose && duplicateVisit.Current?.Index==1 && duplicateVisit.Queue.Count==3,"allow repeat visits in execution order");
        var stock=Enumerable.Range(1,12).Select(i=>(Stack?)Item((uint)i)).ToArray();
        var empty=new Stack?[12];
        var line=Sim([Store("bag",stock),Store("A",empty)],Store("bag",empty),Store("A",stock));
        BatchTests.Run(line,check);
        var speed=new TransferRun(line,1,2){Fast=true};
        var warmed=new List<uint>();
        for(int k=0;k<6;k++)speed.Prefetch(id=>{warmed.Add(id);return false;});
        check(warmed.SequenceEqual(Enumerable.Range(2,8).Select(i=>(uint)i)) && speed.Verify(line.Before)
            && speed.Completed==0 && speed.Pending==null,"read ahead capped at eight steps and never mutates inventory");
        var first=speed.Current.Moves[0];
        var next=speed.Current.Moves[1];
        speed.Sent(first,0);
        bool Seen(long time)=>speed.Acknowledged(speed.Expected["bag"],speed.Expected["A"],time);
        check(!speed.CanChain && !Seen(120) && !speed.CanChain && !speed.Acknowledged(speed.Expected["bag"],line.Before["A"],240)
            && !Seen(360) && Seen(480) && speed.CanChain,"early confirmation needs two consecutive whole snapshots");
        check(!next.IndependentOf(first with {From=next.To}) && !next.IndependentOf(first with {Item=next.Item})
            && !next.IndependentOf(first with {Other=next.Item}) && !next.IndependentOf(first with {Item=unique})
            && !next.IndependentOf(step2) && !next.IndependentOf(split),"shared cells, IDs, unique, merge and split are barriers");
        speed.ErrorToast="busy";
        check(!speed.CanChain && speed.PollMs==180,"game error prevents immediate chaining");
        speed.Fast=false;
        speed.Prefetch(_=>throw new Exception("disabled prefetch"));
        var normal=new TransferRun(line,1,2);
        normal.Sent(first,0);normal.Fast=true;
        check(!normal.CanChain && !normal.Acknowledged(normal.Expected["bag"],normal.Expected["A"],240),
            "enabling fast mode cannot shorten an in-flight regular step");
        check(ReplayTime(line,true)<ReplayTime(line,false) && ReplayTime(mixed,true)>0,
            "accelerated path preserves full bag, split, merge and retainer results");
        var random=new Random(442);
        int baselineSteps=0,optimizedSteps=0,baselineVisits=0,optimizedVisits=0;
        int priorOpens=0,priorMoves=0,opensWithChecks=0,priorWithChecks=0,opensFromPreview=0;
        static string Route(Schedule path)=>string.Join(" ",path.Visits.Select(v=>
            $"{v.Key}({v.Moves.Count(m=>m.From.Key==v.Key && m.To.Key=="bag")}/{v.Moves.Count(m=>m.To.Key==v.Key && m.From.Key=="bag")})"));
        void Record(Schedule path)
        {
            baselineSteps+=path.Count+path.SavedSteps;optimizedSteps+=path.Count;
            baselineVisits+=path.Visits.Count+path.SavedVisits;optimizedVisits+=path.Visits.Count;
            priorOpens+=path.PreviousRetainerVisits;priorMoves+=path.PreviousSteps;
            opensWithChecks+=path.ExpectedOpens(false,false);
            opensFromPreview+=path.ExpectedOpens(true,false);
            priorWithChecks+=4+path.PreviousRetainerVisits;
            if(path.RetainerVisits>path.PreviousRetainerVisits)throw new Exception("more openings than v0.10.0");
        }
        for(int t=0;t<15;t++)
        {
            int[] capacities=[140,175,175,175,175],used=[126,139,174,143,175];
            var items=Enumerable.Range(1,used.Sum()).Select(i=>Item((uint)i)).ToList();
            Store[] Layout(int[] sizes)
            {
                var shuffled=items.OrderBy(_=>random.Next()).ToArray();
                int offset=0;List<Store> result=[];
                for(int i=0;i<sizes.Length;i++)
                {
                    var slots=new Stack?[capacities[i]];Array.Copy(shuffled,offset,slots,0,sizes[i]);offset+=sizes[i];
                    result.Add(Store(i==0?"bag":i.ToString(),slots));
                }
                return result.ToArray();
            }
            var path=Sim(Layout(used),Layout([57,175,175,175,175]));
            Record(path);
            if(t==0)Console.WriteLine("Random: "+Route(path));
            if(t==0)check(path.Count+path.SavedSteps==1727 && path.Visits.Count+path.SavedVisits==31 &&
                path.Count<1727 && path.Visits.Count<31 && path.MinimumFree>=2,"known 757-stack workload improves both steps and visits");
            if(t==0)Console.WriteLine($"Large schedule: {path.Count} moves, {path.Visits.Count} visits, min free {path.MinimumFree}");
            var sample=Layout(used);
            for(int i=0;i<11;i++)
            {
                var partial=sample[3].Slots[i]!;
                sample[4].Slots[i]=partial with{Count=8};
            }
            var plan=Planner.Build(sample.ToList(),new Options{Routes=new(){{1,"1"}}},id=>id.ToString());
            var final=sample.Select(s=>Store(s.Key,plan.Result[s.Key])).ToArray();
            var replay=Sim(sample,final);
            Record(replay);
            if(t==0)Console.WriteLine("Preset: "+Route(replay));
            if(t==0)check(plan.WarehouseSort && replay.Count+replay.SavedSteps==920 && replay.Count<920 && replay.Visits.Count<=6 &&
                plan.Result["bag"].OfType<Stack>().All(x=>sample[0].Slots.Contains(x)),
                "full four-retainer preset improves movement count without extra visits");
            var baseline=ReplayTime(replay,false);
            var accelerated=ReplayTime(replay,true);
            var three=ReplayTime(replay,true,3);
            var four=ReplayTime(replay,true,4);
            var five=ReplayTime(replay,true,5);
            ReplayTime(path,true,5);
            if(t==0)Console.WriteLine($"Ideal grouped time (3/4/5): {three}/{four}/{five} ms");
            if(accelerated>=baseline)throw new Exception("speed regression");
            if(t==0)Console.WriteLine($"Ideal movement time only: {baseline} ms -> {accelerated} ms");
            if(final[0].Slots.Count(x=>x!=null)!=46 || final.Skip(1).Any(s=>s.Slots.Contains(null)))
                throw new Exception("capacity regression");
            if(t==0)Console.WriteLine($"46/140 with four full retainers: {replay.Count} moves, {replay.Visits.Count} visits");
        }
        check(true,"15 four-retainer capacity stress cases");
        check(opensFromPreview==optimizedVisits && opensWithChecks-opensFromPreview==90,
            "fresh previews eliminate three extra employee openings per four-retainer schedule");
        Console.WriteLine($"30 starts after preview: {opensWithChecks} -> {opensFromPreview} retainer openings");
        Console.WriteLine($"v0.10.0 comparison: {priorOpens}->{optimizedVisits} movement opens, {priorWithChecks}->{opensWithChecks} with checks, {priorMoves}->{optimizedSteps} steps");
        check(priorOpens==466 && priorMoves==38653 && optimizedVisits*3<priorOpens*2 && optimizedSteps<priorMoves,
            "same no-return destinations on both schedulers, at least one third fewer retainer visits");
        Console.WriteLine($"30 schedules: {baselineSteps} -> {optimizedSteps} moves, {baselineVisits} -> {optimizedVisits} visits");
    }
}
