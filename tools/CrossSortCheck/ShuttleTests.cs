using CrossSort;
using Stack=CrossSort.Stack;

internal static class ShuttleTests
{
    public static void Run(Action<bool,string> test)
    {
        static Stack X(int id,int group,int count=1)=>new((uint)id,false,count,99,group);
        static Store S(string key,params Stack?[] cells)=>new(key,key,cells,default);
        var options=new Options{TransitOnly=true,Routes={{1,"A"},{2,"B"},{3,"C"},{4,"D"}}};
        static Stack?[] Load(int start,int n,int group,int count=1)=>Enumerable.Range(start,n)
            .Select(i=>X(i,group,count)).ToArray();
        Schedule? Try(string name,int holes,params Store[] stores)
        {
            var bag=new Stack?[140];
            for(int i=holes;i<bag.Length;i++)bag[i]=X(i,2);
            List<Store> scope=[S("bag",bag),..stores];
            var plan=Planner.Build(scope,options,id=>id.ToString());
            if(plan.Transit==null)throw new Exception(string.Join(",",plan.Warnings));
            Schedule path;
            var timer=System.Diagnostics.Stopwatch.StartNew();
            try{path=TransferPlanner.Forecast(scope,plan);}
            catch(InvalidOperationException ex) when(name=="blocked" && ex.Message.Contains("分批中转")){return null;}
            var replay=Schedule.Copy(path.Before);
            foreach(var v in path.Visits)
            foreach(var m in v.Moves)
            {
                if(m.Remote!=null && m.Remote!=v.Key)throw new Exception("wrong transfer window");
                plan.Transit.Guard(m);m.Apply(replay);
            }
            if(plan.Result.Any(p=>!replay[p.Key].SequenceEqual(p.Value)) || !bag.SequenceEqual(replay["bag"]))
                throw new Exception("wrong final warehouse or bag");
            if(name!="random")Console.WriteLine($"Shuttle {name}: {path.RetainerVisits} opens, min free {path.MinimumFree}, {path.Count} moves, {timer.ElapsedMilliseconds} ms. "+
                string.Join(" ",path.Visits.Take(10).Select(v=>$"{v.Key}+{v.Moves.Count(m=>m.From.Key==v.Key && m.To.Key=="bag")}-{v.Moves.Count(m=>m.To.Key==v.Key && m.From.Key=="bag")}")));
            return path;
        }
        var one=Try("one-way",5,S("A",Load(1,17,2)),S("B",new Stack?[17]));
        var swap=Try("full swap",5,S("A",Load(1,12,2)),S("B",Load(21,12,1)));
        var mixed=Enumerable.Range(0,700).Select(i=>X(i+1,i/175+1)).ToArray();
        new Random(329).Shuffle(mixed);
        var four=Try("4 full",5,S("A",mixed[..175]),S("B",mixed[175..350]),S("C",mixed[350..525]),S("D",mixed[525..]));
        var partial=Try("partial",5,S("A",Load(1,12,2,40)),S("C",Load(1,12,2,31)),S("B",new Stack?[12]));
        var split=Try("split",5,S("A",Load(1,12,2,65)),S("B",Load(1,12,2,60).Concat(new Stack?[12]).ToArray()));
        var tiny=Try("1 hole merge",1,S("A",X(1,2,40)),S("C",X(1,2,31)),S("B",new Stack?[1]));
        test(one is {RetainerVisits:8,MinimumFree:0,PickupVisits:4} && one.Visits.Where(v=>v.Key=="A")
            .Select(v=>v.Moves.Count(m=>m.To.Key=="bag")).SequenceEqual([5,5,5,2]),
            "five holes carry seventeen stacks in four loads, with no premature return");
        var job=new TransferRun(one!,1,1){Executing=true,UsingPreview=true};
        foreach(var m in job.Current.Moves){job.Sent(m,100);job.Confirm(600);}
        job.Visit++;job.Index=0;
        if(!job.TryRecover(1100,PreviewDrift.Visit))throw new Exception("handoff refresh failed");
        job.FinishReread(2000);
        var changed=job.Expected["B"].ToArray();changed[8]=X(600,1);
        var observed=job.RefreshScope(job.Expected["bag"],changed);
        job.BeginReplan(2100);
        var replacement=Planner.Build(observed.Select(p=>S(p.Key,p.Value)).ToList(),options,id=>id.ToString(),
            transit:job.TransitFor(observed["bag"]));
        var rest=job.Replan(observed,replacement);
        test(rest.FirstRetainer=="B" && rest.Visits[0].Moves.First().From.Key=="bag" &&
            rest.Goal["bag"].SequenceEqual(one!.Before["bag"]) && rest.Goal["A"][0]==X(600,1) &&
            rest.Goal["B"].SequenceEqual(Load(1,17,2)) && TransferTests.ReplayTime(rest,true,5)>0,
            "on-demand replan with five in-flight stacks delivers before withdrawing and keeps the original reservation");
        test(swap is {RetainerVisits:<=7} && swap.Visits[0].Moves.Count(m=>m.To.Key=="bag")==4 &&
            swap.Visits[1].Moves.Any(m=>m.From.Key=="bag") && swap.Visits[1].Moves.Any(m=>m.To.Key=="bag"),
            "full swap leaves a hole to start, then combines deliveries and pickups");
        test(four is {RetainerVisits:<=130} && four.RetainerVisits<four.PreviousRetainerVisits &&
            four.Goal["A"].SequenceEqual(Load(1,175,1)) && four.Goal["D"].SequenceEqual(Load(526,175,4)),
            "five holes can repack four full retainers and reduce repeated visits");
        test(partial!=null && partial.Goal["B"].SequenceEqual(Load(1,12,2,71)) &&
            tiny is {RetainerVisits:4} && tiny.Goal["B"][0]==X(1,2,71),
            "multiple donors fill destination partial stacks in successive visits, even with one hole");
        test(split is {RetainerVisits:<=8} && split.Visits.Sum(v=>v.Moves.Count(m=>m.Split>0))==12,
            "split deliveries budget scratch space only where needed");
        var random=new Random(515);
        int success=0;
        for(int t=0;t<60;t++)
        {
            var slots=Enumerable.Range(0,72).Select(i=>{
                var id=random.Next(1,37);
                return X(id,1+(id-1)%4,random.Next(1,100)) with{Hq=random.Next(4)==0};
            }).ToArray();
            if(Try("random",5,S("A",slots[..18]),S("B",slots[18..36]),S("C",slots[36..54]),S("D",slots[54..]))!=null)success++;
        }
        test(success==60,"sixty mixed four-retainer shuttle plans replay against five holes, both qualities and partials");
        test(TransferTests.ReplayTime(four!,true,5)>0 && TransferTests.ReplayTime(split!,false)>0,
            "limited shuttles verify every withdrawal, delivery and split during both fast and sequential execution");
        var origin=S("bag",X(1,2),null,null,null,null,null);
        List<Store> fullScope=[origin,S("A",Load(1,17,2)),S("B",new Stack?[17])];
        var fullRules=new Options{Routes={{2,"B"}}};
        fullRules.KeepInBag(1,new(1,Pin:0));
        var allocation=Planner.Build(fullScope,fullRules,id=>id.ToString());
        var full=TransferPlanner.Forecast(fullScope,allocation);
        test(full.Transit==null && full.WarehouseSort && full.PickupVisits==4 && full.RetainerVisits==8 &&
            full.Goal["bag"].SequenceEqual(origin.Slots) && full.Visits.SelectMany(v=>v.Moves)
                .All(m=>m.From!=new Cell("bag",0) && m.To!=new Cell("bag",0)) &&
            TransferTests.ReplayTime(full,true,3)>0,"full sort also batches five at a time without borrowing a pinned matching stack");
        var blocked=Try("blocked",1,S("A",X(20,2)),S("B",X(21,1)));
        test(blocked==null,"one hole never authorizes an impossible full-to-full exchange");
    }
}
