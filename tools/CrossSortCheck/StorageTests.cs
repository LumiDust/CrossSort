using CrossSort;
using Newtonsoft.Json;
using Stack=CrossSort.Stack;

internal static class StorageTests
{
    internal static void Run(Action<bool,string> check)
    {
        static Stack X(uint id,int n=1,bool hq=false,int group=1)=>new(id,hq,n,99,group);
        static Store S(string key,params Stack?[] cells)=>new(key,key,cells,default);
        static Plan Quick(List<Store> scope,Options options,DepositPick[]? picks=null,Dictionary<uint,List<Formula>>? recipes=null)
            =>Deposits.Build(scope,options,id=>id.ToString(),picks??[],new Dictionary<Cell,Stack>(),recipes:recipes,quick:true);
        static Schedule Verify(List<Store> stores,Plan plan)
        {
            var s=TransferPlanner.Forecast(stores,plan);
            if(!s.Quick)throw new Exception("missing quick plan "+string.Join(", ",plan.Warnings));
            var state=Schedule.Copy(s.Before);
            foreach(var visit in s.Visits)
            foreach(var move in visit.Moves)
            {
                if(move.From.Key!="bag" || move.To.Key!=visit.Key && move.Split==0 ||
                    move.Other!=null && !move.Merging)throw new Exception("unrelated move");
                move.Apply(state);
            }
            if(state.Any(p=>!p.Value.SequenceEqual(plan.Result[p.Key])))throw new Exception("replay mismatch");
            return s;
        }

        var o=JsonConvert.DeserializeObject<Options>("{\"Routes\":{\"1\":\"A\"}}")!;
        o.Normalize();
        check(o.Destinations(1).SequenceEqual(["A"]) && !o.FastSort && o.BatchWidth==3 && o.AutoRecover &&
            !o.QuickByDefault && o.BellShortcuts,"v1 single route and default preferences");
        o.SetDestinations(1,["A","B","bird","B"]);
        o.SetPrimary(1,"B");
        check(o.Destinations(1).SequenceEqual(["B","A","bird"]),"promote backup without duplicates");
        o.FastSort=true;o.BatchWidth=2;o.AutoRecover=false;o.BellShortcuts=false;o.QuickByDefault=true;o.OpenOnLogin=false;o.RouteModes[1]=RouteMode.FewMoves;
        var loaded=JsonConvert.DeserializeObject<Options>(JsonConvert.SerializeObject(o))!;
        loaded.Normalize();
        check(loaded.Destinations(1).SequenceEqual(["B","A","bird"]) && loaded.FastSort && loaded.BatchWidth==2 &&
            !loaded.AutoRecover && !loaded.BellShortcuts && loaded.QuickByDefault && !loaded.OpenOnLogin &&
            loaded.RouteModes[1]==RouteMode.FewMoves,"per-character saved operation, bell and batch settings");
        loaded.BatchWidth=80;loaded.SetPrimary(1,"auto");loaded.Normalize();
        check(loaded.BatchWidth==3 && !loaded.Destinations(1).Any(),"invalid prefs clamped and auto clears backups");
        o=new Options{Strict=["A","B","bird"]};
        o.SetDestinations(1,["A","B","bird"]);
        List<Store> stores=[S("bag",X(1,8),null,X(2,1,false,2)),S("B",X(1,96)),S("bird",[null]),S("A",X(1,97))];
        var p=Quick(stores,o);
        var path=Verify(stores,p);
        check(path.Visits.Select(b=>b.Key).SequenceEqual(["A","B","bird"]) && p.Result["A"][0]?.Count==99 &&
            p.Result["B"][0]?.Count==99 && p.Result["bird"][0]?.Count==3 && p.Result["bag"][2]==stores[0].Slots[2],
            "quick fills strict primary and backups including bird, unrelated item untouched");
        var full=Planner.Build(stores,o,id=>id.ToString());
        check(full.Result["B"][0]?.Count==99 && full.Result["bird"][0]?.Count==3 &&
            full.Result["bag"].OfType<Stack>().Single().Id==2,"full sort shares same routing and strict restrictions");
        var analysis=SpaceAnalysis.Analyze(stores,p);
        check(analysis.Length==0,"split into full stacks occupying same number of slots");
        stores=[S("bag",X(1,82,true),X(1,41),X(2,12),null),S("B",null,X(1,4),null)];
        o.KeepInBag(1,new(99,Quality.HqFirst));
        o.KeepInBag(2);
        p=Quick(stores,o);path=Verify(stores,p);
        check(p.Result["bag"][0]==X(1,82,true) && p.Result["bag"][1]==X(1,17) &&
            p.Result["B"][1]==X(1,28) && p.Result["bag"][2]==X(2,12) && path.Count==2,
            "HQ first retains NQ shortfall and merges surplus without pulling or repacking");
        var row=SpaceAnalysis.Analyze(stores,p).Single();
        check(row.Id==1 && !row.Hq && row.Before==2 && row.Minimum==1 && row.Saved==0 && row.Locations.Length==2,
            "space report separates HQ and accounts for protected quantities");
        o.KeepInBag(1,new(99,Quality.HqOnly));
        p=Quick(stores,o);Verify(stores,p);
        check(p.Result["bag"][1]==null && SpaceAnalysis.Analyze(stores,p).Single().Saved==1,
            "HQ only releases NQ slot");
        o.KeepInBag(1,new(9,Pin:1));
        p=Quick(stores,o);Verify(stores,p);
        check(p.Result["bag"][1]==X(1,9),"partial retention stays pinned at original position");
        o.Rules.Clear();
        var pick=new DepositPick(0,new(0,0),stores[0].Slots[0]!,20,"B");
        p=Quick(stores,o,[pick]);path=Verify(stores,p);
        check(path.HasDeposits && p.Result["bag"][0]==X(1,62,true) &&
            path.Visits.SelectMany(b=>b.Moves).Count(m=>m.Pick!=null)==1,"explicit partial pick retains its remainder and accepts strict backup");
        foreach(var (quality,preferred) in new[]{(Quality.HqFirst,true),(Quality.NqFirst,false)})
        {
            var rules=new Options();
            rules.SetDestinations(1,["A"]);
            rules.KeepInBag(1,new(99,quality,Pin:0));
            List<Store> mixed=[S("bag",X(1,99,!preferred),X(1,99,preferred),null),S("A",null,null)];
            var gradePlan=Quick(mixed,rules);
            check(Verify(mixed,gradePlan).Count==0 && gradePlan.Result["bag"].SequenceEqual(mixed[0].Slots),
                $"{quality} keeps preferred stock without vacating the other grade's pinned slot");
            mixed=[S("bag",X(1,41,!preferred),X(1,75,!preferred),X(1,82,preferred),null),S("A",null,null)];
            gradePlan=Quick(mixed,rules);
            Verify(mixed,gradePlan);
            check(gradePlan.Result["bag"][0]==X(1,17,!preferred) && gradePlan.Result["bag"][1]==null &&
                gradePlan.Result["bag"][2]==X(1,82,preferred),
                $"{quality} fills only the shortfall from the pinned slot before larger stacks of the same grade");
            rules.KeepInBag(1,new(99,quality));
            mixed=[S("bag",X(1,99,!preferred),X(1,99,preferred),null),S("A",null,null)];
            var explicitPick=new DepositPick(0,new(0,0),mixed[0].Slots[0]!,20,"A");
            gradePlan=Quick(mixed,rules,[explicitPick]);
            check(Verify(mixed,gradePlan).HasDeposits && gradePlan.Result["bag"][0]==X(1,79,!preferred) &&
                gradePlan.Result["bag"][1]==X(1,99,preferred) && gradePlan.Result["A"].OfType<Stack>().Single()==X(1,20,!preferred),
                $"{quality} preserves the explicit deposit remainder without releasing preferred stock");
        }
        o.Targets[5]=new(7,2);
        stores=[S("bag",X(1,20),null),S("B",null,null)];
        p=Quick(stores,o,recipes:new(){[5]=[new Formula(7,5,1,new(){[1]=4})]});
        Verify(stores,p);
        check(p.Result["bag"][0]==X(1,8) && p.Result["B"][0]==X(1,12),"quick respects supply tree");
        o.Targets.Clear();
        {
            var rules=new Options();
            rules.SetDestinations(1,["A","B"]);
            var family=new List<Store>{S("bag",X(1),X(2),X(3)),S("A",null,null),S("B",null,null,null)};
            static ItemFacts Facts(uint id)=>new(id,"",1,99,false,58,0,0,false,1,false,0,0,(int)id);
            rules.RouteModes[1]=RouteMode.Together;
            var grouped=Planner.Build(family,rules,id=>id.ToString(),Facts);
            check(grouped.Result["B"].OfType<Stack>().Count()==3,"materia subtypes kept together in larger eligible store");
            var simple=Deposits.Build(family,rules,id=>id.ToString(),[],new Dictionary<Cell,Stack>(),Facts,quick:true);
            check(Verify(family,simple).Visits.Single().Key=="B","quick and full share fine-category affinity");
            family=[S("bag",X(1)),S("A",null,null),S("B",X(1,12),null)];
            rules.RouteModes[1]=RouteMode.FewMoves;
            var stable=Planner.Build(family,rules,id=>id.ToString());
            check(stable.Result["B"][0]?.Count==13 && Verify(family,Quick(family,rules)).Visits.Single().Key=="B",
                "few-moves mode favors matching stock over an empty primary");
            rules.SetDestinations(1,["A"]);
            check(!rules.RouteModes.ContainsKey(1),"single destination removes multi-warehouse policy");
            var auto=new Options();
            family=[S("bag",X(1,4),X(2,8),X(3,5,true),null),S("A",X(1,9),X(3),null)];
            var matched=Quick(family,auto);
            check(Verify(family,matched).Count==1 && matched.Result["A"][0]==X(1,13) &&
                matched.Result["bag"][1]==X(2,8) && matched.Result["bag"][2]==X(3,5,true),
                "auto uses only same quality partials and never guesses a destination for new items");
            rules.SetDestinations(1,["B","bird"]);rules.RouteModes[1]=RouteMode.Together;
            check(Verify(family,Quick(family,rules)).Count==0,"inactive warehouses do not redirect regular quick items");
            auto.SetDestinations(1,["A","bag","B"]);
            var limit=new List<Store>{S("bag",X(1,4),null),S("A",X(6)),S("B",[null])};
            check(Verify(limit,Quick(limit,auto)).Count==0,"bag fallback stops normal deposits before a lower-priority employee");
            auto.SetDestinations(1,["A"]);
            var unique=X(4) with{Unique=true,Limit=1};
            var pair=new List<Store>{S("bag",unique,null),S("A",unique,null)};
            check(Verify(pair,Quick(pair,auto)).Count==0,"quick leaves duplicate unique items alone");
        }
        o.KeepInBag(1,new(10));
        stores=[S("bag",X(1,20),X(2,4)),S("A",null,null)];
        p=Quick(stores,o);Verify(stores,p);
        check(p.Result["bag"][0]==X(1,10) && p.Result["bag"][1]==null,"full bag frees scratch with a whole deposit first");
        stores=[S("bag",X(1,20)),S("A",[null])];
        p=Quick(stores,o);Verify(stores,p);
        check(p.Warnings.Count>0 && p.Result["bag"][0]==X(1,20),"no scratch skips partial without eviction");
        o.SetNoBag(1,true,"B");
        stores=[S("bag",X(1,20),null),S("A",[null]),S("B",X(3))];
        p=Quick(stores,o);path=Verify(stores,p);
        check(path.Count==1 && p.Result["A"][0]==X(1,20) && p.Result["B"][0]==X(3),"no-bag preference falls back without swapping unrelated items");
        var job=new TransferRun(path,1,2){UsingPreview=true};
        check(job.TryRecover(10,PreviewDrift.Start),"quick can recover from stale preview");
        job.BeginReread();job.FinishReread(20);
        var actual=job.RefreshScope([X(1,12),null],null);
        job.BeginReplan(30);
        var fresh=stores.Select(s=>s with{Slots=actual[s.Key]}).ToList();
        var next=job.Replan(actual,Quick(fresh,o));
        check(next.Quick && next.Goal["A"][0]==X(1,12) && next.Goal["B"][0]==X(3),"drift never escalates quick to full sort");
        var bell=new TransferRun(path,1,2){UsingPreview=true,Executing=true,AutoRecover=false};
        check(bell.TryRecover(100,PreviewDrift.Bell),"bell refresh accepted for quick deposits");
        bell.FinishReread(101);
        var current=bell.RefreshScope([X(1,28),null],null);
        bell.BeginReplan(102);
        var quick=bell.Replan(current,Quick(stores.Select(s=>s with{Slots=current[s.Key]}).ToList(),o));
        check(quick.Quick && quick.Goal["A"][0]==X(1,28) && quick.Goal["B"][0]==X(3) &&
              quick.Visits.SelectMany(v=>v.Moves).All(m=>m.From.Key=="bag"),
              "bell refresh quick plan deposits updated amount without withdrawals or sorting");
        var rng=new Random(745);
        for(int t=0;t<300;t++)
        {
            Stack? Roll()=>rng.Next(4)==0?null:X((uint)rng.Next(1,11),rng.Next(1,100),rng.Next(2)==0,rng.Next(1,4)) with{Locked=rng.Next(15)==0};
            var rows=new[]{"bag","A","B","bird"}.Select(k=>S(k,Enumerable.Range(0,20).Select(_=>Roll()).ToArray())).ToList();
            var opt=new Options{Strict=["B"]};
            opt.SetDestinations(1,["A","B"]);opt.SetDestinations(2,["bird","A"]);opt.KeepInBag(1,new(99,Quality.HqFirst));
            opt.SetNoBag(2,true,"B");
            var plan=Quick(rows,opt);
            Verify(rows,plan);
            if(rows.Any(s=>s.Slots.Where((x,i)=>x?.Locked==true && x!=plan.Result[s.Key][i]).Any()))
                throw new Exception("locked cell changed");
            if(SpaceAnalysis.Analyze(rows,plan).Sum(r=>r.Saved)!=rows.Sum(s=>s.Slots.Count(x=>x!=null)-plan.Result[s.Key].Count(x=>x!=null)))
                throw new Exception("space total mismatch");
        }
        check(true,"300 quick replays preserve quality, quantities, locks and exact space estimates");
    }
}
