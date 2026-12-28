using CrossSort;
using Stack=CrossSort.Stack;

internal static class PreviewReadTests
{
    internal static void Run(Action<bool,string> test)
    {
        static Stack Item(uint id,int count=1,bool hq=false)=>new(id,hq,count,999,1);
        static List<Store> Stores(Dictionary<string,Stack?[]> d)=>
            d.Select(kv=>new Store(kv.Key,kv.Key,kv.Value,default)).ToList();
        static bool Refused(Action run)
        {
            try{run();return false;}catch(InvalidOperationException){return true;}
        }
        var original=new Dictionary<string,Stack?[]>{
            ["bag"]=[Item(7,10),null,null,null],["A"]=[null,null],["B"]=[Item(42) with{Locked=true},null],
            ["C"]=[null,null],["D"]=[null,null],["bird"]=[null,null]};
        var target=Schedule.Copy(original);
        var independent=Schedule.Copy(original);
        independent["bag"][1]=Item(11);
        var directed=Schedule.Copy(independent);
        var sendA=new Transfer(new("bag",0),new("A",0),Item(7,10),null);
        var sendC=new Transfer(new("bag",1),new("C",0),Item(11),null);
        sendA.Apply(directed);sendC.Apply(directed);
        var pair=new Schedule(independent,directed,[new("A",[sendA]),new("C",[sendC])],2){WarehouseSort=true};
        var reordered=TransferRun.PreferOpenRetainer(pair,"C");
        test(reordered.FirstRetainer=="C" && pair.FirstRetainer=="A" && reordered.Visits[1].Key=="A",
            "ResumeCase keep the open retainer ahead of independent deliveries");
        var dependent=Schedule.Copy(directed);
        var takeA=new Transfer(new("A",0),new("bag",0),Item(7,10),null);
        var storeD=new Transfer(new("bag",0),new("D",0),Item(7,10),null);
        takeA.Apply(dependent);storeD.Apply(dependent);
        var relay=new Schedule(directed,dependent,[new("A",[takeA]),new("D",[storeD])],3){WarehouseSort=true};
        test(TransferRun.PreferOpenRetainer(relay,"D")==relay,
            "ResumeCase never reorder a deposit ahead of its pickup");
        var chains=Schedule.Copy(directed);
        var takeC=new Transfer(new("C",0),new("bag",0),Item(11),null);
        var storeB=new Transfer(new("bag",0),new("B",1),Item(11),null);
        foreach(var op in new[]{takeA,storeD,takeC,storeB})op.Apply(chains);
        var joined=relay with{Goal=chains,Visits=[..relay.Visits,new("C",[takeC]),new("B",[storeB])],
            Transit=new TransitBag(directed["bag"])};
        var rotated=TransferRun.PreferOpenRetainer(joined,"C");
        test(rotated.Visits.Select(v=>v.Key).SequenceEqual(["C","B","A","D"]) &&
            rotated.Transit!.Verify(rotated).Count==4,
            "ResumeCase rotate complete relays sharing the same transit slot to keep the current window");
        target["A"][0]=target["bag"][0];target["bag"][0]=null;
        var path=TransferPlanner.Build(Stores(original),new(target,[]));
        var bell=new TransferRun(path with{OnDemand=true},100,2){UsingPreview=true,Executing=true,AutoRecover=false};
        var reward=original["bag"].ToArray();
        reward[1]=Item(18,2,true);
        test(!bell.BellBagChanged(original["bag"]) && bell.BellBagChanged(reward) &&
             bell.TryRecover(100,PreviewDrift.Bell) && bell.ObservedKey=="bag",
             "bell refresh detects reward before selection even with interruption retries off");
        bell.FinishReread(102);
        var updated=bell.RefreshScope(reward,null);
        bell.BeginReplan(105);
        var rr=bell.Replan(updated,Planner.Build(Stores(updated),new Options{Routes=new(){{1,"A"}}},id=>id.ToString()));
        test(rr.OnDemand && !rr.Quick && rr.Goal["A"].Contains(Item(18,2,true)) &&
            rr.Goal["B"][0]==original["B"][0] && rr.Before["bag"][1]==Item(18,2,true),
            "bell refresh includes HQ reward in cross-sort and preserves protected cells");
        var activeBell=new TransferRun(path with{OnDemand=true},100,2){UsingPreview=true,Executing=true};
        activeBell.Sent(activeBell.Current.Moves[0],10);
        test(!activeBell.BellBagChanged(reward) && !activeBell.TryRecover(11,PreviewDrift.Bell),
            "bell refresh cannot replace an unconfirmed transfer");
        var receipt=new PreviewRead(100,2,900,original.Keys.ToHashSet());
        test(receipt.Covers(100,2,901,path) && receipt.Covers(100,2,300899,path) &&
            !receipt.Covers(100,2,300900,path) && !receipt.Covers(100,2,899,path),"reuse only recent completed preview");
        test(!receipt.Covers(99,2,901,path) && !receipt.Covers(100,3,901,path) &&
            !(receipt with {Keys=["bag","A","B","C","D"]}).Covers(100,2,901,path),
            "character, zone and every selected warehouse must be covered");
        test(path.ExpectedOpens(true,false)==1 && path.ExpectedOpens(false,false)==4 &&
            path.Visits.Single().Key=="A","one scheduled retainer without a preliminary sweep or bird visit");
        var visit=new TransferRun(path,100,2){UsingPreview=true,Executing=true};
        test(visit.VerifiedEnd("C",null) && !visit.VerifiedEnd("A",null) &&
            !visit.VerifiedEnd("A",original["A"]) && visit.VerifiedEnd("A",target["A"]) &&
            !new TransferRun(path,100,2).VerifiedEnd("C",null),
            "only untouched remote stores can be omitted from end verification");
        var actual=Schedule.Copy(original);
        actual["A"][0]=Item(8,9,true);
        test(!visit.Match(actual["bag"],actual["A"]) && visit.TryRecover(1000,visit.VisitDrift) &&
            !visit.Executing && visit.Pending==null,"detect changed retainer before any move");
        visit.BeginReread();visit.FinishReread(2000);visit.BeginReplan(3000);
        var settings=new Options{Routes=new(){{1,"A"}}};
        Plan Allocate(Dictionary<string,Stack?[]> d)=>Planner.Build(Stores(d),settings,x=>x.ToString());
        test(visit.NeedsAllocation(actual) && Refused(()=>visit.Replan(actual)),
            "changed stacks require fresh allocation before resuming");
        var changed=visit.Replan(actual,Allocate(actual));
        var replay=Schedule.Copy(actual);
        foreach(var step in changed.Visits.SelectMany(v=>v.Moves))step.Apply(replay);
        test(changed.Goal.All(p=>replay[p.Key].SequenceEqual(p.Value)) &&
            replay["A"].Contains(Item(8,9,true)) && replay["A"].Contains(Item(7,10)) &&
            !visit.Resume(changed).UsingPreview,"new HQ stack included and full reread replaces preview");
        var incomplete=Schedule.Copy(actual);incomplete.Remove("C");
        test(Refused(()=>visit.NeedsAllocation(incomplete)) &&
            Refused(()=>visit.Replan(actual,new(actual,["预览未应用，冲突"]))),"scope changes or failed allocation block continuation");
        var locked=Schedule.Copy(actual);locked["B"][0]=null;
        test(Refused(()=>visit.NeedsAllocation(locked)),"changed protection blocks automatic retargeting");
        var start=new TransferRun(path,100,2){UsingPreview=true};
        test(start.TryRecover(777,PreviewDrift.Start) && start.StartedAt==777 && !start.Executing,
            "bag drift before opening any retainer pauses for recovery");
        start.BeginReread();start.FinishReread(2000);start.BeginReplan(3000);
        var shifted=Schedule.Copy(original);shifted["bag"][1]=shifted["bag"][0];shifted["bag"][0]=null;
        test(!start.NeedsAllocation(shifted) && start.Replan(shifted).Visits[0].Moves[0].From.Slot==1,
            "position-only changes keep confirmed goals and use current source");
        var inflight=new TransferRun(path,100,2){Executing=true,UsingPreview=true};
        inflight.Sent(inflight.Current.Moves[0],1000);
        test(inflight.VisitDrift==PreviewDrift.None && !inflight.TryRecover(1001,PreviewDrift.Visit) &&
            inflight.TryRecover(11000),"pending command cannot be treated as a changed preview");
        inflight.BeginReread();inflight.FinishReread(12000);inflight.BeginReplan(13000);
        test(Refused(()=>inflight.Replan(actual,Allocate(actual))),"pending command cannot bypass inventory conservation");
        var withCargo=Schedule.Copy(original);withCargo["bag"][1]=Item(7,9,true);
        var route=TransferPlanner.Forecast(Stores(original),new(target,[]));
        var lazy=new TransferRun(route,100,2){UsingPreview=true,Executing=true};
        test(lazy.TryRecover(1,lazy.VisitDrift),"changed employee can be refreshed on demand");
        lazy.FinishReread(2);
        var observed=lazy.RefreshScope(actual["bag"],actual["A"]);
        lazy.BeginReplan(3);
        var revised=lazy.Resume(lazy.Replan(observed,Allocate(observed)));
        test(revised.UsingPreview && revised.Path.FirstRetainer=="A" &&
            revised.VerifiedEnd("B",null) && !revised.VerifiedEnd("A",null) &&
            revised.Path.Before["A"][0]==Item(8,9,true),"only changed employee refreshed, others retain preview status");
        var tour=new RetainerTour(1,100,2,[],["A"],["A"]);
        tour.Step(100,new(List:true),[new("A","one",0),new("B","two",1)]);
        tour.Step(600,new(Active:"A",Menu:true));
        var roster=new Dictionary<string,string>{{"A","one"},{"B","two"}};
        test(!tour.Rebind(700,["B"],roster) && !tour.Rebind(700,["A","X"],roster) &&
            tour.Rebind(700,["A","B","A"],roster) && tour.Phase==TourPhase.Inventory &&
            tour.Queue.Select(r=>r.Key).SequenceEqual(["A","B","A"]) && tour.ReadCount==0,
            "keep current retainer open only if fresh route starts there and all ids are known");
        var prior=Schedule.Copy(original);
        prior["C"][0]=Item(9);
        var twoGoals=Schedule.Copy(target);
        twoGoals["D"][0]=Item(9);
        var multi=TransferPlanner.Forecast(Stores(prior),new(twoGoals,[]));
        var running=new TransferRun(multi,100,2){UsingPreview=true,Executing=true};
        var first=running.Current;
        foreach(var move in first.Moves){running.Sent(move,10);running.Confirm(20);}
        running.Visit++;running.Index=0;
        var second=running.Current.Key;
        var seen=running.Expected[second].ToArray();seen[1]=Item(8,9,true);
        test(running.TryRecover(30,running.VisitDrift),"pause at second warehouse after successful first visit");
        running.FinishReread(40);
        var remaining=running.RefreshScope(running.Expected["bag"],seen);
        running.BeginReplan(50);
        var resumed=running.Resume(running.Replan(remaining,Allocate(remaining)));
        test(resumed.TotalConfirmed==first.Moves.Count && resumed.OriginalBag==multi.Before["bag"] &&
            resumed.Path.Before[first.Key].SequenceEqual(running.Expected[first.Key]) &&
            resumed.Path.Before[second].SequenceEqual(seen) &&
            resumed.Path.Before["bag"].SequenceEqual(running.Expected["bag"]),
            "replanning preserves previous transfers, cargo in bag and initial protected quantities");
        settings.Rules[7]=new Rule(Front:true);
        var newGoal=Planner.Build(Stores(withCargo),settings,id=>id.ToString(),originalBag:original["bag"]);
        test(newGoal.Result["bag"].OfType<Stack>().SequenceEqual([Item(7,10)]) &&
            newGoal.Result["A"].Contains(Item(7,9,true)),"temporary HQ cargo never inflates keep-existing quantity");
    }
}
