using CrossSort;
using Stack=CrossSort.Stack;

internal static class RecoveryTests
{
    public static void Run(Action<bool,string> test)
    {
        static Stack Item(uint id,int count=1)=>new(id,false,count,999,1);
        static Schedule ScheduleFor(Dictionary<string,Stack?[]> before,Dictionary<string,Stack?[]> goal)=>
            TransferPlanner.Build(before.Select(e=>new Store(e.Key,e.Key,e.Value,default)).ToList(),new(goal,[]));
        static void Prepare(TransferRun job)
        {
            if(!job.TryRecover(9000))throw new Exception("expected recovery");
            job.BeginReread();job.FinishReread(11000);job.BeginReplan(11800);
        }
        static bool Refused(Action act)
        {
            try{act();return false;}catch(InvalidOperationException){return true;}
        }
        var before=new Dictionary<string,Stack?[]>{{"bag",new Stack?[140]},{"bird",new Stack?[70]}};
        foreach(var key in new[]{"A","B","C","D"})before[key]=new Stack?[175];
        before["bird"][0]=Item(5729);
        before["B"][12]=Item(5674) with{Locked=true};
        var moves=new List<Transfer>();
        for(int i=0;i<5;i++)
        {
            var item=Item(5000u+(uint)i,i+1);
            before["A"][i+10]=item;
            moves.Add(new(new("A",i+10),new("bag",i),item,null));
        }
        var goal=Schedule.Copy(before);
        foreach(var op in moves)op.Apply(goal);
        TransferRun Start()
        {
            var job=new TransferRun(new(before,goal,[new("A",[..moves])],0),11,22)
                {Fast=true,Width=5,Executing=true,StartedAt=100,Completed=679,RetainerOpens=7};
            if(!job.TryBatch(0,BatchTests.Resolve,(_,_)=>0))throw new Exception("test batch failed");
            return job;
        }
        var job=Start();
        var actual=Schedule.Copy(before);
        foreach(int i in new[]{0,2,4})moves[i].Apply(actual);
        var late=Start();
        foreach(int capacity in new[]{0,70,140})
        {
            string key=capacity==0?"bag":"bird";
            var initial=Schedule.Copy(before);
            if(capacity!=0)initial[key]=new Stack?[capacity];
            var batch=new List<Transfer>();
            for(int i=0;i<3;i++)
            {
                var x=Item((uint)(6000+i));
                int slot=initial[key].Length-1-i;
                initial[key][slot]=x;
                batch.Add(new(new(key,slot),new("bag",i),x,null));
            }
            var replayedGoal=Schedule.Copy(initial);
            foreach(var step in batch)step.Apply(replayedGoal);
            var partial=Schedule.Copy(initial);
            batch[2].Apply(partial);batch[0].Apply(partial);
            var localRun=new TransferRun(new(initial,replayedGoal,[new(key,[..batch])],0),1,2){Executing=true,Fast=true,Width=3};
            test(localRun.TryBatch(0,BatchTests.Resolve,(_,_)=>0) && localRun.TryRecover(9000),
                $"LocalResume {capacity} starts settling only after timeout");
            var pouch=capacity==0?null:partial["bird"];
            var pack=partial["bag"];
            test(!localRun.TryResumeHere(pack,pouch,9100) && !localRun.TryResumeHere(pack,new Stack?[35],9800) &&
                localRun.TotalConfirmed==0 && localRun.PendingCount==3,$"LocalResume {capacity} unstable or truncated page cannot confirm");
            var tampered=pack.ToArray();tampered[12]=Item(7020);
            test(!localRun.TryResumeHere(tampered,pouch,9900) && !localRun.TryResumeHere(tampered,pouch,10600) &&
                !localRun.TryResumeHere(pack,pouch,10700) && localRun.TryResumeHere(pack,pouch,11400) &&
                localRun.Verify(partial) && localRun.TotalConfirmed==2 && localRun.Current.Moves[localRun.Index]==batch[1] &&
                localRun.Metrics.ResumedHere==1 && localRun.Limit==1 && !localRun.TryResumeHere(pack,pouch,11600),
                $"LocalResume {capacity} rejects unrelated edits, then resumes outstanding moves exactly once");
        }
        late.Metrics.Started=100;
        late.Metrics.Bells=2;late.Metrics.Selections=7;late.Metrics.Birds=1;
        late.Metrics.Handoff(200,true);late.Metrics.Handoff(600,true);late.Metrics.Handoff(2300,false);
        late.Metrics.Handoff(2800,true);late.Metrics.Handoff(4000,false);
        test(late.TryRecover(9000) && !late.StableBag(actual["bag"],9100) && late.StableBag(actual["bag"],9800) &&
            late.TryResumeHere(actual["bag"],actual["A"],9800) && late.TotalConfirmed==682 &&
            late.Executing && !late.Recovering && late.RetainerOpens==7 && late.Limit==1 &&
            late.Current.Moves.Skip(late.Index).SequenceEqual(new[]{moves[1],moves[3]}) && late.Verify(actual),
            "ResumeCase partial five-step batch stays at current retainer and skips three confirmed moves");
        var report=late.Metrics.Snapshot(10000,false,late);
        test(report is {WaitMs:3300,Bells:2,Selections:7,Birds:1,Opens:7,ResumedHere:1,Rereads:0,Confirmed:682,Elapsed:9900,Completed:false},
            "RunReport handoff timing counts continuous intervals once and separates local recovery");
        var done=Start();
        done.TryRecover(9000);done.StableBag(goal["bag"],9100);
        test(done.StableBag(goal["bag"],9800) && done.TryResumeHere(goal["bag"],goal["A"],9800) &&
            done.Index==5 && done.Pending==null && done.Verify(goal) && done.TotalConfirmed==684,
            "ResumeCase fully landed late batch never resends");
        bool Fallback(Dictionary<string,Stack?[]> changed)
        {
            var interrupted=Start();
            interrupted.TryRecover(9000);
            interrupted.StableBag(changed["bag"],9100);
            interrupted.StableBag(changed["bag"],9800);
            return !interrupted.TryResumeHere(changed["bag"],changed["A"],9800) && interrupted.Recovering &&
                interrupted.PendingCount==5 && interrupted.TotalConfirmed==679 && interrupted.Verify(goal);
        }
        var unknown=Schedule.Copy(actual);
        unknown["A"][40]=Item(6622);
        test(Fallback(before) && Fallback(unknown),"ResumeCase no progress or unrelated edits force full recheck");
        var torn=Schedule.Copy(actual);
        torn["bag"][0]=null;
        test(Fallback(torn),"ResumeCase one-sided update cannot be counted as a completed transfer");
        var rejected=Start();
        rejected.TryRecover(9000);
        test(rejected.CheckOpenWindow(13999) && !rejected.CheckOpenWindow(14000) && rejected.Recovering,
            "ResumeCase unstable open window falls back before the recovery timeout");
        rejected.StableBag(actual["bag"],9100);
        rejected.ErrorToast="late refusal";
        test(!rejected.TryResumeHere(actual["bag"],actual["A"],9800) && rejected.TotalConfirmed==679,
            "ResumeCase late game refusal stops in-place continuation");
        var lateSingle=new TransferRun(new(before,goal,[new("A",[..moves])],0),11,22){Executing=true};
        lateSingle.Sent(moves[0],0);
        var firstOnly=Schedule.Copy(before);
        moves[0].Apply(firstOnly);
        lateSingle.TryRecover(9000);
        lateSingle.StableBag(firstOnly["bag"],9100);
        test(!lateSingle.TryResumeHere(firstOnly["bag"],firstOnly["A"],9200) &&
            lateSingle.TryResumeHere(firstOnly["bag"],firstOnly["A"],9800) && lateSingle.Index==1 && lateSingle.TotalConfirmed==1,
            "ResumeCase late single move requires stable inventory before skipping it");
        bool ReplaySubset(int mask)
        {
            var interrupted=Start();
            var observed=Schedule.Copy(before);
            for(int i=0;i<5;i++)
                if((mask & (1<<i))!=0)moves[i].Apply(observed);
            interrupted.TryRecover(9000);
            interrupted.StableBag(observed["bag"],9100);
            if(!interrupted.TryResumeHere(observed["bag"],observed["A"],9800))return false;
            while(interrupted.Index<5)
            {
                var next=interrupted.Current.Moves[interrupted.Index];
                if((mask & (1<<moves.IndexOf(next)))!=0)return false;
                next.Apply(observed);
                interrupted.Sent(next,10000);
                interrupted.Confirm(10600);
            }
            return interrupted.Verify(goal) && interrupted.TotalConfirmed==684 &&
                goal.All(p=>observed[p.Key].SequenceEqual(p.Value));
        }
        test(Enumerable.Range(1,31).All(ReplaySubset),
            "ResumeCase all 31 non-empty commit subsets finish in place without double submission");
        test(job.TryRecover(9000) && !job.Executing && job.Recovering && job.Recoveries==1 && !job.TryRecover(9100),
            "timeout suspends dispatch and cannot start multiple recovery reads");
        test(!job.StableBag(before["bag"],9100) && !job.StableBag(actual["bag"],9800) &&
            !job.StableBag(null,10400) && !job.StableBag(actual["bag"],10700) &&
            !job.StableBag(actual["bag"],11200) && job.StableBag(actual["bag"],11300),
            "late changes and pending operations restart the stable read interval");
        job.BeginReread();
        test(Refused(()=>job.Replan(actual)),"cannot resume before the new read is complete");
        job.FinishReread(15000);job.BeginReplan(16000);
        var rest=job.Replan(actual);
        test(rest.Count==2 && rest.Visits.SelectMany(v=>v.Moves).All(m=>m.Item.Id is 5001 or 5003) &&
            rest.Before.Count==6,"replan only the missing two of five commands across all six stores");
        var resumed=job.Resume(rest);
        test(ReferenceEquals(resumed.Metrics,job.Metrics) && resumed.Metrics.Rereads==1,
            "RunReport replan carries the original counters without duplicating a read");
        var tracked=new TransferRun(rest,1,1);
        tracked.Metrics.OpenRetainer("private-retainer-a");
        tracked.Metrics.OpenRetainer("private-retainer-b");
        var continued=tracked.Resume(rest);
        continued.Metrics.OpenRetainer("private-retainer-a");
        var aggregate=continued.Metrics.Snapshot(Environment.TickCount64,true,continued);
        test(aggregate is {Opens:3,Repeats:1} && !aggregate.ToString().Contains("private-retainer"),
            "RunReport repeat counts span replans without retaining names or identifiers in history");
        test(resumed.RetainerOpens==7,"retainer openings include preflight and earlier recovery attempts");
        test(resumed.Verify(actual) && resumed.Owner==11 && resumed.Zone==22 && resumed.Limit==1 &&
            resumed.TotalConfirmed==679 && resumed.StartedAt==100 && resumed.Pending==null && resumed.Recoveries==1,
            "new cursor, original character, time and confirmed progress, serial fallback");
        var replay=Schedule.Copy(actual);
        foreach(var op in rest.Visits.SelectMany(v=>v.Moves))op.Apply(replay);
        test(goal.All(e=>e.Value.SequenceEqual(replay[e.Key])),"recovery replay exactly reaches original target");
        test(job.Replan(goal).Count==0,"late confirmation of every move finishes without retransmission");
        var offset=Schedule.Copy(goal);
        (offset["bag"][4],offset["bag"][100])=(offset["bag"][100],offset["bag"][4]);
        var local=job.Replan(offset);
        test(local.Count==1 && local.Visits.Single().Key=="bag","replan a late landing as one local move");
        void Reject(Action<Dictionary<string,Stack?[]>> mutate,string label)
        {
            var changed=Schedule.Copy(actual);mutate(changed);
            test(Refused(()=>job.Replan(changed)),label);
        }
        Reject(s=>s.Remove("D"),"missing employee stops recovery");
        Reject(s=>s["bird"][0]=Item(5729,2),"changed quantity stops recovery");
        Reject(s=>s["bag"][0]=Item(5000) with{Hq=true},"quality change stops recovery");
        Reject(s=>{s["B"][13]=s["B"][12];s["B"][12]=null;},"protected cell cannot be moved");
        Reject(s=>{s["C"][0]=s["bird"][0];s["bird"][0]=null;},"unrelated cross-store move stops recovery even with conserved totals");
        resumed.Executing=true;
        Prepare(resumed);
        test(Refused(()=>resumed.Replan(actual)),"identical snapshot on second attempt stops a stalled loop");
        var disabled=Start();disabled.AutoRecover=false;
        test(!disabled.TryRecover(9000),"manual opt-out");
        var toast=Start();toast.ErrorToast="busy";
        test(!toast.TryRecover(9000),"explicit game error never triggers retry");
        var denied=new TransferRun(ScheduleFor(before,goal),1,2){Executing=true};
        denied.Sent(denied.Current.Moves[0],0,28);
        test(!denied.TryRecover(9000),"game refusal never triggers retry");
        var single=new Dictionary<string,Stack?[]>{{"bag",[Item(4552,80),null,null]}};
        var splitGoal=new Dictionary<string,Stack?[]>{{"bag",[Item(4552,50),Item(4552,30),null]}};
        var split=new TransferRun(ScheduleFor(single,splitGoal),1,2){Executing=true};
        split.Sent(split.Current.Moves[0],0);
        Prepare(split);
        test(split.Replan(splitGoal).Count==0,"already committed split is not repeated");
        test(split.Replan(single).Visits.SelectMany(v=>v.Moves).Count(m=>m.Split>0)==1,
            "a missing split is planned from the actual whole stack");
        var merging=new TransferRun(ScheduleFor(splitGoal,single),1,2){Executing=true};
        merging.Sent(merging.Current.Moves[0],0);
        Prepare(merging);
        var reverseMerge=new Dictionary<string,Stack?[]>{{"bag",[null,Item(4552,80),null]}};
        var realign=merging.Replan(reverseMerge);
        test(realign.Count==1 && !realign.Visits[0].Moves[0].Merging,
            "a reversed merge needs only a move, never another merge");
        var transitStart=new Dictionary<string,Stack?[]>{{"bag",new Stack?[140]},{"A",[Item(90)]},{"B",[Item(91)]}};
        var transitGoal=new Dictionary<string,Stack?[]>{{"bag",new Stack?[140]},{"A",[Item(91)]},{"B",[Item(90)]}};
        var transit=new TransferRun(ScheduleFor(transitStart,transitGoal),1,2){Executing=true};
        var taken=transit.Current.Moves[0];
        transit.Sent(taken,0);
        var staged=Schedule.Copy(transitStart);
        taken.Apply(staged);
        Prepare(transit);
        var remaining=transit.Replan(staged);
        foreach(var m in remaining.Visits.SelectMany(v=>v.Moves))m.Apply(staged);
        test(remaining.Visits.SelectMany(v=>v.Moves).All(m=>m!=taken) &&
            transitGoal.All(e=>staged[e.Key].SequenceEqual(e.Value)),
            "two full retainers resume with the withdrawn stack already in the bag");
        var rnd=new Dictionary<string,Stack?[]>{{"bag",[Item(1),Item(2),Item(3),Item(4),Item(5)]}};
        var target=Schedule.Copy(rnd);
        Array.Reverse(target["bag"]);
        var limited=new TransferRun(ScheduleFor(rnd,target),1,2){Executing=true};
        for(int k=0;k<TransferRun.RecoveryLimit;k++)
        {
            var data=rnd["bag"];
            (data[k],data[k+1])=(data[k+1],data[k]);
            Prepare(limited);
            limited=limited.Resume(limited.Replan(rnd));
            limited.Executing=true;
        }
        test(!limited.TryRecover(9100),"automatic recovery is bounded across replacement runs");
        var localStart=new Dictionary<string,Stack?[]>{{"bag",[Item(4552)]},{"A",[Item(11),Item(12),null]}};
        var localGoal=Schedule.Copy(localStart);
        Array.Reverse(localGoal["A"]);
        var retainer=new TransferRun(ScheduleFor(localStart,localGoal),1,2){Executing=true,OnlyRetainer="A"};
        Prepare(retainer);
        test(retainer.Replan(localStart).Visits.SelectMany(v=>v.Moves).All(m=>m.From.Key=="A" && m.To.Key=="A"),
            "single-retainer recovery keeps bag read-only");
    }
}
