using CrossSort;
using Stack=CrossSort.Stack;

internal static class SupplyTests
{
    internal static void BrowserPickup(Formula steak,Func<uint,string> name,Action<bool,string> test)
    {
        var prefs=new Options();
        var needs=new RecipeBatch(steak,20).DirectNeeds().Needs;
        uint pepper=needs.Keys.Single(id=>name(id)=="龙息椒");
        Store Inventory(string key,params Stack[] items)
        {
            var slots=new Stack?[35];items.CopyTo(slots,0);return new(key,key,slots,DateTime.Now);
        }
        var bag=Inventory("bag",new Stack(steak.Product,true,499,999,6),new Stack(pepper,false,14,999,6));
        var ret=Inventory("A",needs.Where(p=>p.Key!=pepper).Select(p=>new Stack(p.Key,false,p.Value,999,6)).ToArray());
        var bird=Inventory("bird",new Stack(pepper,false,12,999,6));
        var stock=new StockIndex([bag,ret,bird],_=>true);
        var plan=new NativeStock(steak,needs,new(),needs.ToDictionary(p=>p.Key,p=>new MaterialMix(0,0,0,p.Value)),new());
        var batch=plan.Next(stock,prefs)!;
        var target=Restock.ForNotebook([bag,ret,bird],prefs,batch,name,out _).Goal;
        int Amount(uint id)=>target["bag"].OfType<Stack>().Where(x=>x.Id==id).Sum(x=>x.Count);
        test(steak.Yield==3 && Amount(steak.Product)==499 && Amount(pepper)==20 &&
            target["bird"].OfType<Stack>().Sum(x=>x.Count)==6 && needs.All(p=>Amount(p.Key)==p.Value),
            "Vulcan CN 5616 x20 takes six peppers and retainer ingredients despite 499 HQ outputs");
    }

    internal static void Run(Action<bool,string> test)
    {
        static Store S(string id,params Stack[] items)
        {
            var slots=new Stack?[12];items.CopyTo(slots,0);return new(id,id,slots,DateTime.Now);
        }
        static Stack M(uint id,int n=1,bool hq=false)=>new(id,hq,n,999,6);
        static string N(uint id)=>id.ToString();
        static int Sum(Plan p,string key,uint id)=>p.Result[key].OfType<Stack>().Where(x=>x.Id==id).Sum(x=>x.Count);
        Dictionary<uint,List<Formula>> recipes=new()
        {
            [100]=[new(1,100,3,new(){{200,2},{300,1}})],
            [101]=[new(2,101,1,new(){{200,1}})],
            [200]=[new(3,200,3,new(){{400,4}}),new(4,200,1,new(){{500,1}})]
        };
        {
            var food=new RecipeBatch(recipes[101][0],20);
            var options=new Options();
            var source=S("A",M(200,20),M(300,7));
            var path=Restock.ForNotebook([S("bag"),source],options,food,N,out _) with{OnDemand=true};
            foreach(int reward in new[]{8,20})
            {
                var run=new TransferRun(path,1,2)
                    {UsingPreview=true,Executing=true,AutoRecover=false,Notebook=food,RestockIds=[200]};
                var pack=S("bag",M(200,reward));
                test(run.BellBagChanged(pack.Slots) && run.TryRecover(500,PreviewDrift.Bell),
                    "bell refresh recipe rechecks reward "+reward);
                run.FinishReread(1200);
                var observedStock=run.RefreshScope(pack.Slots,null);
                run.BeginReplan(1400);
                var next=run.Replan(observedStock,Restock.Build([pack,source],options,food.DirectNeeds(),N));
                test(next.Goal["bag"].OfType<Stack>().Sum(x=>x.Count)==20 &&
                     next.Goal["A"][0]?.Count==reward && next.Goal["A"][1]==M(300,7) &&
                     (next.Count==0)==(reward==20) && run.Resume(next).Notebook==food,
                     "bell refresh recipe only withdraws remaining "+(20-reward));
            }
        }
        {
            var rules=new Options();
            var batch=new RecipeBatch(recipes[101][0],50);
            var bag=new Store("bag","bag",[M(200,20),null],default);
            var bird=S("bird",M(200,99));
            var trial=Restock.Rehearse([bag,bird],rules,batch.DirectNeeds(),N);
            test(trial.Peak==2 && trial.Issue.Contains("中转") && trial.Issue.Contains("2 格") &&
                bag.Slots[0]?.Count==20 && bird.Slots[0]?.Count==99,
                "restock trial blocks one free slot before taking 99, returning 69, and keeping 50");
            test(Sum(trial.Plan,"bag",200)==20 && Sum(trial.Plan,"bird",200)==99,
                "restock trial reports zero pickup and thirty outstanding when transit is blocked");
            var packedTrial=Restock.Rehearse([bag with{Slots=[M(600)]},bird],rules,batch.DirectNeeds(),N);
            test(packedTrial.Issue.Contains("已满") && Sum(packedTrial.Plan,"bird",200)==99,
                "restock trial explains a full bag instead of showing a feasible zero pickup");
            var partialTrial=Restock.Rehearse([bag with{Slots=[M(600),null]},S("bird",M(200,2),M(300))],
                rules,new RecipeBatch(recipes[100][0],1).DirectNeeds(),N);
            test(partialTrial.Issue.Contains("空位不足") && Sum(partialTrial.Plan,"bag",200)==0 && Sum(partialTrial.Plan,"bag",300)==0,
                "restock trial cannot count a partial ingredient pickup on a rejected stage");
            var reservedTrial=Restock.Rehearse([bag with{Slots=[M(600),null]},S("bird",M(200,50))],
                rules,batch.DirectNeeds(),N,reserve:1);
            test(reservedTrial.Issue.Contains("预留") && Sum(reservedTrial.Plan,"bag",200)==0 &&
                reservedTrial.Plan.Result["bag"].Count(x=>x==null)==1,
                "restock trial protects the trip reserve and reports the unchanged backpack");
            var extra=bag with{Slots=[M(200,20),null,null]};
            var ready=Restock.Rehearse([extra,bird],rules,batch.DirectNeeds(),N);
            var path=Restock.ForNotebook([extra,bird],rules,batch,N,out _);
            test(ready is {Peak:2,Issue:""} && path.MinimumFree==0 && path.Goal.All(p=>ready.Plan.Result[p.Key].SequenceEqual(p.Value)),
                "restock trial with two slots shares the live split route and final quantities");
            var cached=(bird with{Slots=[M(200,99),M(300),..new Stack?[68]],Cached=true}).ForPreview(x=>x);
            var advice=new Options{StockBands=new(){{300,new(1,1)}}};
            var forecastIndex=new StockIndex([extra,cached],_=>true);
            var target=StockAdvice.Refill(StockAdvice.Needs(advice,forecastIndex,new()),new HashSet<uint>{300})!;
            var first=Restock.Rehearse([extra,cached],advice,target.DirectNeeds(),N);
            List<Store> staged=[extra with{Slots=first.Plan.Result["bag"]},cached with{Slots=first.Plan.Result["bird"]}];
            var second=Restock.Rehearse(staged,advice,batch.DirectNeeds(),N);
            test(first is {Peak:1,Issue:""} && second.Peak==2 && second.Issue.Contains("中转") &&
                first.Plan.Result["bag"].Count(x=>x==null)==1 && cached.Slots[1]?.Count==1,
                "stock rehearsal uses remaining slots after picking finished goods, preserving the pickup when materials cannot fit");
            bool blocked=false;
            try{Restock.ForNotebook([extra,cached],advice,target,N,out _);}
            catch(InvalidOperationException){blocked=true;}
            test(blocked,"stock rehearsal does not authorize execution on the cached source");
        }
        Options o=new(){Targets=new(){{100,new(1,9)},{101,new(2,1)}}};
        {
            var prefs=new Options();
            prefs.SetNoBag(200,true,"A");
            var bag=S("bag",M(200,2));
            var worker=S("A",M(200,5));
            var bird=S("bird",M(200,5,true));
            var available=new StockIndex([bag,worker,bird],_=>true);
            var mix=new MaterialMix(3,2,1,2);
            var direct=new RecipeBatch(recipes[101][0],8);
            var native=new NativeStock(direct.Recipe,new(){{200,8}},new(),new(){{200,mix}},new());
            test(Restock.Count(available,prefs,200,8) is {Bag:2,Take:0,Short:6} &&
                Restock.Count(available,prefs,200,8,mix) is {Bag:2,Take:0,Short:6},
                "no-bag counts held materials but blocks ordinary and mixed-grade withdrawals");
            test(!native.NeedsInventory(new StockIndex([bag],_=>true),prefs) && native.Next(available,prefs)==null &&
                Restock.CheckSources(direct,prefs,bag,[worker,bird],new Dictionary<string,Store>(),["A","bird"]).Count==0,
                "no-bag skips retainer and saddlebag checks for blocked native and notebook materials");
            var plan=Restock.Build([bag,worker,bird],prefs,direct.DirectNeeds(),N);
            test(Sum(plan,"bag",200)==2 && Sum(plan,"A",200)==5 && Sum(plan,"bird",200)==5 &&
                plan.Warnings.Count==1,"no-bag leaves both sources intact on a shortage");
            prefs.SetNoBag(200,false);
            test(Restock.Count(available,prefs,200,8,mix).Take==6 && native.Next(available,prefs)!=null,
                "removing no-bag re-enables native ingredient pickup");
        }
        List<Store> scope=[S("bag",M(100,4),M(400,2),M(999)),S("A",M(400,90),M(300,10),M(200,2)),
            S("B",M(400,22)),S("bird",M(300,2))];
        var stock=new StockIndex(scope,_=>true);
        {
            var prefs=new Options{Routes=new(){{6,"bag"}},KeepSpace=true};
            var keep=new Rule(99,Quality.HqFirst,true,false,3);
            prefs.KeepInBag(300,keep);
            prefs.KeepInBag(300);
            test(prefs.Rules[300]==keep,"add-only favorite shortcut preserves position, quantity and grade");
            prefs.SetHandy(300,true);
            prefs.SetNoBag(300,true);
            prefs.SetHandy(300,true);
            var saved=Newtonsoft.Json.JsonConvert.SerializeObject(prefs);
            prefs=Newtonsoft.Json.JsonConvert.DeserializeObject<Options>(saved)!;
            prefs.Normalize();
            test(prefs.NoBag.SetEquals([300u]) && !prefs.Rules.ContainsKey(300) && !prefs.Handy.Contains(300),
                "persistent no-bag survives config reload without conflicting keep or overflow");
            List<Store> initial=[S("bag",M(300,62),M(300,7,true),M(301,6)),S("A",M(300,62))];
            var firstPlan=Planner.Build(initial,prefs,N);
            test(Sum(firstPlan,"bag",300)==0 && Sum(firstPlan,"bag",301)==6 &&
                firstPlan.Result["A"].Contains(M(300,124)) && firstPlan.Result["A"].Contains(M(300,7,true)),
                "no-bag overrides bag group for all grades without changing similar items");
            var steps=TransferPlanner.Build(initial,firstPlan);
            var actual=Schedule.Copy(steps.Before);
            foreach(var move in steps.Visits.SelectMany(v=>v.Moves))move.Apply(actual);
            test(firstPlan.Result.All(p=>actual[p.Key].SequenceEqual(p.Value)),"no-bag moves reach exact preview");
            actual["bag"][9]=M(300,3);
            var next=Planner.Build(initial.Select(s=>s with{Slots=actual[s.Key]}).ToList(),prefs,N);
            test(Sum(next,"bag",300)==0 && Sum(next,"A",300)==134,"persistent rule catches newly obtained items on next sort");
            var pick=new DepositPick(0,new(0,0),initial[0].Slots[0]!,Target:"bird");
            var direct=Deposits.Build([..initial,S("bird")],prefs,N,[pick],new Dictionary<Cell,Stack>());
            test(Sum(direct,"bird",300)==62 && Sum(direct,"bag",300)==0 && Sum(direct,"A",300)==69,
                "no-bag honors explicit destination for one stack while routing all other grades");
            var conflicting=Deposits.Build([..initial,S("bird")],prefs,N,[pick with{Quantity=2}],new Dictionary<Cell,Stack>());
            test(conflicting.Warnings[0].StartsWith("预览未应用") && Sum(conflicting,"bag",300)==69,
                "no-bag never executes contradictory partial deposit");
            var locked=Planner.Build([S("bag",M(300) with{Locked=true}),S("A")],prefs,N);
            test(locked.Warnings[0].StartsWith("预览未应用") && Sum(locked,"bag",300)==1,
                "no-bag never moves locked items");
            var one=new Store("A","A",[M(302)],default);
            prefs.Routes[6]="A";
            var swapped=Planner.Build([S("bag",M(300,5)),one],prefs,N);
            test(swapped.Warnings.Any(w=>w.StartsWith("预览未应用") && w.Contains("背包只留原有余量")) &&
                Sum(swapped,"A",302)==1 && Sum(swapped,"bag",300)==5,"no-bag cannot evict unrelated stock into the bag");
            prefs.Strict.Add("A");prefs.Routes[6]="bag";
            var restricted=Planner.Build([S("bag",M(300,5)),one],prefs,N);
            test(restricted.Warnings[0].StartsWith("预览未应用") && Sum(restricted,"bag",300)==5 &&
                Sum(restricted,"A",302)==1,"no-bag fails closed without valid destination");
            var bird=Planner.Build([S("bag",M(300,5)),one,S("bird")],prefs,N);
            test(Sum(bird,"bird",300)==5 && Sum(bird,"bag",300)==0,"no-bag respects strict filters and eligible bird");
            prefs.Targets[100]=new(1,3);
            var passive=Planner.Build([S("bag",M(300,1)),S("bird",M(300,1),M(200,2))],prefs,N,recipes:recipes);
            test(Sum(passive,"bag",300)==0 && Sum(passive,"bird",300)==2,"no-bag overrides passive recipe reservation");
            prefs.KeepInBag(300);
            test(!prefs.NoBag.Contains(300) && prefs.Rules[300]==new Rule(),"favorite shortcut replaces persistent no-bag");
        }
        {
            var prefs=new Options{Routes=new(){{6,"A"}}};
            prefs.SetNoBag(300,true,"bird");
            var json=Newtonsoft.Json.JsonConvert.SerializeObject(prefs);
            prefs=Newtonsoft.Json.JsonConvert.DeserializeObject<Options>(json)!;
            prefs.Normalize();
            var bag=S("bag",M(300,12),M(300,3,true),M(301,2));
            var p=Planner.Build([bag,S("A",M(300,4)),S("bird")],prefs,N);
            test(prefs.NoBagTargets[300]=="bird" && Sum(p,"bird",300)==19 && Sum(p,"bag",300)==0 &&
                Sum(p,"A",301)==2,"preferred warehouse persists for both grades and beats category without affecting siblings");
            var packed=new Store("bird","bird",[M(300,995)],default);
            var overflow=Planner.Build([bag,S("A"),packed],prefs,N);
            test(overflow.Result["bird"][0]==M(300,999) && Sum(overflow,"A",300)==11 &&
                Sum(overflow,"bag",300)==0 && overflow.Warnings.Any(x=>x.Contains("目标已满")),
                "preferred warehouse merges only matching grade and redirects the excess");
            var overflowPath=TransferPlanner.Build([bag,S("A"),packed],overflow);
            var finished=Schedule.Copy(overflowPath.Before);
            foreach(var move in overflowPath.Visits.SelectMany(v=>v.Moves))move.Apply(finished);
            test(overflow.Result.All(p=>finished[p.Key].SequenceEqual(p.Value)),
                "preferred warehouse partial merge and retainer overflow execute exactly as planned");
            var fullBird=new Store("bird","bird",[M(303)],default);
            var fallback=Planner.Build([bag,S("A"),fullBird],prefs,N);
            test(Sum(fallback,"A",300)==15 && Sum(fallback,"bird",300)==0 && prefs.NoBagTargets[300]=="bird",
                "preferred warehouse full reroutes instead of evicting a stack to get a slot");
            prefs.Strict.Add("bird");
            var strict=Planner.Build([bag,S("A"),S("bird")],prefs,N);
            var absent=Planner.Build([bag,S("A")],prefs,N);
            test(Sum(strict,"A",300)==15 && Sum(absent,"A",300)==15 && !absent.Result.ContainsKey("bird") &&
                prefs.NoBagTargets[300]=="bird","preferred warehouse respects strict filters and current scope");
            prefs.Strict.Clear();
            var restored=Planner.Build([S("bag"),S("A",M(300,8)),S("bird")],prefs,N);
            test(Sum(restored,"bird",300)==8,"preferred warehouse is retried when available again");
            prefs.SetNoBag(300,true,"B");
            prefs.SetNoBag(301,true,"B");
            var limited=new Store("B","B",[null],default);
            var shared=Planner.Build([bag,S("A"),limited],prefs,N);
            test(shared.Result["B"].Count(x=>x!=null)==1 && Sum(shared,"bag",300)+Sum(shared,"bag",301)==0 &&
                shared.Result.Values.SelectMany(s=>s).OfType<Stack>().Sum(x=>x.Count)==17,"preferred warehouse shares limited space across item and grade requests");
            prefs.SetNoBag(301,true,"auto");
            prefs.KeepInBag(300);
            test(prefs.NoBag.SetEquals([301u]) && prefs.NoBagTargets.Count==0,"preferred warehouse is cleared by auto and favorite changes");
        }
        {
            var prefs=new Options();
            var local=S("bag",M(400,30),M(300,3));
            var worker=S("A",M(400,45),M(200,2));
            var bird=S("bird",M(400,5));
            var all=new StockIndex([local,worker,bird],_=>true);
            var rows=new[]{(recipes[200][0],1),(recipes[100][0],1)};
            var gaps=new Dictionary<uint,int>{{400,70},{7,90}};
            var need=ArtisanStock.Resolve(rows,gaps,all,prefs,false,false,false,_=>false);
            test(need.Required.Count==1 && need.Required[400]==100 && need.Optional.Count==0,
                "Artisan deficit becomes a bag target without double subtracting held stock or moving crystals");
            var plan=new NativeStock(recipes[200][0],need.Required,need.Optional,null,need.Formulas);
            var batch=plan.Next(all,prefs)!;
            var path=Restock.ForNotebook([local,worker,bird],prefs,batch,N,out _);
            var live=new StockIndex([new Store("bag","bag",path.Goal["bag"],DateTime.Now)],_=>true);
            test(live.Stock(400)==80 && live.Stock(200)==0,"Artisan list pulls from both sources without taking own precraft output");
            var after=ArtisanStock.GatherTargets(new Dictionary<uint,int>{{400,20},{300,1},{7,9}},live,prefs,id=>id==400 || id==7);
            test(after.Count==1 && after[400]==100,"Artisan hands off only remaining gatherable ingredients with absolute targets");
            var skip=ArtisanStock.Resolve(rows,gaps,all,prefs,true,false,false,_=>false);
            test(skip.Optional[200]==2 && new NativeStock(recipes[200][0],skip.Required,skip.Optional,null,skip.Formulas)
                .Next(all,prefs)!.Pickup!.Keys.SequenceEqual([200u]),"Artisan skip-if-enough takes available intermediate before raw ingredients");
            var literal=ArtisanStock.Resolve(rows,gaps,all,prefs,true,true,false,_=>false);
            test(literal.Optional.Count==0,"Artisan literal skip uses actual recipe yield, no partial redundant pickup");
            var filtered=ArtisanStock.Resolve(rows,new Dictionary<uint,int>{{200,2},{400,70}},all,prefs,true,false,true,id=>id==200);
            test(filtered.Optional.Count==0 && filtered.Required.Keys.SequenceEqual([400u]),"Artisan only-restock-noncrafted flag respected");
            var done=ArtisanStock.Resolve(rows,new Dictionary<uint,int>(),all,prefs,true,false,false,_=>false);
            test(done.Required.Count==0 && done.Optional.Count==0,"Artisan no-gap list needs no bell");
            prefs.Rules[400]=new(0,Quality.HqOnly);
            test(ArtisanStock.GatherTargets(gaps,all,prefs,_=>true).Count==0,"Artisan HQ-only gap never schedules ordinary gathering");
        }
        {
            var prefs=new Options();
            var local=S("bag",M(400,30),M(300,3));
            var worker=S("A",M(400,45),M(200,2),M(300,6,true));
            var bird=S("bird",M(400,5),M(600,5));
            var all=new StockIndex([local,worker,bird],_=>true);
            var native=new NativeStock(recipes[100][0],new(){{400,100},{300,2}},new(){{200,3},{600,5}},
                new(){{400,new(0,0,0,100)},{300,new(2,0,0,0)},{200,new(0,0,0,3)},{600,new(0,0,0,5)}},
                new(){{200,new(9,200,1,new(){{600,2}})}});
            test(prefs.LinkArtisan && prefs.LinkVulcan && prefs.PickupPrecrafts && prefs.GatherMissing &&
                prefs.CraftEngine==CraftExecutor.Auto,"Native integration defaults preserve existing profiles");
            test(native.Next(all,new Options{PickupPrecrafts=false})?.Pickup?.ContainsKey(200)!=true,
                "Disabling optional native subcraft pickup does not request stocked intermediates");
            test(native.MissingRaw(new([S("bag")],_=>true),prefs).Count>0,
                "Vulcan manual gathering mode stops a short recipe before bridge handoff");
            var first=native.Next(all,prefs)!;
            test(first.Pickup!.Count==1 && first.Pickup[200]==3,"Vulcan first withdraw highest available precraft, defer nested raw");
            var raw=native with {Parts=new()};
            var second=raw.Next(all,prefs)!;
            var path=Restock.ForNotebook([local,worker,bird],prefs,second,N,out _);
            var items=path.Goal["bag"].OfType<Stack>().ToArray();
            test(items.Where(x=>x.Id==400).Sum(x=>x.Count)==80 && items.Single(x=>x.Id==300 && x.Hq).Count==2 &&
                items.Single(x=>x.Id==300 && !x.Hq).Count==3 && !items.Any(x=>x.Id==600),
                "Vulcan original list picks only requested grades, retainer + saddlebag leave 20 for GatherBuddy");
            var checks=Restock.CheckSources(second,prefs,local,[worker,bird],new Dictionary<string,Store>(),["A","bird"]);
            test(checks.SetEquals(["A","bird"]),"Vulcan native targets verified before transfers");
            var outside=new StockIndex([local,worker,bird],k=>k=="bag");
            test(raw.Next(outside,prefs)==null && raw.NeedsInventory(outside,prefs),
                "Vulcan no warehouse pickup outside selected scope");
            var balanced=Restock.Count(new StockIndex([S("bag",M(400,2,true)),S("a",M(400,3,true),M(400,50))],_=>true),
                prefs,400,10,new(4,2,2,2));
            test(balanced.Hq==3 && balanced.Nq==5 && balanced.Short==0,"Vulcan mixed required grades plus flexible balance");
            var noStock=new StockIndex([local],_=>true);
            test(Restock.Count(noStock,prefs,300,2,new(2,0,0,0)).Short==2,"Vulcan NQ alone cannot satisfy HQ");
        }
        {
            var batch=new RecipeBatch(recipes[100][0],3);
            var request=System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(ProductionPlan.Request(batch,true));
            test(request.GetProperty("recipes")[0].GetProperty("crafts").GetInt32()==3 &&
                request.GetProperty("skipIfEnough").GetBoolean() && !request.GetProperty("skipFinalIfEnough").GetBoolean() &&
                !request.GetProperty("retainerRestock").GetBoolean(),"Vulcan skips held intermediates but never skips ordered runs or double-restocks");
            const string plan="""{"ok":true,"finals":[{"recipeId":1,"itemId":100,"requestedItems":9,"plannedCrafts":3}],"precrafts":[{"recipeId":3,"itemId":200,"crafts":2}],"materials":[{"itemId":300,"required":3},{"itemId":400,"required":8}]}""";
            var link=ProductionPlan.Parse(batch,plan,(id,cost)=>{
                cost[7]=2;
                return recipes.Values.SelectMany(x=>x).Single(f=>f.Id==id);
            });
            var prefs=new Options {ExpandRecipes=false,RecipeChoices=new(){{200,4}}};
            var manual=link.Calculate(new([S("bag",M(200,1)),S("A",M(200,5))],_=>true),new Options{PickupPrecrafts=false});
            test(manual.Needs[200]==1 && manual.Crafts[200]>0,"Manual precraft policy uses bag only");
            var jobTree=link.Calculate(stock,prefs);
            test(jobTree.Crafts[100]==3 && jobTree.Crafts[200]==2 && jobTree.Needs[200]==2 &&
                jobTree.Needs[400]==8 && !jobTree.Needs.ContainsKey(500) && link.CrystalCost(jobTree)[7]==10,
                "Vulcan uses the selected recipe for precrafts and charges all crystals");
            link.CheckExecutionPlan(jobTree,plan);
            var path=Restock.ForNotebook(scope,prefs,batch with{Pickup=jobTree.Needs},N,out _);
            test(path.Goal["bag"].OfType<Stack>().Where(x=>x.Id==400).Sum(x=>x.Count)==8 &&
                path.Goal["bag"].OfType<Stack>().Any(x=>x.Id==200 && x.Count==2),
                "linked restock withdraws precrafts and only remaining raw ingredients");
            var enough=link.Calculate(new StockIndex([S("bag",M(100,90),M(200,6),M(300,3))],_=>true),prefs);
            test(enough.Crafts[200]==0 && !enough.Needs.ContainsKey(400) && enough.Crafts[100]==3,
                "Vulcan avoids making held intermediates and does not count old finished products");
            bool mismatch=false;
            try{link.CheckExecutionPlan(enough,plan);}catch(InvalidOperationException){mismatch=true;}
            test(mismatch,"stale Vulcan execution plan rejected before dispatch");
            var raw=new SupplyTree();raw.Needs[400]=100;raw.Needs[300]=8;
            var have=new StockIndex([S("bag",M(400,30)),S("A",M(400,50))],_=>true);
            var noGather=new Options{GatherMissing=false};
            var manualGather=ProductionPlan.Split(raw,have,noGather,_=>throw new Exception("unexpected gathering probe"));
            test(manualGather.Gather.Count==0 && manualGather.Missing.Count==2 &&
                ArtisanStock.GatherTargets(raw.Needs,have,noGather,_=>true).Count==0,"Manual gather prevents both IPC and Artisan auto-gather");
            test(ProductionPlan.Choose(CraftExecutor.Auto,true,true)==CraftExecutor.Artisan &&
                ProductionPlan.Choose(CraftExecutor.Auto,false,true)==CraftExecutor.Vulcan &&
                ProductionPlan.Choose(CraftExecutor.Vulcan,true,true)==CraftExecutor.Vulcan,"Craft executor follows explicit and automatic selection");
            foreach(var mode in new[]{CraftExecutor.Vulcan,CraftExecutor.Artisan})
            {
                bool blocked=false;
                try{ProductionPlan.Choose(mode,mode!=CraftExecutor.Artisan,mode!=CraftExecutor.Vulcan);}
                catch(InvalidOperationException){blocked=true;}
                test(blocked,"Unavailable pinned executor cannot silently switch to another plugin "+mode);
            }
            var draft=ProductionPlan.Split(raw,have,prefs,_=>true);
            test(draft.Gather[400]==50,"partner preview subtracts pending warehouse stock from gather requirements");
            var live=new StockIndex([S("bag",M(400,80))],_=>true);
            var result=ProductionPlan.Split(raw,live,prefs,id=>id==400);
            var json=System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(ProductionPlan.GatherRequest(result.Gather));
            test(result.Missing[300]==8 && json.GetProperty("items").GetArrayLength()==1 &&
                json.GetProperty("items")[0].GetProperty("quantity").GetInt32()==100 && !json.GetProperty("countRetainers").GetBoolean(),
                "GatherBuddy receives absolute bag target, not 20 additional or 120 total");
            var rechecked=ProductionPlan.Split(raw,new StockIndex([S("bag",M(400,100),M(300,8))],_=>true),prefs,_=>true);
            test(rechecked.Gather.Count==0 && rechecked.Missing.Count==0,"GatherBuddy no duplicate order after live verification");
            var received=ProductionPlan.Reply("""{"ok":true,"runId":"a","state":"completed","items":[{"remaining":0}],"stoppedByCaller":false}""");
            var stopped=ProductionPlan.Reply("""{"ok":true,"runId":"a","state":"stopped"}""");
            var partialResult=ProductionPlan.Reply("""{"ok":true,"runId":"a","state":"completed","allSucceeded":false}""");
            test(ProductionPlan.Successful(received,"a",true) && !ProductionPlan.Successful(received,"other",true) &&
                !ProductionPlan.Successful(stopped,"a",true) && !ProductionPlan.Successful(partialResult,"a",false),
                "partner callbacks require matching ID, completed state and full success");
            var interrupted=ProductionPlan.Reply("""{"ok":true,"runId":"a","state":"completed","items":[{"remaining":0}],"stoppedByCaller":true}""");
            var shortGather=ProductionPlan.Reply("""{"ok":true,"runId":"a","state":"completed","items":[{"remaining":1}],"stoppedByCaller":false}""");
            test(!ProductionPlan.Successful(interrupted,"a",true) && !ProductionPlan.Successful(shortGather,"a",true),
                "GatherBuddy cancellation and partial targets block crafting");
            prefs.Rules[200]=new(0,Quality.HqOnly);
            bool protectedSub=false;
            try{ProductionPlan.Split(jobTree,stock,prefs,_=>true);}catch(InvalidOperationException){protectedSub=true;}
            test(protectedSub,"Vulcan cannot guarantee quality of missing intermediates");
        }
        {
            var batch=new RecipeBatch(recipes[100][0],3);
            var req=RecipeNeeds.Read(batch,stock,o,new Dictionary<uint,int>(),new Dictionary<uint,int>());
            test(req.Take==2 && req.Short==1 && req.Ready==0 && req.Craftable==0 && req.MissingText(N)=="4x 200",
                "partner shortage subtracts accessible inventory before copying");
            var stocked=new StockIndex([S("bag",M(200,16),M(300,7))],_=>true);
            var ready=RecipeNeeds.Read(batch,stocked,o,new Dictionary<uint,int>{{2,3}},new Dictionary<uint,int>{{2,8}});
            test(ready.Ready==2 && ready.Craftable==2 && ready.MissingText(N)=="","Artisan availability includes crystals");
            var ticket=new PartnerOrder(CraftPartner.Vulcan,100,"酿柿子椒",10,35789,3);
            test(ticket.Teamcraft=="30x 酿柿子椒" && ticket.Command=="/vulcan craft 35789 10",
                "Vulcan direct command uses runs, Teamcraft uses units");
            test(!(ticket with{Partner=CraftPartner.Artisan,Recipe=65536}).Valid && !(ticket with{Count=0}).Valid,
                "Artisan invalid recipe IDs and empty batches refused");
            test(new PartnerOrder(CraftPartner.Gather,1,"风芹",4).Command=="/gather 风芹" &&
                new PartnerOrder(CraftPartner.Fish,2,"海鱼",5).Command=="/gatherfish 海鱼" &&
                !new PartnerOrder(CraftPartner.Gather,3,"名字\n其他",1).Valid,"GatherBuddy never treats shortage as part of a name");
            test(new CraftStatus(true,true,true,true,false).Busy.Contains("Artisan") &&
                new CraftStatus(true,true,true,false,true).Busy.Contains("GatherBuddy") &&
                new CraftStatus(false,false,false,null,null).Block=="","partner busy status and optional plugin fallback");
        }
        {
            var pref=new Options{KeepSpace=false,Rules=new(){{300,new(0,Pin:3)}},Handy=[300]};
            pref.Routes[6]="bag";
            var pack=S("bag",M(300,8),M(300,8),M(301,5));
            var ret=S("A",M(300,2));
            var pick=new DepositPick(1,new(0,1),pack.Slots[1]!);
            test(DepositPick.SelectionLabel(0)=="本次入库" && DepositPick.SelectionLabel(2)=="本次入库 2 格",
                "deposit summaries count occupied slots independently of quantity");
            test(DepositPick.Position(34)=="第 1 页第 35 格" && DepositPick.Position(35)=="第 2 页第 1 格" &&
                DepositPick.Position(139)=="第 4 页第 35 格","deposit locations use one-based page and cell numbers");
            test(pick.Describe("典礼请柬","雇员 A")=="第 1 页第 2 格    典礼请柬 NQ ×8   →   雇员 A" &&
                (pick with{Item=M(300,1,true)}).Describe("药水","鸟包").Contains("药水 HQ ×1"),
                "confirmation identifies exact source cell, quality, quantity and destination");
            Plan Selected(List<Store> input,params DepositPick[] picks)=>Deposits.Build(input,pref,N,picks,
                new Dictionary<Cell,Stack>());
            var plan=Selected([pack,ret,S("bird")],pick);
            var route=TransferPlanner.Forecast([pack,ret,S("bird")],plan);
            var first=route.Visits.First().Moves.First();
            test(first.From==new Cell("bag",1) && first.Pick==pick && !first.Ordinary && first.To.Key=="A" &&
                Sum(plan,"bag",300)==8 && plan.Result["bag"][3]==M(300,8) && Sum(plan,"bag",301)==5,
                "exact second stack deposits before ordinary traffic, first stack keeps its pin");
            var active=new TransferRun(route,1,1){UsingPreview=true,Executing=true};
            test(active.TryRecover(10,active.VisitDrift),"picked stack allows live verification at a clean visit");
            active.FinishReread(11);
            var freshSlots=ret.Slots.ToArray();freshSlots[0]=M(300,3);
            var observed=active.RefreshScope(pack.Slots,freshSlots);active.BeginReplan(12);
            var actualStores=observed.Select(p=>new Store(p.Key,p.Key,p.Value,default)).ToList();
            var replanned=active.Replan(observed,Selected(actualStores,pick));
            test(replanned.HasDeposits && replanned.Visits.First().Moves.First().Pick==pick,
                "changed retainer stock preserves the exact selected stack during replanning");
            var ambiguous=new TransferRun(route,1,1){UsingPreview=true,Executing=true};
            ambiguous.Sent(first,12);
            test(!ambiguous.TryRecover(13),"unconfirmed deposit never retries an identical sibling");
            test(pref.Handy.Contains(300) && pref.Rules[300].Pin==3 && pref.CanRefill(300),
                "one-shot selection preserves permanent rules and refill");
            var depositedState=Schedule.Copy(route.Before);
            foreach(var move in route.Visits.SelectMany(v=>v.Moves))move.Apply(depositedState);
            test(route.Goal.All(p=>depositedState[p.Key].SequenceEqual(p.Value)) && depositedState["A"].Contains(M(300,8)),
                "rehearsal matches actual unlocked cells and final packed order");
            var one=new Store("A","A",[M(302)],default);
            var swap=TransferPlanner.Build([pack,one],Selected([pack,one],pick));
            test(swap.Visits.First().Moves[0].Preparation && swap.Visits.First().Moves[1].From.Slot==1 &&
                swap.Goal["A"][0]==M(300,8),"full destination borrows an empty bag slot without changing chosen source");
            var smallStack=new Store("A","A",[M(300,2)],default);
            var merged=TransferPlanner.Build([pack,smallStack],Selected([pack,smallStack],pick));
            test(merged.Visits.First().Moves.First().Merging && merged.Goal["A"][0]==M(300,10),
                "entire selected stack merges into compatible destination");
            pref.Strict.Add("A");
            test(Selected([pack,ret],pick).Warnings.First().StartsWith("预览未应用"),"strict retainer rejects unrelated stack");
            test(Sum(Selected([pack,S("A"),S("bird")],pick),"bird",300)==8,"saddlebag accepts when no eligible retainer");
            test(Selected([S("bag",M(300,8),M(300,8,true)),ret],pick).Warnings.First().Contains("变化") &&
                Selected([S("bag",M(300,8),M(300,7)),ret],pick).Warnings.First().Contains("变化"),
                "changed HQ or count cannot reuse chosen slot");
            test(!pick.Matches(M(300,8) with{Locked=true}) && !pick.Matches(null) && !pick.Matches(M(301,8)),
                "protected, empty or replaced cells cannot be selected");
            pref.Strict.Clear();
            var twice=Selected([pack,ret],pick,pick with{Slot=0,Physical=new(0,0)});
            test(twice.Deposits!.Start.Count==2 && Sum(twice,"bag",300)==0,
                "identical stacks can be checked separately by slot");
            var held=Deposits.Build([S("bag",M(300,8)),S("A",M(300,8))],pref,N,[],
                new Dictionary<Cell,Stack>{{new("A",0),M(300,8)}});
            test(held.Deposits!.Start.Count==0 && Sum(held,"A",300)==8,"replan does not withdraw a confirmed stack");
            var partPick=pick with{Quantity=3,Target="bird"};
            var part=Selected([pack,ret,S("bird")],partPick);
            var trail=TransferPlanner.Forecast([pack,ret,S("bird")],part);
            test(trail.Visits[0].Key=="bird" && trail.Visits[0].Moves[0].SplitSource==partPick &&
                trail.Visits[0].Moves[0].Split==3 && trail.Visits[0].Moves[1].Pick==partPick &&
                trail.Visits[0].Moves[1].Item==M(300,3) && trail.Goal["bird"].Contains(M(300,3)) &&
                Sum(part,"bag",300)==13 && part.Result["bag"][3]==M(300,8),"partial deposit from second cell keeps remainder and sibling pin");
            var partReplay=Schedule.Copy(trail.Before);
            foreach(var op in trail.Visits.SelectMany(v=>v.Moves))op.Apply(partReplay);
            test(trail.Goal.All(p=>p.Value.SequenceEqual(partReplay[p.Key])),"partial deposit replay matches preview");
            var shifted=TransferPlanner.Forecast([pack,ret,S("bird")],part);
            var splitJob=new TransferRun(shifted,1,1){UsingPreview=true,Executing=true};
            var splitMove=splitJob.Current.Moves[0];
            splitJob.Sent(splitMove,0);
            var landed=splitJob.Expected["bag"].ToArray();
            landed[11]=landed[splitMove.To.Slot];landed[splitMove.To.Slot]=null;
            test(splitJob.Match(landed,shifted.Before["bird"]) && splitJob.Current.Moves[1].From==new Cell("bag",11)
                && splitJob.Current.Moves[1].To==splitMove.To && !splitJob.TryRecover(1),
                "unexpected split landing is realigned before delivery and never blindly repeated");
            var realigned=Schedule.Copy(shifted.Before);
            realigned["bag"]=landed;
            foreach(var op in shifted.Visits.SelectMany(v=>v.Moves).Skip(1))op.Apply(realigned);
            test(shifted.Goal.All(p=>p.Value.SequenceEqual(realigned[p.Key])),"relocated split still reaches exact preview");
            var sameDestination=Selected([pack,ret,S("bird")],partPick,pick with{Slot=0,Physical=new(0,0),Target="bird",Quantity=2});
            var batchRoute=TransferPlanner.Build([pack,ret,S("bird")],sameDestination);
            test(batchRoute.Visits[0].Key=="bird" && batchRoute.Visits[0].Moves.Count(x=>x.Pick!=null)==2 &&
                batchRoute.Visits[0].Moves.Where(x=>x.SplitSource!=null || x.Pick!=null).All(x=>!x.Ordinary),
                "same warehouse batch uses a single deposit visit with separately verified splits");
            var almostFull=new Store("bird","bird",[M(300,996)],default);
            var filled=Selected([pack,ret,almostFull],partPick);
            test(TransferPlanner.Build([pack,ret,almostFull],filled).Goal["bird"][0]==M(300,999),
                "partial deposit can merge into a full warehouse up to the limit");
            test(Selected([pack,ret,almostFull],partPick with{Quantity=4}).Deposits==null,
                "explicit amount never silently reduced to available capacity");
            var afterSplit=Schedule.Copy(trail.Before);
            foreach(var op in trail.Visits[0].Moves.Take(2))op.Apply(afterSplit);
            var delivered=trail.Visits[0].Moves[1].To;
            var keptCells=new Dictionary<Cell,Stack>{{delivered,afterSplit[delivered.Key][delivered.Slot]!},
                {new("bag",1),afterSplit["bag"][1]!}};
            var afterStores=afterSplit.Select(e=>new Store(e.Key,e.Key,e.Value,default)).ToList();
            var rebuilt=Deposits.Build(afterStores,pref,N,[],keptCells,original:pack.Slots);
            var rebuiltRoute=TransferPlanner.Build(afterStores,rebuilt);
            test(rebuiltRoute.Goal["bird"].Contains(M(300,3)) && Sum(rebuilt,"bag",300)==13 &&
                rebuiltRoute.Visits.SelectMany(v=>v.Moves).All(m=>m.Pick==null && m.SplitSource==null),
                "replan after partial deposit preserves both quantities without repeating the deposit");
            var mixed=Selected([pack,ret,S("bird")],partPick,pick with{Slot=0,Physical=new(0,0),Target="A",Quantity=2});
            var mixedRoute=TransferPlanner.Build([pack,ret,S("bird")],mixed);
            test(mixedRoute.Visits.SelectMany(v=>v.Moves).Count(m=>m.Pick!=null)==2 &&
                mixed.Result["A"].Contains(M(300,2)) && mixed.Result["bird"].Contains(M(300,3)) &&
                Sum(mixed,"bag",300)==11,"two identical slots split independently across destinations");
            bool Refused(Plan p)=>p.Warnings.Any(w=>w.StartsWith("预览未应用")) && p.Deposits==null;
            test(Refused(Selected([pack,ret],partPick)) && Refused(Selected([pack,one,S("bird")],pick with{Target="A"})),
                "missing or full explicit destination never silently falls back");
            test(Refused(Selected([pack,ret],pick with{Quantity=0})) && Refused(Selected([pack,ret],pick with{Quantity=9})),
                "invalid quantities rejected");
            var tight=new Store("bag","bag",[M(300,8),M(300,8)],default);
            test(Refused(Selected([tight,S("bird")],partPick)),"no free split slot leaves input intact");
            pref.Strict.Add("A");
            test(Refused(Selected([pack,ret,S("bird")],pick with{Target="A"})),"manual destinations respect strict classification");
            pref.Strict.Clear();
            pref.Rules[300]=new(5,Pin:1);pref.Routes[6]="A";
            var single=S("bag",M(301),M(300,8));
            var retained=Selected([single,ret,S("bird")],partPick);
            test(retained.Result["bag"][1]==M(300,5) && Sum(retained,"bag",300)==5,
                "remainder counts toward refill and stays pinned");
        }
        {
            var order=new RecipeBatch(recipes[100][0],3);
            var needs=order.DirectNeeds().Needs;
            test(needs.Count==2 && needs[200]==6 && needs[300]==3 && !needs.ContainsKey(400),
                "notebook requests direct materials for three additional crafts despite existing finished goods");
            var path=Restock.ForNotebook(scope,o,order,N,out var shortage);
            test(path.Before.Keys.ToHashSet().SetEquals(["bag","A"]) && path.RetainerVisits==1 &&
                path.Goal["bag"].OfType<Stack>().Where(x=>x.Id==200).Sum(x=>x.Count)==2 &&
                path.Goal["bag"].OfType<Stack>().Where(x=>x.Id==300).Sum(x=>x.Count)==3 &&
                path.Goal["bag"][0]==M(100,4) && path.Goal["bag"][1]==M(400,2) && shortage.Single().Contains("4"),
                "partial refill only opens required retainer, ignores unrelated targets, reports remaining shortfall");
            var actual=Schedule.Copy(path.Before);
            foreach(var move in path.Visits.SelectMany(x=>x.Moves))move.Apply(actual);
            test(path.Goal.All(x=>x.Value.SequenceEqual(actual[x.Key])) &&
                path.Visits.SelectMany(v=>v.Moves).All(m=>needs.ContainsKey(m.Item.Id)),
                "replay notebook transfers, including partial stack returns");
            var job=new TransferRun(path,1,2){Notebook=order,RestockIds=needs.Keys.ToHashSet()};
            test(job.Resume(path).Notebook==order && job.Resume(path).RestockIds!.SetEquals(needs.Keys),
                "recovery preserves the frozen notebook recipe and craft count");
            var stocked=scope.Select(s=>s with{Slots=actual.GetValueOrDefault(s.Key)??s.Slots}).ToList();
            test(Restock.ForNotebook(stocked,o,order,N,out _).Count==0,
                "no repeat refill when all available materials were taken");
            List<Store> mixed=[S("bag",M(200,1,true),M(300,10)),S("A",M(200,10)),S("B",M(200,2,true)),S("bird",M(200,8,true))];
            var prefs=new Options{Rules=new(){{200,new(99,Quality.HqOnly)}}};
            var restricted=new StockIndex(mixed,k=>k!="bird");
            var shown=Restock.Count(restricted,prefs,200,6);
            var quality=Restock.ForNotebook(mixed.Take(3).ToList(),prefs,order,N,out var issue);
            test(shown is {Bag:1,Take:2,Short:3} && quality.Goal["bag"][0]==M(200,3,true) &&
                !quality.Before.ContainsKey("A") && issue.Single().Contains("3"),
                "notebook counts match execution for HQ-only with excluded saddlebag");
            prefs.Rules[200]=new(1,Quality.HqFirst);
            test(Restock.Count(restricted,prefs,200,6) is {Hq:2,Nq:3,Short:0},
                "notebook uses NQ after available HQ");
            prefs.Rules[200]=new(1,Quality.Any,false);
            test(Restock.Count(restricted,prefs,200,6) is {Take:0,Short:5},"notebook honors disabled refill");
            test(Restock.ForNotebook([S("bag",M(200,12),M(300,10))],o,order,N,out _).Count==0,
                "notebook with sufficient inventory has no moves or bell access");
        }
        SupplyTree Calc()=>SupplyTree.Calculate(stock,o,recipes);
        var tree=Calc();
        test(tree.Crafts[100]==2 && tree.Required[200]==5 && tree.Crafts[200]==1 &&
            tree.Needs[200]==2 && tree.Needs[400]==4 && tree.Needs[300]==2,"shared intermediate stock deducted once before rounding yields");
        var fetch=Restock.Build(scope,o,tree,N);
        test(Sum(fetch,"bag",400)==4 && Sum(fetch,"A",400)==88 && Sum(fetch,"bag",200)==2 && Sum(fetch,"bag",300)==2 &&
            fetch.Result["bag"][2]==M(999) && fetch.Result["B"].SequenceEqual(scope[2].Slots) &&
            fetch.Result["bird"].SequenceEqual(scope[3].Slots),"fetch only material shortfall, concentrate on one retainer and preserve unrelated slots");
        var schedule=TransferPlanner.Build(scope,fetch);
        Restock.Validate(schedule,tree.Needs.Keys.ToHashSet());
        var replay=Schedule.Copy(schedule.Before);
        foreach(var v in schedule.Visits)foreach(var move in v.Moves)move.Apply(replay);
        test(schedule.RetainerVisits==1 && replay.All(k=>k.Value.SequenceEqual(fetch.Result[k.Key])),
            "rehearse one-retainer material splits, merges and returns");
        var repeat=scope.Select(s=>s with{Slots=fetch.Result[s.Key]}).ToList();
        var again=SupplyTree.Calculate(new StockIndex(repeat,_=>true),o,recipes);
        test(TransferPlanner.Build(repeat,Restock.Build(repeat,o,again,N)).Count==0,"second restock is a no-op");
        o.RecipeChoices[200]=4;
        test(Calc().Needs[500]==3 && !Calc().Needs.ContainsKey(400),"choose alternative subrecipe");
        o.ExpandRecipes=false;
        test(Calc().Needs[200]==5 && !Calc().Needs.ContainsKey(500),"direct-only material mode");
        o.ExpandRecipes=true;o.RecipeChoices.Clear();
        o.Targets[100]=new(1,4);o.Targets.Remove(101);
        test(Calc().Needs.Count==0,"sufficient finished stock releases supplies");
        o.Rules[100]=new(4,Quality.HqOnly);
        test(Calc().Crafts[100]==2,"HQ only product ignores normal stock");
        o.Rules[400]=new(3,Quality.NqOnly,true,true,9);
        var planned=Planner.Build(scope,o,N,recipes:recipes);
        test(Sum(planned,"bag",400)==4 && planned.Result["bag"][9]==M(400,4) && o.Rules[400].Amount==3,
            "combined plan preserves pin and uses maximum of recipe demand and permanent keep");
        o.Rules[400]=new(0,Quality.Any,false);
        test(Sum(Restock.Build(scope,o,Calc(),N),"bag",400)==2 && Sum(Planner.Build(scope,o,N,recipes:recipes),"bag",400)==2,
            "no-refill rule wins in both paths");
        var partial=new StockIndex(scope,k=>k!="A");
        test(partial.Find(200).Any() && partial.Stock(200)==0 && SupplyTree.Calculate(partial,o,recipes).Needs[400]==8,
            "search can locate out-of-scope material without spending it");
        recipes[400]=[new(5,400,1,new(){{200,1}})];
        test(Calc().Error!="" && Planner.Build(scope,o,N,recipes:recipes).Warnings[0].StartsWith("预览未应用"),"cycle cannot dispatch");
        var cold=M(661);var handy=M(660,10);var fixedBird=M(662) with {Group=7};
        var full=new Store("A","A",[handy],default);
        var flexible=new Options{Routes=new(){{6,"A"},{7,"bird"}},Handy=[660]};
        var q=Planner.Build([S("bag",cold),full,new Store("bird","bird",[fixedBird],default)],flexible,N);
        test(q.Result["A"][0]==handy && q.Result["bag"][0]==cold && q.Result["bird"][0]==fixedBird && q.WarehouseSort,
            "handy overflow does not withdraw extra stock or displace the bird assignment");
        var availableBird=Planner.Build([S("bag",cold),full,S("bird")],new Options{Routes=new(){{6,"A"}}},N);
        test(availableBird.Result["bag"].All(x=>x==null) && availableBird.Result["bird"].Contains(cold) &&
            availableBird.Result["A"][0]==handy,"bag fallback tries free unassigned bird slots first");
        flexible.Strict.Add("A");
        test(Planner.Build([S("bag",cold),full],flexible,N).Result["A"][0]==handy,"strict destination never used for fallback exchange");
        var cleared=Planner.Build([S("bag",cold),S("A"),S("bird",handy)],new(),N);
        test(cleared.Result["bag"].All(x=>x==null) && cleared.Result["bird"].All(x=>x==null) &&
             cleared.Result["A"].OfType<Stack>().Count()==2,"unassigned stacks use free retainer space before bag or bird");
    }
}
