using CrossSort;
using Stack=CrossSort.Stack;

internal static class MergeTests
{
    internal static void Run(Action<bool,string> check)
    {
        static Stack X(uint id,int n,bool hq=false)=>new(id,hq,n,99,1);
        static Store S(string key,params Stack?[] cells)=>new(key,key,cells,default);
        static string Name(uint id)=>id.ToString();
        static Schedule Verify(List<Store> scope,Dictionary<MergeKey,string> picks,Options? rules=null,
            SupplyTree? tree=null,int[]? marks=null)
        {
            var p=MergePlanner.Build(scope,picks,rules??new(),tree??new(),marks??[],Name);
            var path=TransferPlanner.Forecast(scope,p);
            var merge=path.Merge??throw new Exception("missing merge path");
            var report=new SpaceBreakdown(scope,p);
            if(scope.Sum(s=>report.FreeChange(s.Key))!=merge.Savings.Values.Sum() ||
               picks.Keys.Any(key=>report.Saved(key)!=merge.Savings.GetValueOrDefault(key) ||
                   scope.Sum(s=>report.Quantity(key,s.Key).Before)!=scope.Sum(s=>report.Quantity(key,s.Key).After)))
                throw new Exception("space report mismatch");
            var state=Schedule.Copy(path.Before);
            foreach(var visit in path.Visits)
            foreach(var step in visit.Moves)
            {
                var key=new MergeKey(step.Item.Id,step.Item.Hq);
                if(!picks.TryGetValue(key,out var want) || want!="auto" && want!=merge.Targets[key] ||
                   step.To.Key!="bag" && step.To.Key!=merge.Targets[key] ||
                   step.Remote!=null && step.Remote!=visit.Key || step.Other!=null && !step.Merging ||
                   step.Split>0 && Array.IndexOf(state["bag"],null)!=step.To.Slot)
                    throw new Exception("merge scope, split or destination mismatch");
                step.Apply(state);
            }
            if(state.Any(pair=>!pair.Value.SequenceEqual(p.Result[pair.Key])) ||
               merge.Savings.Values.Any(n=>n<=0) || merge.Savings.Values.Sum()!=
               state.Values.Sum(a=>a.Count(x=>x==null))-path.Before.Values.Sum(a=>a.Count(x=>x==null)))
                throw new Exception("merge estimate mismatch");
            return path;
        }
        var a=new MergeKey(1,false);
        var b=new MergeKey(2,true);
        Dictionary<MergeKey,string> one=new(){{a,"A"}};
        List<Store> mix=[S("bag",X(1,12),X(1,3,true),null,null),S("A",X(1,40),X(2,7,true),X(7,4)),
            S("B",X(1,5),X(7,3),X(1,99)),S("bird",X(2,25,true),X(2,4))];
        var picks=new Dictionary<MergeKey,string>();
        check(!MergeSelection.Assign(picks,"bird") && picks.Count==0 &&
            MergeSelection.CommonTarget(picks,"auto")=="auto","merge header never auto-checks an empty selection");
        check(MergeSelection.Assign(picks,"A",a) && picks.Count==1 && picks[a]=="A" &&
            !picks.ContainsKey(new(1,true)) && !MergeSelection.Assign(picks,"A",a),
            "merge cell selects only the requested quality and repeat clicks keep it checked");
        check(MergeSelection.Assign(picks,"bird",b) && MergeSelection.CommonTarget(picks,"auto")==null &&
            picks[a]=="A","merge cell supports mixed destinations without changing other rows");
        var combined=Verify(mix,picks);
        check(!MergeSelection.Assign(picks,"bag",a) && !MergeSelection.Assign(picks,"bag") &&
            picks[a]=="A" && picks[b]=="bird","merge selection leaves bag column read-only");
        check(MergeSelection.Assign(picks,"bird") && picks.Count==2 && picks[a]=="bird" && picks[b]=="bird" &&
            MergeSelection.CommonTarget(picks,"auto")=="bird" && !picks.ContainsKey(new(7,false)),
            "merge header retargets every checked key including hidden rows without selecting others");
        var bulk=Verify([mix[0],mix[1],mix[2],S("bird",X(2,25,true),X(2,4),null)],picks);
        check(bulk.Goal["bird"][2]==X(1,57) && bulk.Goal["bird"][0]==X(2,32,true) &&
            bulk.Goal["B"][1]==X(7,3) && bulk.Goal["A"][2]==X(7,4),
            "merge header moves checked rows to empty and occupied bird cells only");
        check(MergeSelection.Assign(picks,"A") && MergeSelection.Assign(picks,"bird",b) &&
            picks.Count==2 && picks[a]=="A" && picks[b]=="bird" &&
            Verify(mix,picks).Goal["A"][0]==X(1,57),"merge cell overrides a bulk assignment without duplicating a row");
        check(MergeSelection.Assign(picks,"auto") && MergeSelection.CommonTarget(picks,"A")=="auto",
            "merge selection can return to automatic routing");
        check(combined.Goal["A"][0]==X(1,57) && combined.Goal["bird"][0]==X(2,32,true) &&
            combined.Goal["B"][2]==X(1,99) && combined.Goal["bag"][1]==X(1,3,true) &&
            combined.Goal["A"][2]==X(7,4) && combined.Goal["B"][1]==X(7,3) &&
            combined.Merge!.Savings.Values.Sum()==3,"merge selection by ID and quality to separate destinations without repacking");
        var report=new SpaceBreakdown(mix,new(combined.Goal,[]){Merge=combined.Merge});
        check(report.Quantity(a,"A").Display=="40 → 57" && report.Quantity(a,"B").Display=="104 → 99" &&
            report.Quantity(a,"bag").Display=="12 → 0" && report.Quantity(a,"bird").Display=="—" &&
            report.Quantity(new(1,true),"bag").Display=="3","space columns separate qualities and include untouched full stacks");
        check(report.Quantity(b,"bird").Display=="25 → 32" && report.Quantity(b,"bag").Display=="—" &&
            report.FreeChange("A")==1 && report.FreeChange("bird")==0 && report.FreeChange("B")==1 &&
            report.FreeChange("bag")==1 && report.Saved(a)==2 && report.Saved(b)==1,
            "space breakdown ignores transit and distinguishes unit counts from freed slots");
        var local=Verify([S("bag",X(9,3)),S("A",X(1,11),X(1,33))],one);
        check(local.Count==1 && local.Goal["A"][1]==X(1,44),"local merge into occupied slot with full bag and retainer");
        List<Store> four=[S("bag",X(1,10),null,null),S("A",X(1,12)),S("B",X(1,13)),S("C",X(1,14)),
            S("D",X(1,15)),S("bird",[null])];
        var trial=MergePlanner.Build(four,new Dictionary<MergeKey,string>{{a,"bird"}},new(),new(),[],Name);
        var wide=new SpaceBreakdown(four,trial);
        check(four.Select(s=>wide.Quantity(a,s.Key).Display).SequenceEqual(
            ["10 → 0","12 → 0","13 → 0","14 → 0","15 → 0","0 → 64"]) &&
            trial.Merge!.Targets[a]=="bird" && wide.Saved(a)==4 && wide.FreeChange("bird")==-1,
            "space columns show four retainers and a previously empty bird destination");
        var sameScope=new List<Store>{S("bag",X(9,3)),S("A",X(1,11),X(1,33))};
        var localView=new SpaceBreakdown(sameScope,new(local.Goal,[]){Merge=local.Merge});
        check(localView.Quantity(a,"A").Display=="44" && localView.FreeChange("A")==1 &&
            localView.Saved(a)==1 && localView.Source.Merge!.Targets[a]=="A",
            "same-store merge shows target and savings even when total is unchanged");
        var bag=Verify([S("bag",X(1,40),X(4,3),X(1,21))],new(){{a,"auto"}});
        check(bag.Count==1 && bag.Goal["bag"][0]==X(1,61),"auto merge within bag");
        List<Store> full=[S("bag",X(1,7),null),S("A",X(9,2)),S("B",X(1,19))];
        check(Verify(full,one).Count==0 && Verify(full,new(){{a,"auto"}}).Goal["B"][0]==X(1,26),
            "full explicit destination never spills into another warehouse");
        check(Verify(mix,one,new(){Strict=["A"]}).Count==0,"merge honors strict scope");
        var blocked=MergePlanner.Build(full,one,new(),new(),[],Name);
        var blockedView=new SpaceBreakdown(full,blocked);
        check(blocked.Merge!.Skipped.ContainsKey(a) && !blocked.Merge.Targets.ContainsKey(a) &&
            blockedView.Saved(a)==0 && blockedView.Quantity(a,"B").Display=="19",
            "blocked rows provide inline reason with no fictitious transfer");
        var opt=new Options();
        opt.SetNoBag(1,true,"B");
        check(Verify(mix,new(){{a,"auto"}},opt).Goal["B"][0]==X(1,57),"automatic merge honors persistent item preference");
        var keep=new Options{Rules={{1,new Rule(4,Quality.NqOnly)}}};
        var protectedBag=Verify(mix,one,keep);
        var protectedReport=new SpaceBreakdown(mix,new(protectedBag.Goal,[]){Merge=protectedBag.Merge});
        check(protectedReport.Quantity(a,"bag").Display=="12 → 4" && protectedReport.FreeChange("bag")==0 &&
            protectedReport.Quantity(a,"A").Display=="40 → 53" && protectedReport.Saved(a)==1,
            "space preview includes partial bag reservation");
        check(protectedBag.Goal["bag"][0]==X(1,4) && protectedBag.Goal["A"][0]==X(1,53),
            "only excess moved from reserved stack");
        check(Verify(mix,one,new(){Rules={{1,new Rule(4,Pin:0)}}}).Goal["bag"][0]==X(1,12) &&
              Verify(mix,one,marks:[0]).Goal["bag"][0]==X(1,12) &&
              Verify(mix,one,tree:new(){Needs={{1,15}}}).Goal["bag"][0]==X(1,12),
              "pinned, marked and crafting quantities protected");
        check(Verify([S("bag",X(1,9),null),S("A",X(1,11) with{Locked=true})],one).Count==0,
            "locked stack cannot be merge receiver");
        var cap=Verify([S("bag",null,null),S("A",X(1,60),X(1,60)),S("B",X(1,60))],one);
        check(cap.Goal["A"].Select(x=>x!.Count).Order().SequenceEqual([81,99]),"partial split respects maximum");
        check(Verify([S("bag",[null]),S("A",X(1,60),X(1,60)),S("B",X(1,60))],one).Count==0,
            "missing split scratch rolls back provisional moves");
        var compact=Verify([S("bag",null,null),S("B",X(1,12),X(2,3,true)),S("A",X(1,10),X(2,6,true))],
            new(){{a,"A"},{b,"A"}});
        check(compact.Visits.Select(x=>x.Key).SequenceEqual(["B","A"]),"group independent pickups and deposits");
        var job=new TransferRun(combined,1,2){UsingPreview=true};
        check(job.TryRecover(10,PreviewDrift.Start),"on-demand merge can recover stale preview");
        job.BeginReread();job.FinishReread(20);
        var actual=job.RefreshScope([X(1,9),X(1,3,true),null,null],null);
        job.BeginReplan(30);
        var scope=actual.Select(p=>S(p.Key,p.Value)).ToList();
        var revised=job.Replan(actual,MergePlanner.Build(scope,combined.Merge!.Targets,new(),new(),[],Name));
        check(revised.Merge!=null && revised.Goal["A"][0]==X(1,54) && revised.Goal["bird"][0]==X(2,32,true),
            "drift replans only approved merges");
        bool refused=false;
        try{job.Replan(actual,MergePlanner.Build(scope,new Dictionary<MergeKey,string>{{a,"B"}},new(),new(),[],Name));}
        catch(InvalidOperationException){refused=true;}
        check(refused,"recovery rejects changed destination");
        refused=false;
        try{job.Replan(actual,new Plan(actual,[]));}
        catch(InvalidOperationException){refused=true;}
        check(refused,"recovery cannot fall back to automatic sorting");
        var partial=Verify(mix,new(){{a,"A"},{b,"bird"}},new(){Strict=["A"]});
        check(partial.Merge!.Targets.Count==1 && partial.Goal["bird"][0]==X(2,32,true) &&
            partial.Goal["bag"][0]==X(1,12),"skip blocked selection while merging valid rows");
        var transit=MergePlanner.Resume([S("bag",X(1,33),null),S("A",[null])],local.Merge!,new(),Name);
        check(transit.Result["A"][0]==X(1,33),"finish in-transit stack even when prior moves already freed space");
        var random=new Random(6577);
        for(int n=0;n<400;n++)
        {
            var inventory=new[]{"bag","A","B","bird"}.Select(k=>S(k,Enumerable.Range(0,12).Select(_=>
                random.Next(5)==0?null:X((uint)random.Next(1,5),random.Next(1,100),random.Next(2)==0)
                    with{Locked=random.Next(9)==0}).ToArray())).ToList();
            Verify(inventory,new(){{a,n%2==0?"auto":"A"},{b,"bird"},{new(3,false),"B"},{new(4,true),"auto"}},
                new(){Rules={{1,new Rule(n%50,Quality.NqOnly)}}});
        }
        check(true,"400 randomized merge trials with scratch, replay, locks, quality and savings checks");
    }
}
