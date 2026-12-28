using CrossSort;
using Stack=CrossSort.Stack;

internal static class BatchTests
{
    public static MoveSlots? Resolve(Transfer op)=>new(op.From.Key=="bag"?0:1,(ushort)op.From.Slot,
        op.To.Key=="bag"?0:1,(ushort)op.To.Slot);

    public static void Run(Schedule line,Action<bool,string> check)
    {
        ReplayFive(check);
        ReplayBagOffset(check);
        ReplaySourceRemap(check);
        TransferRun Fresh(int width=3)=>new(line with
            {Visits=line.Visits.Select(v=>new Batch(v.Key,[..v.Moves])).ToList()},1,2)
            {Fast=true,Width=width,Executing=true};
        static int Never(Transfer _,MoveSlots __)=>throw new Exception("unexpected command");
        foreach(int width in new[]{2,3,4,5})
        {
            var job=Fresh(width);
            var journal=new InventoryJournal();
            job.Metrics.OnVerified=(run,n)=>journal.Verified(run,n,DateTime.UtcNow);
            var issued=new List<Transfer>();
            var actual=Schedule.Copy(line.Before);
            bool Observed(long now)=>job.Acknowledged(actual["bag"],actual["A"],now);
            bool dispatched=job.TryBatch(0,Resolve,(move,pair)=>{
                if(job.Completed!=0 || job.Index!=0 || !move.Ordinary || Resolve(move)!=pair)
                    throw new Exception("moved cursor during submission");
                issued.Add(move);
                return 0;
            });
            check(dispatched && issued.Count==width && job.PendingCount==width &&
                !job.TryBatch(100,Resolve,Never),$"{width} submitted before first acknowledgement, next batch blocked");
            job.Fast=false;job.Width=1;
            for(int i=width-1;i>0;i--)issued[i].Apply(actual);
            bool refused=false;
            try {job.Confirm(400);}catch(InvalidOperationException){refused=true;}
            check(refused && !Observed(550) && job.Completed==0 && !job.TryBatch(650,Resolve,Never),
                $"out-of-order partial {width} result cannot advance");
            issued[0].Apply(actual);
            check(journal.Events.Count==0,$"Journal partial batch of {width} records nothing before verification");
            if(Observed(700))throw new Exception("accepted one snapshot");
            job.ResetObservation(); // queue became non-empty again
            if(Observed(900))throw new Exception("stale snapshot");
            actual["bag"][11]=null;
            if(Observed(1100))throw new Exception("ignored unrelated slot");
            actual["bag"][11]=line.Before["bag"][11];
            check(!Observed(1350) && Observed(1500),$"two stable full snapshots required for {width}, even after mode change");
            job.Confirm(1500);
            check(journal.Events.Count==width && journal.Events.All(e=>e.Verified && e.From=="bag" && e.To=="A" &&
                e.Before==0 && e.After==e.Count),$"Journal verified batch of {width} tracks each actual deposit");
            check(job.Completed==width && job.Index==width && job.Batches==1 && job.PendingCount==0 &&
                job.Verify(actual) && !job.TryBatch(1600,Resolve,Never),$"all {width} committed together, new width now active");
        }
        var rejected=Fresh(5);
        int calls=0;
        var state=Schedule.Copy(line.Before);
        rejected.TryBatch(0,Resolve,(step,_)=>{
            if(++calls==3)return 6;
            step.Apply(state);
            return 0;
        });
        check(calls==3 && rejected.PendingCount==3 && rejected.Result==6 && rejected.Completed==0 &&
            !rejected.Acknowledged(state["bag"],state["A"],700) && !rejected.CanRetry(4000) &&
            !rejected.TryBatch(5000,Resolve,Never) && rejected.Expired(9000),
            "first nonzero result stops suffix, no partial success or replay");
        var interrupted=Fresh(5);calls=0;
        interrupted.TryBatch(0,Resolve,(_,_)=>{if(++calls==2)interrupted.ErrorToast="busy";return 0;});
        check(calls==2 && interrupted.PendingCount==2,"game toast breaks the submission loop");
        var aliased=Fresh();
        bool blocked=false;
        try {aliased.TryBatch(0,_=>new(0,0,1,0),Never);}catch(InvalidOperationException){blocked=true;}
        check(blocked && aliased.PendingCount==0 && aliased.Verify(line.Before),"physical aliases rejected before first call");
        check(!Fresh(1).TryBatch(0,Resolve,Never) && !Fresh(6).TryBatch(0,Resolve,Never),
            "single and invalid batch sizes cannot issue multiple commands");
        var cold=Fresh();
        check(!cold.TryBatch(0,t=>t.Item.Id==2?null:Resolve(t),Never) && cold.Pending==null,
            "unavailable native data falls back to one prepared step");
        var reorder=Fresh();
        var moves=reorder.Current.Moves;
        var first=moves[0];
        var second=moves[1];
        var depends=new Transfer(first.To,first.From,first.Item,null);
        var indirect=new Transfer(second.From,depends.To,second.Item,null);
        moves.InsertRange(1,[depends,indirect]);
        var sent=new List<Transfer>();
        reorder.TryBatch(0,Resolve,(step,_)=>{sent.Add(step);return 0;});
        check(sent.Count==3 && sent[0]==first && sent[1].Item.Id==3 && sent[2].Item.Id==4 &&
            moves[3]==depends && moves[4]==indirect && moves[5]==second,
            "lookahead respects skipped operations and every intermediate dependency");
        foreach(var barrier in new[]{first with {Split=1}, first with {Other=first.Item},
            first with {Item=first.Item with {Unique=true}}, first with {To=new("B",0)}})
        {
            var job=Fresh();job.Current.Moves[1]=barrier;
            if(job.TryBatch(0,Resolve,Never))throw new Exception("crossed a batch barrier");
        }
        check(true,"split, merge, unique and visit boundaries cannot be crossed");
    }

    private static void ReplaySourceRemap(Action<bool,string> check)
    {
        // Steps 680-683, with the saddlebag still open. Visible slots are
        // one-based in the trace; submitted container and offset are zero-based.
        Stack?[] bag=new Stack?[140],bird=new Stack?[70];
        bird[34]=new(5729,false,1,999,1);
        var before=new Dictionary<string,Stack?[]>{{"bag",bag},{"bird",bird}};
        var pairs=new[]{new MoveSlots(1,4,0,30),new(1,9,1,0),new(1,10,1,1),new(1,14,1,3)};
        List<Transfer> moves=[];
        foreach(var (from,to,id,count) in new[]{(42,35,10386u,3),(47,40,32189u,1),(48,41,32190u,1),(50,43,33886u,225)})
        {
            bag[from-1]=new(id,false,count,999,1);
            moves.Add(new(new("bag",from-1),new("bag",to-1),bag[from-1]!,null));
        }
        var goal=Schedule.Copy(before);
        foreach(var move in moves)move.Apply(goal);
        var actual=goal["bag"].ToArray();
        (actual[41],actual[42])=(actual[42],actual[41]);
        bool remapped=true;
        int Locate(string key,int page,ushort slot)=>key!="bag"?-1:(page,slot) switch
        {
            (0,30)=>34,(1,0)=>39,(1,1)=>40,(1,3)=>remapped?41:42,(1,4)=>remapped?42:41,
            (1,9)=>47,(1,10)=>49,(1,14)=>50,_=>-1
        };
        TransferRun Start(bool mapped=true)
        {
            var job=new TransferRun(new(before,goal,[new("bird",[..moves])],0),1,2)
                {Fast=true,Width=5,Executing=true,Completed=679,LocatePhysical=mapped?Locate:null};
            if(!job.TryBatch(0,m=>pairs[moves.IndexOf(m)],(_,_)=>0) || job.PendingCount!=4)
                throw new Exception("expected four independent bag moves during bird visit");
            return job;
        }
        var run=Start();
        check(!run.Acknowledged(actual,bird,400) && run.Acknowledged(actual,bird,800) && run.AlignmentCount==1,
            "step 680: same-batch vacated display slot 42 now maps to the physical destination of silver coins");
        run.Confirm(800);
        var fix=run.Current.Moves[run.Index];
        check(run.Completed==683 && run.Current.Moves.Count==5 && fix.Alignment && fix.Item.Id==33886 &&
            fix.From==new Cell("bag",41) && fix.To==new Cell("bag",42) && fix.Other==null,
            "step 680: append only the coin correction, never replay any of the four moves");
        run.Sent(fix,1000);
        var corrected=actual.ToArray();
        fix.Apply(new(){{"bag",corrected}});
        check(run.Acknowledged(corrected,bird,1500) && run.Verify(goal),"correction restores the exact plan before continuing");
        run.Confirm(1500);
        var unknown=Start(false);
        check(!unknown.Acknowledged(actual,bird,400) && !unknown.Acknowledged(actual,bird,900) &&
            unknown.AlignmentCount==0,"a reused source requires physical proof");
        var transient=Start();
        transient.Acknowledged(actual,bird,400);
        remapped=false;
        check(!transient.Acknowledged(actual,bird,900) && transient.AlignmentCount==0,
            "recheck physical mapping even if displayed contents match across polls");
        remapped=true;
        var missing=actual.ToArray();
        (missing[41],missing[49])=(missing[49],missing[41]);
        var partial=Start();
        check(!partial.Acknowledged(missing,bird,400) && !partial.Acknowledged(missing,bird,900) &&
            partial.AlignmentCount==0 && partial.Completed==679,"a genuinely missing fourth move is not a display remap");
        var changed=bird.ToArray();
        changed[34]=null;
        var foreign=Start();
        check(!foreign.Acknowledged(actual,changed,400) && !foreign.Acknowledged(actual,changed,900) &&
            foreign.AlignmentCount==0,"unrelated saddlebag changes block local recovery");
    }

    private static void ReplayBagOffset(Action<bool,string> check)
    {
        // Step 34: two swaps, three whole stacks to empty cells. The last
        // landed in display slot 54 rather than 53 (one-based).
        Stack?[] bag=new Stack?[140];
        bag[39]=new(32958,false,6,999,1);
        bag[41]=new(15773,false,8,999,1);
        bag[43]=new(10335,false,45,999,1);
        List<Transfer> moves=[];
        foreach(var (from,to,id,count) in new[]{(43,40,10335u,999),(45,42,10386u,3),
            (92,48,32190u,1),(105,51,38539u,19),(94,53,31573u,2)})
        {
            bag[from-1]=new(id,false,count,999,1);
            moves.Add(new(new("bag",from-1),new("bag",to-1),bag[from-1]!,bag[to-1]));
        }
        var before=new Dictionary<string,Stack?[]>{{"bag",bag}};
        var goal=Schedule.Copy(before);
        foreach(var m in moves)m.Apply(goal);
        var actual=goal["bag"].ToArray();
        actual[53]=actual[52];actual[52]=null;
        TransferRun Start()
        {
            var job=new TransferRun(new(before,goal,[new("bag",[..moves])],0),1,2){Fast=true,Width=5,Executing=true,Completed=33};
            if(!job.TryBatch(0,Resolve,(_,_)=>0) || job.PendingCount!=5)throw new Exception("five bag moves required");
            return job;
        }
        var run=Start();
        check(!run.Acknowledged(actual,null,400) && !run.Acknowledged(actual,null,700) &&
            run.Acknowledged(actual,null,800) && run.AlignmentCount==1,"step 34: verify bag-only batch with slot 53 landing at 54");
        run.Confirm(800);
        var fix=run.Current.Moves[run.Index];
        check(run.Completed==38 && run.Expected["bag"].SequenceEqual(actual) && fix.Alignment &&
            fix.From==new Cell("bag",53) && fix.To==new Cell("bag",52) && fix.Other==null,
            "only correct 54 to 53 without replaying the preceding swaps");
        run.Sent(fix,1000);
        check(!run.Acknowledged(actual,null,1500) && run.AlignmentCount==0,"no recursive realignment");
        fix.Apply(new(){{"bag",actual}});
        check(run.Acknowledged(actual,null,1900) && run.Verify(goal),"corrected bag reaches the intended layout");
        run.Confirm(1900);
        var one=new TransferRun(new(before,goal,[new("bag",[moves[4]])],0),1,2);
        one.Sent(moves[4],0);
        var shifted=one.Expected["bag"].ToArray();
        shifted[53]=shifted[52];shifted[52]=null;
        check(!one.Acknowledged(shifted,null,500) && one.Acknowledged(shifted,null,900) && one.AlignmentCount==1,
            "a single local move can also land in an adjacent empty slot");
        void Reject(Action<Stack?[]> change,string label)
        {
            var job=Start();
            var copy=goal["bag"].ToArray();
            copy[53]=copy[52];copy[52]=null;change(copy);
            check(!job.Acknowledged(copy,null,500) && !job.Acknowledged(copy,null,1000) &&
                job.AlignmentCount==0 && job.Completed==33,label);
        }
        Reject(a=>{a[93]=a[53];a[53]=null;},"unexecuted local move cannot be accepted as an offset");
        Reject(a=>a[53]=a[53]! with {Count=1},"local quantity changes block correction");
        Reject(a=>a[53]=a[53]! with {Hq=true},"local quality changes block correction");
        Reject(a=>(a[39],a[42])=(a[42],a[39]),"unexecuted swap blocks correction");
        Reject(a=>a[43]=null,"unrelated bag change blocks correction");
        var late=Start();
        var drift=goal["bag"].ToArray();
        (drift[52],drift[53])=(drift[53],drift[52]);
        check(!late.Acknowledged(drift,null,450) && !late.Acknowledged(goal["bag"],null,850) &&
            late.Acknowledged(goal["bag"],null,1100) && late.AlignmentCount==0,
            "late normal bag landing cancels the proposed correction");
        var withNext=Start();
        var next=new Transfer(new("bag",52),new("bag",51),goal["bag"][52]!,null);
        withNext.Current.Moves.Add(next);
        withNext.Acknowledged(drift,null,450);
        check(withNext.Acknowledged(drift,null,900),"stable offset with a dependent move");
        withNext.Confirm(900);
        var correction=withNext.Current.Moves[withNext.Index];
        withNext.Sent(correction,1100);
        check(withNext.Acknowledged(goal["bag"],null,1550),"correct before the dependent step");
        withNext.Confirm(1550);
        check(withNext.Current.Moves[withNext.Index]==next && withNext.Verify(goal),"resume without skipping the next planned move");
        var remoteBefore=new Dictionary<string,Stack?[]>{{"bag",new Stack?[140]},{"bird",new Stack?[70]}};
        remoteBefore["bird"][14]=bag[93];
        var local=new Transfer(new("bird",14),new("bird",4),bag[93]!,null);
        var remoteGoal=Schedule.Copy(remoteBefore);
        local.Apply(remoteGoal);
        var remoteRun=new TransferRun(new(remoteBefore,remoteGoal,[new("bird",[local])],0),1,2);
        remoteRun.Sent(local,0);
        var actualBird=remoteGoal["bird"].ToArray();
        (actualBird[4],actualBird[5])=(actualBird[5],actualBird[4]);
        check(!remoteRun.Acknowledged(remoteGoal["bag"],actualBird,500) &&
            remoteRun.Acknowledged(remoteGoal["bag"],actualBird,900) && remoteRun.AlignmentCount==1,
            "a local saddlebag offset also requires two complete reads");
        remoteRun.Confirm(900);
        check(remoteRun.Current.Moves[1].From==new Cell("bird",5) && remoteRun.Current.Moves[1].To==new Cell("bird",4) &&
            remoteRun.Expected["bag"].SequenceEqual(remoteGoal["bag"]),"saddlebag correction stays within the saddlebag");
    }

    private static void ReplayFive(Action<bool,string> check)
    {
        Stack?[] bag=new Stack?[140],remote=new Stack?[175];
        bag[68]=new(23383,false,19,999,1);
        List<Transfer> moves=[new(new("bag",68),new("A",141),bag[68]!,null)];
        foreach(var (i,j,id,count) in new[]{(33,0,18021u,3),(34,1,25190u,3),(35,4,26731u,3),(36,9,33921u,13)})
        {
            remote[i]=new(id,false,count,999,1);
            moves.Add(new(new("A",i),new("bag",j),remote[i]!,null));
        }
        var before=new Dictionary<string,Stack?[]>{{"bag",bag},{"A",remote}};
        var goal=Schedule.Copy(before);
        foreach(var m in moves)m.Apply(goal);
        TransferRun Start()
        {
            var job=new TransferRun(new(before,goal,[new("A",[..moves])],0),1,2){Fast=true,Width=5,Executing=true,Completed=5};
            if(!job.TryBatch(0,Resolve,(_,_)=>0) || job.PendingCount!=5)throw new Exception("five calls required");
            return job;
        }
        var actual=Schedule.Copy(goal);
        var a=actual["bag"];
        // Captured after step 6: all four sources emptied, two stacks landed one empty slot later.
        a[10]=a[9];a[9]=a[4];a[4]=null;
        var job=Start();
        bool Seen(long t)=>job.Acknowledged(a,actual["A"],t);
        void Reject(Action<Dictionary<string,Stack?[]>> change,string name)
        {
            var test=Start();
            var state=Schedule.Copy(actual);
            change(state);
            check(!test.Acknowledged(state["bag"],state["A"],500) &&
                !test.Acknowledged(state["bag"],state["A"],950) && test.AlignmentCount==0 &&
                test.Expired(9000) && test.Completed==5 && test.Current.Moves.Count==5,name);
        }
        Reject(s=>{s["bag"][10]=null;s["A"][36]=remote[36];},"genuinely missing fifth move must stop, never replay");
        Reject(s=>s["bag"][10]=a[10]! with{Hq=true},"wrong quality blocks realignment");
        Reject(s=>s["bag"][9]=a[9]! with{Count=4},"changed quantity blocks realignment");
        Reject(s=>s["A"][99]=remote[33],"unrelated change blocks realignment");
        Reject(s=>{s["bag"][68]=a[10];s["bag"][10]=null;},"vacated source cannot be an alternate destination");
        var unsettled=Start();
        var changed=a.ToArray();
        (changed[9],changed[10])=(changed[10],changed[9]);
        check(!unsettled.Acknowledged(a,actual["A"],400) && !unsettled.Acknowledged(changed,actual["A"],900) &&
            !unsettled.Acknowledged(a,actual["A"],1400) && !unsettled.Acknowledged(a,actual["A"],1500),
            "different layouts restart stable interval");
        unsettled.ResetObservation();
        check(!unsettled.Acknowledged(a,actual["A"],2000) && !unsettled.Acknowledged(goal["bag"],goal["A"],2500)
            && unsettled.Acknowledged(goal["bag"],goal["A"],2700) && unsettled.AlignmentCount==0,
            "queue reset and late correct placement clear proposed corrections");
        var cycle=Start();
        var swapped=goal["bag"].ToArray();
        (swapped[0],swapped[1])=(swapped[1],swapped[0]);
        check(!cycle.Acknowledged(swapped,goal["A"],300) && cycle.Acknowledged(swapped,goal["A"],800)
            && cycle.AlignmentCount==1,"two different incoming stacks may swap places");
        var single=new TransferRun(new(before,goal,[new("A",[..moves])],0),1,2);
        single.Sent(moves[0],0);
        var offset=single.Expected["A"].ToArray();
        (offset[141],offset[142])=(offset[142],offset[141]);
        check(!single.Acknowledged(single.Expected["bag"],offset,400) &&
            single.Acknowledged(single.Expected["bag"],offset,800) && single.AlignmentCount==1,
            "single deposit into a different empty retainer cell uses the same checks");
        single.Confirm(800);
        check(single.Expected["A"].SequenceEqual(offset) && single.Current.Moves[1].Alignment &&
            !single.Current.Moves[1].Ordinary,"local correction is isolated from later batches");
        check(!Seen(500) && Seen(950),"step 6: deposit and four withdrawals landed in bag slots 0,1,9,10 instead of 0,1,4,9");
        job.Confirm(950);
        check(job.Completed==10 && job.Verify(actual) && job.Current.Moves.Count==7,
            "confirm all five once and insert exactly two local corrections");
        for(int k=0;k<2;k++)
        {
            var op=job.Current.Moves[job.Index];
            if(op.Remote!=null || op.Other!=null || op.Merging)throw new Exception("unsafe correction");
            long t=1000+1000*k;
            job.Sent(op,t);op.Apply(actual);Seen(t+400);
            if(!Seen(t+600))throw new Exception("correction did not settle");
            job.Confirm(t+600);
        }
        check(job.Verify(goal) && job.Verify(actual),"realigned before resuming original path without resending withdrawals");
    }
}
