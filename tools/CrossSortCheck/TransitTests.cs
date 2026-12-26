using CrossSort;
using Newtonsoft.Json;
using Stack=CrossSort.Stack;

internal static class TransitTests
{
    internal static void Run(Action<bool,string> check)
    {
        static Stack X(uint id,int group=1,int count=1,bool hq=false)=>new(id,hq,count,99,group);
        static Store S(string key,params Stack?[] cells)=>new(key,key,cells,default);
        static string Name(uint id)=>id.ToString();
        static bool Refused(Action act)
        {
            try{act();return false;}catch(InvalidOperationException){return true;}
        }
        static void Replay(Schedule s)
        {
            var state=Schedule.Copy(s.Before);
            if(s.Transit==null || s.Quick || s.HasDeposits)throw new Exception("unprotected run");
            foreach(var visit in s.Visits)
            foreach(var m in visit.Moves)
            {
                if(m.From.Key=="bag" && s.Goal["bag"][m.From.Slot]!=null ||
                   m.To.Key=="bag" && s.Goal["bag"][m.To.Slot]!=null)
                    throw new Exception("used protected slot");
                m.Apply(state);
                s.Transit.Check(state["bag"]);
            }
            if(s.Goal.Any(p=>!state[p.Key].SequenceEqual(p.Value)))throw new Exception("transit replay mismatch");
        }

        var prefs=new Options{TransitOnly=true,QuickByDefault=true,Routes={{1,"A"},{2,"B"},{3,"bag"}}};
        prefs.SetDestinations(3,["bag","B"]);
        prefs.KeepInBag(10,new(99,Quality.HqFirst,true,true,0));
        prefs.SetNoBag(40,true,"A");
        prefs.Handy.Add(11);
        prefs.Targets[12]=new(500,99);
        var bag=S("bag",X(40),null,X(10,1,7),null,X(10,1,7,true),null,X(70) with{Locked=true},null);
        var snapshot=bag.Slots.ToArray();
        List<Store> source=[bag,S("A",X(30,3),null,X(11),X(20,2),null),
                                S("B",X(10,1,7),X(10,1,7,true),X(40),null,X(21,2))];
        var p=Planner.Build(source,prefs,Name);
        var path=TransferPlanner.Forecast(source,p);
        Replay(path);
        check(p.Transit!=null && p.Warnings.Count==0 && path.OnDemand && path.Count>0 &&
            path.MinimumFree<4 && bag.Slots.SequenceEqual(snapshot) && path.Goal["bag"].SequenceEqual(snapshot) &&
            path.Goal["A"].SequenceEqual([X(10,1,7,true),X(10,1,7),X(11),X(40),null]) &&
            path.Goal["B"].SequenceEqual([X(20,2),X(21,2),X(30,3),null,null]),
            "transit keeps identical NQ and HQ bag stacks untouched and packs only selected retainers");
        check(prefs.Rules[10].Pin==0 && prefs.Handy.Contains(11) && prefs.Targets.Count==1 &&
            prefs.Destinations(3).SequenceEqual(["bag","B"]) && prefs.QuickByDefault &&
            JsonConvert.DeserializeObject<Options>(JsonConvert.SerializeObject(prefs))!.TransitOnly &&
            !JsonConvert.DeserializeObject<Options>("{}")!.TransitOnly,
            "transit persists without changing existing profiles, destinations, refill or quick defaults");
        check(Planner.Build([bag],prefs,Name).Warnings.Single().StartsWith("预览未应用") &&
            Deposits.Build(source,prefs,Name,[],new Dictionary<Cell,Stack>(),quick:true).Inbound==null,
            "transit rejects an empty scope and bag-only deposit operations");
        var full=S("bag",X(10),X(20,2));
        List<Store> swap=[full,S("A",X(20,2)),S("B",X(10))];
        check(Refused(()=>TransferPlanner.Forecast(swap,Planner.Build(swap,prefs,Name))),
            "transit full bag cannot donate its exact matching stacks to unblock a cycle");
        swap[0]=S("bag",X(10),null,X(20,2),null);
        var cycle=TransferPlanner.Forecast(swap,Planner.Build(swap,prefs,Name));
        Replay(cycle);
        check(cycle.MinimumFree==0 && cycle.Goal["A"][0]==X(10) && cycle.Goal["B"][0]==X(20,2),
            "transit swaps two full retainers with two available holes");
        List<Store> local=[full,S("A",X(11),null,X(10))];
        var packed=TransferPlanner.Build(local,Planner.Build(local,prefs,Name));
        Replay(packed);
        check(packed.Count>0 && packed.Visits.SelectMany(v=>v.Moves).All(m=>m.From.Key=="A" && m.To.Key=="A"),
            "transit local packing still works with no bag space");
        List<Store> together=[full,S("A",X(10,1,6),X(11),X(10,1,5),X(10,1,3))];
        var localOnly=TransferPlanner.Forecast(together,Planner.Build(together,prefs,Name));
        Replay(localOnly);
        check(localOnly.Visits.Count==1 && localOnly.Count==2 && localOnly.Visits[0].Moves.All(m=>m.Merging) &&
            localOnly.Goal["A"].SequenceEqual([X(10,1,14),X(11),null,null]),
            "transit combines partial stacks in a full retainer without a single free bag slot");
        List<Store> mixedScope=[bag,S("A",X(10,1,8),X(10,1,4),X(20,2)),S("B",X(11),null,null)];
        var mixedPath=TransferPlanner.Forecast(mixedScope,Planner.Build(mixedScope,prefs,Name));
        Replay(mixedPath);
        check(mixedPath.Visits.First(v=>v.Key=="A").Moves[0].Merging &&
            mixedPath.Goal["A"].SequenceEqual([X(10,1,12),X(11),null]) && mixedPath.Goal["B"][0]==X(20,2),
            "transit combines a local merge with the first planned warehouse visit");
        var strict=new Options{TransitOnly=true,Strict=["A"],Routes={{1,"bag"}}};
        var unplaced=Planner.Build([bag,S("A",X(80),null)],strict,Name);
        check(unplaced.Warnings[0].StartsWith("预览未应用") && unplaced.Result["bag"].SequenceEqual(snapshot),
            "transit cannot spill items into the bag when selected stores are strict");
        var unique=X(90) with{Unique=true};
        List<Store> copies=[S("bag",null,unique,null),S("B",null,unique),S("A",null,null)];
        var duplicates=TransferPlanner.Build(copies,Planner.Build(copies,prefs,Name));
        Replay(duplicates);
        check(duplicates.Goal["B"][0]==unique && duplicates.Goal["A"].All(x=>x==null),
            "transit retains duplicate unique items at their owning warehouses");
        var birdRules=new Options{TransitOnly=true,Routes={{1,"A"},{2,"bird"}}};
        List<Store> saddle=[bag,S("A",X(20,2),null),S("bird",null,X(10))];
        var bird=TransferPlanner.Forecast(saddle,Planner.Build(saddle,birdRules,Name));
        Replay(bird);
        check(bird.Goal["bird"][0]==X(20,2) && bird.Goal["A"][0]==X(10),
            "transit honors an explicitly included saddlebag");
        var partial=X(10,1,7);
        List<Store> halves=[bag,S("A",partial,null),S("B",partial,null)];
        var merge=MergePlanner.Build(halves,new Dictionary<MergeKey,string>{{new(10,false),"A"}},prefs,new(),[],Name);
        var merged=TransferPlanner.Forecast(halves,merge);
        Replay(merged);
        var analysis=SpaceAnalysis.Analyze(halves,merge).Single();
        check(merged.Goal["A"][0]==X(10,1,14) && analysis.Before==2 && analysis.After==1 && analysis.Saved==1,
            "transit merge and capacity analysis ignore identical protected partial stacks");
        check(Refused(()=>path.Transit!.Guard(new(new("bag",2),new("A",0),partial,null))) &&
              Refused(()=>path.Transit!.Guard(new(new("A",0),new("bag",2),partial,partial))) &&
              Refused(()=>TransferPlanner.Forecast(source,p with{Result=new(p.Result){["bag"]=new Stack?[8]}})),
            "transit guards both endpoints and rejects a changed final layout");

        // A newly visited retainer differs from cache after the first pickup.
        List<Store> original=[S("bag",X(10),null,null,null),S("A",X(20,2),null),S("B",null,null)];
        var start=TransferPlanner.Forecast(original,Planner.Build(original,prefs,Name));
        var job=new TransferRun(start,1,1){Executing=true,UsingPreview=true};
        var pickup=job.Current.Moves.Single();
        job.Sent(pickup,0);job.Confirm(400);job.Visit++;job.Index=0;
        var live=Schedule.Copy(job.Expected);
        live["bag"][3]=X(20,2); // a new, identical venture reward, not cargo
        live["B"][1]=X(11);
        if(!job.TryRecover(1000,PreviewDrift.Visit))throw new Exception("no visit refresh");
        job.FinishReread(2000);job.BeginReplan(2800);
        if(!job.NeedsAllocation(live))throw new Exception("no reallocation");
        var scope=live.Select(e=>S(e.Key,e.Value)).ToList();
        var allocation=Planner.Build(scope,prefs,Name,transit:job.TransitFor(live["bag"]));
        var continued=job.Replan(live,allocation);
        Replay(continued);
        check(continued.Goal["bag"].SequenceEqual([X(10),null,null,X(20,2)]) &&
            continued.Goal["A"][0]==X(11) && continued.Goal["B"][0]==X(20,2),
            "transit on-demand replan delivers previous cargo and protects a new identical reward");
        check(Refused(()=>job.Replan(live,Planner.Build(scope,prefs,Name))) &&
              Refused(()=>job.TransitFor([X(10),null,null,null])) &&
              Refused(()=>job.TransitFor([null,X(20,2),X(10),null])),
            "transit refuses lost cargo, moved original items or an incorrectly reset baseline");

        var stalled=new TransferRun(start,1,1){Executing=true,UsingPreview=true};
        stalled.Sent(pickup,0);
        if(!stalled.TryRecover(9100))throw new Exception("no recovery");
        stalled.BeginReread();stalled.FinishReread(10000);stalled.BeginReplan(11000);
        var resumed=stalled.Replan(Schedule.Copy(stalled.Expected));
        Replay(resumed);
        check(resumed.Count==1 && resumed.Goal["bag"].SequenceEqual(original[0].Slots) &&
              resumed.Visits[0].Moves.Single().From.Key=="bag",
            "transit timeout keeps the original reservation and resumes a confirmed pickup without repeating it");

        var options=new Options{TransitOnly=true,Routes={{1,"A"},{2,"B"},{3,"C"},{4,"D"}}};
        var random=new Random(329);
        var mixed=Enumerable.Range(0,700).Select(i=>X((uint)i+1000,i/175+1)).ToArray();
        random.Shuffle(mixed);
        var carry=new Stack?[140];
        for(int i=0;i<111;i++)carry[i]=mixed[i];
        random.Shuffle(carry);
        List<Store> four=[S("bag",carry)];
        foreach(var (name,offset) in new[]{("A",0),("B",175),("C",350),("D",525)})
            four.Add((S(name,mixed[offset..(offset+175)]) with{Cached=true}).ForPreview(x=>x));
        var fourPath=TransferPlanner.Forecast(four,Planner.Build(four,options,Name));
        Replay(fourPath);
        check(fourPath.Goal["bag"].SequenceEqual(carry) && fourPath.MinimumFree>=0 &&
            four.Skip(1).SelectMany(s=>fourPath.Goal[s.Key]).Select(x=>x!.Id)
                .SequenceEqual(Enumerable.Range(1000,700).Select(i=>(uint)i)),
            "transit four full cached retainers redistribute 700 stacks then sort all pages, leaving 111 bag stacks intact");
        var bell=new TransferRun(start,1,1){Executing=true,UsingPreview=true};
        if(!bell.TryRecover(1,PreviewDrift.Bell))throw new Exception("bell refresh failed");
        bell.FinishReread(2000);
        var afterPoll=bell.RefreshScope([X(10,1,5),X(20,2),null,null],null);
        bell.BeginReplan(2010);
        var pollPlan=Planner.Build(original.Select(s=>s with{Slots=afterPoll[s.Key]}).ToList(),
            prefs,Name,transit:bell.TransitFor(afterPoll["bag"]));
        var afterBell=bell.Replan(afterPoll,pollPlan);
        Replay(afterBell);
        check(afterBell.Goal["bag"].SequenceEqual(afterPoll["bag"]) && afterBell.Goal["B"][0]==X(20,2),
            "transit waits for bell polling and protects all rewards before the first move");
        List<Store> split=[bag,S("A",X(10,1,82),null),S("B",X(10,1,50),null)];
        var splitPath=TransferPlanner.Forecast(split,Planner.Build(split,prefs,Name));
        Replay(splitPath);
        check(splitPath.Visits.SelectMany(v=>v.Moves).Any(m=>m.Split>0) &&
            splitPath.Goal["A"].SequenceEqual([X(10,1,99),X(10,1,33)]) && splitPath.Goal["bag"].SequenceEqual(snapshot),
            "transit splits and merges only warehouse quantities even when the same kind exists in the bag");
    }
}
