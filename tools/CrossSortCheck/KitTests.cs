using CrossSort;
using Stack=CrossSort.Stack;

internal static class KitTests
{
    internal static void Run(Action<bool,string> test)
    {
        static Stack M(uint id,int n=1,bool hq=false)=>new(id,hq,n,99,6);
        static Store S(string key,params Stack?[] slots)=>new(key,key,slots,default);
        static string N(uint id)=>id.ToString();
        {
            var flowPrefs=new Options{Kits=[new(){Active=true,Items=new(){
                [201]=new(10,10,0),[202]=new(4),[203]=new(2),[204]=new(3),[205]=new(9)}}],NoBag=[204]};
            var band=flowPrefs.KitGoals()[201].BandGoal(201,4);
            var d=Restock.Count(new([S("bag"),S("A",M(201,20))],_=>true),flowPrefs,201,band.Target,band.Exact);
            var inverse=new KitAmount(10,0,10).BandGoal(201,4);
            var inverted=Restock.Count(new([S("bag"),S("A",M(201,20,true))],_=>true),flowPrefs,201,inverse.Target,inverse.Exact);
            test(d is {Nq:4,Hq:0,Short:10} && inverted is {Hq:4,Nq:0,Short:10},
                "Stock band protects independent floor without replacing kit quality");
            test(!ProductionPlan.MayGather(false,false,1,1) && ProductionPlan.MayGather(true,false,1,1) &&
                ProductionPlan.MayGather(false,false,1,0) && !ProductionPlan.MayGather(true,true,1,0),
                "No wasted gathering for blocked crafts or repeated submissions");
            var progress=new PartnerProgress();
            test(progress.Observe("1",100)=="1" && progress.Observe("1",180100).Contains("未见进度") &&
                progress.Observe("2",190000)=="2","Remote progress warns without cancelling long jobs");
            test(new CraftStatus(true,true,true,false,false).Block=="" &&
                 new CraftStatus(true,true,true,null,false).Block!="" && new CraftStatus(true,true,true,true,false).Block!="",
                 "Vulcan tolerates idle Artisan only when explicitly reported idle");
            var kit=flowPrefs.KitBatch(null);
            var flowBag=new StockIndex([S("bag",M(201,6,true),M(201,10),M(202,1),M(205,9))],_=>true);
            Dictionary<uint,List<Formula>> flowRecipes=new(){
                [201]=[new(21,201,3,new(){{210,2}})],[202]=[new(22,202,1,new(){{210,1}})],
                [210]=[new(23,210,2,new(){{220,3}})]};
            Dictionary<uint,string> skipped=[];
            var orders=ProductionPlan.KitOrders(kit,flowBag,flowPrefs,flowRecipes,skipped);
            test(orders.Length==2 && orders.Single(x=>x.Recipe.Product==201).Times==2 &&
                orders.Single(x=>x.Recipe.Product==202).Times==3 && skipped.ContainsKey(203),
                "Kit flow uses post-withdrawal HQ gap and recipe yield, excludes blocked and unavailable recipes");
            var json="""{"ok":true,"finals":[{"itemId":202,"recipeId":22,"requestedItems":3,"plannedCrafts":3},{"itemId":201,"recipeId":21,"requestedItems":6,"plannedCrafts":2}],"precrafts":[{"itemId":210,"recipeId":23,"crafts":3}],"materials":[{"itemId":220,"required":9}]}""";
            var flowPlan=ProductionPlan.ParseList(orders,json,(id,_)=>flowRecipes.Values.SelectMany(x=>x).Single(x=>x.Id==id));
            var stock=new StockIndex([S("bag",M(210),M(220,5))],_=>true);
            var tree=flowPlan.Calculate(stock,flowPrefs);
            flowPlan.CheckExecutionPlan(tree,json);
            var split=ProductionPlan.Split(tree,stock,flowPrefs,_=>true);
            test(tree.Crafts[210]==3 && split.Gather[220]==9 && split.Missing.Count==0,
                "Kit flow combines shared intermediates and gathers up to absolute raw material target");
            bool reject=false;
            try{flowPlan.CheckExecutionPlan(tree,json.Replace("plannedCrafts\":3","plannedCrafts\":4"));}
            catch(InvalidOperationException){reject=true;}
            test(reject,"Kit flow rejects changed remote craft counts");
        }
        static int Count(Stack?[] slots,uint id)=>slots.OfType<Stack>().Where(x=>x.Id==id).Sum(x=>x.Count);
        static Plan Quick(List<Store> scope,Options o,QuickGoal? goal,Dictionary<uint,List<Formula>>? recipes=null)=>
            QuickStorage.Build(scope,o,N,Schedule.Copy(scope.ToDictionary(x=>x.Key,x=>x.Slots)),[],[],recipes,null,goal);
        CheckBackpack(test);
        {
            var shared=new Options{Kits=[new(){Active=true,Items=new(){{201,new(10,10)}}},
                new(){Active=true,Items=new(){{201,new(10)}}}]};
            var tree=shared.KitBatch().DirectNeeds();
            int Gap(Store pack,Store warehouse,int reserve=0)
            {
                var trial=Restock.Rehearse([pack,warehouse],shared,tree,N,reserve);
                return Restock.ProjectedGaps(trial.Plan,shared,tree)[201];
            }
            var nq=S("A",M(201,10));var hq=S("A",M(201,10,true));
            test(Gap(S("bag",M(600)),nq)==10 && Gap(S("bag",M(600),null),nq,1)==10 &&
                Gap(S("bag",M(600),null),nq)==10 && Gap(S("bag",M(600),null),hq)==0 &&
                Gap(S("bag",M(201,3,true),null),S("A",M(201,5,true)))==2,
                "Trip rehearsal counts a shared HQ and any target once after blocked, partial or full pickup");
        }
        foreach(bool high in new[]{true,false})
        {
            var strict=new Options{Rules=new(){{201,new(1,high?Quality.HqOnly:Quality.NqOnly)}},
                Kits=[new(){Active=true,Items=new(){{201,new(10)}}}]};
            List<Store> input=[S("bag",M(201,10,!high),null,null),S("A",M(201,10,high),null,null)];
            var strictPlan=Quick(input,strict,new(){Refill=true}).Result;
            test(strictPlan["bag"].OfType<Stack>().SingleOrDefault(x=>x.Hq==high)?.Count==10 &&
                 Count(strictPlan["bag"],201)==10 && strictPlan["A"].OfType<Stack>().Single()==M(201,10,!high),
                 $"Strict common quality does not keep surplus of the other grade ({high})");
            strict.Kits.Add(new(){Active=true,Items=new(){{201,new(5,high?0:5,high?5:0)}}});
            var opposite=Quick([S("bag",M(201,12,!high),M(201,10,high),null),S("A",new Stack?[3])],
                strict,new(){Refill=false}).Result;
            test(opposite["bag"].OfType<Stack>().Single(x=>x.Hq==high).Count==10 &&
                 opposite["bag"].OfType<Stack>().Single(x=>x.Hq!=high).Count==5,
                $"An explicit opposite grade still protects its own minimum without absorbing surplus ({high})");
        }
        var a=SupplyKit.Capture("raid",[M(100,4),M(100,3),M(100,6,true),M(10),M(101) with{Locked=true}]);
        test(!a.Active && a.Items.Count==1 && a.Items[100]==new KitAmount(13,6,7),"Kit capture preserves mixed grades and ignores protected slots");
        var capture=new Options{NoBag=[102]};
        Stack?[] source=[M(100,3),M(100,6,true),M(102),M(103),M(100) with{Locked=true}];
        var copied=capture.CaptureBagKit(source,id=>id is 100 or 102);
        var pick=new KitCopyDraft(capture.CaptureBagKit(source,null),id=>id==100);
        test(pick.Selected.Count==0 && pick.Visible(N).SequenceEqual(new uint[]{100,103}) &&
             pick.Build(pick.Source)==null,"Kit copy starts empty and includes non-products");
        pick.Filter=2;pick.Selected.UnionWith(pick.Visible(N));
        pick.Filter=1;pick.Query="100";pick.Selected.UnionWith(pick.Visible(N));
        pick.Filter=3;pick.Query="";
        test(pick.Visible(N).Count()==2 && pick.Build(pick.Source) is {Active:false} selection &&
             selection.Items[100]==new KitAmount(9,6,3) && selection.Items.ContainsKey(103) && capture.Kits.Count==0,
             "Kit copy keeps selections across filters, preserving grades without changing settings");
        pick.Selected.Remove(100);
        test(pick.Build(pick.Source)?.Items.Keys.SequenceEqual(new uint[]{103})==true &&
             pick.Build(copied)==null && pick.Build(SupplyKit.Capture("",[M(103,2)]))==null,
             "Kit copy permits just a non-product, rejects changed or unavailable picks");
        test(capture.CaptureBagKit(source,null).Items.Keys.Order().SequenceEqual(new uint[]{100,103}) &&
            capture.CaptureBagKit(source,_=>false).Items.Count==0,"Kit full copy opt-in and empty recipe filter");
        test(copied.Items.Count==1 && copied.Items[100]==new KitAmount(9,6,3),
            "Kit craftable copy filters non-products and no-bag items while retaining exact quality amounts");
        a.Active=true;
        var b=new SupplyKit{Name="food",Active=true,Items=new(){{100,new(9,9)},{102,new(1)},{103,new(2)}}};
        Options o=new(){Kits=[a,b],Rules=new(){{103,new(1,Refill:false)}},NoBag=[102]};
        var batch=o.KitBatch();
        test(o.KitGoals()[100]==new KitAmount(16,9,7) && batch.FromKit && !batch.Pickup!.ContainsKey(102),"Kit union takes maximum by grade and excludes no-bag items");
        var bag=S("bag",M(100,5),M(100,4,true),null,null,null);
        var store=S("A",M(100,2),M(100,5,true),M(102),M(103,3));
        var plan=Restock.Build([bag,store],o,batch.DirectNeeds(),N);
        test(plan.Result["bag"][0]==M(100,7) && plan.Result["bag"][1]==M(100,9,true) &&
            plan.Result["A"][2]==M(102) && plan.Result["A"][3]==M(103,3),"Kit restock honours exact grades and refill prohibition");
        var trip=Restock.ForNotebook([bag,store],o,batch,N,out var shortages);
        test(trip.RetainerVisits==1 && shortages.Count==1 && trip.Goal["bag"].SequenceEqual(plan.Result["bag"]),"Kit uses existing verified replenishment route");
        var prefs=Newtonsoft.Json.JsonConvert.DeserializeObject<Options>(Newtonsoft.Json.JsonConvert.SerializeObject(o))!;
        prefs.NormalizeKits();
        test(prefs.Kits.Count==2 && prefs.KitGoals()[100]==o.KitGoals()[100] && prefs.WithoutBagRequests().Kits.Count==0,"Kit per-character roundtrip and transit-only isolation");
        var food=new SupplyKit{Active=true,Items=new(){{100,new(7)}}};
        {
            var common=new Rule(0,Quality.HqFirst,true,false,3);
            var old=new Options{Rules=new(){{100,common},{101,new(1)}},Handy=[100,105],NoBag=[102],
                Kits=[new(){Active=true,Items=new(){{100,new(7)},{102,new(5)},{103,new(4)}}},
                    new(){Active=true,Items=new(){{100,new(8)}}},new(){Items=new(){{104,new(8)}}}]};
            string before=Newtonsoft.Json.JsonConvert.SerializeObject(old);
            var restored=Newtonsoft.Json.JsonConvert.DeserializeObject<Options>(before)!;
            var rows=restored.BagPreferences().ToDictionary(r=>r.Id);
            test(rows.Keys.Order().SequenceEqual(new uint[]{100,101,103,105}) &&
                 rows[100].Common==common && rows[100].Kit?.Total==8 && rows[100].Handy &&
                 restored.BagPreferences(true).Select(r=>r.Id).Order().SequenceEqual(new uint[]{100,105}) &&
                 Newtonsoft.Json.JsonConvert.SerializeObject(restored)==before,
                 "Bag preferences merge sources without modifying old rules, disabled kits or conflicts");
            restored.SetHandy(100,false);
            restored.Kits[1].Active=false;
            var remaining=restored.BagPreferences().Single(r=>r.Id==100);
            test(!remaining.Handy && remaining.Common==common && remaining.Kit?.Total==7 &&
                restored.BagPreferences(true).Single().Id==105,
                "Bag preferences toggle and list deactivation preserve pinned favorite and other goals");
        }
        var overlap=new Options{Handy=[100],Rules=new(){{100,new(0,Pin:1)}},Kits=[food]};
        List<Store> onHand=[S("bag",M(100,9),null,null),S("A",M(100,4),null)];
        foreach(bool enabled in new[]{true,false})
        {
            overlap.SetHandy(100,enabled);
            var held=Planner.Build(onHand,overlap,N);
            test(held.Result["bag"][1]==M(100,9) && Count(held.Result["bag"],100)==9 &&
                held.Result["A"].Contains(M(100,4)) && overlap.KitBatch().Pickup![100]==7,
                $"Handy {enabled} preserves pinned keep-existing without adding to kit quantities");
        }
        var rules=new Options{Kits=[food],Rules=new(){{100,new(5)}},Targets=new(){{200,new(1,4)}}};
        rules.SetDestinations(6,["A"]);
        Dictionary<uint,List<Formula>> recipes=new(){{200,[new(1,200,1,new(){{100,2}})]}};
        List<Store> scope=[S("bag",M(100,20),M(101,30),null,null),S("A",null,null,null,null)];
        var full=Planner.Build(scope,rules,N,recipes:recipes);
        var quick=Quick(scope,rules,null,recipes);
        test(Count(full.Result["bag"],100)==8 && Count(quick.Result["bag"],100)==8 && rules.Rules[100].Amount==5,
            "Kit recipe and permanent keep share stock without rewriting rules");
        food.Items[100]=new(12);
        test(Count(Planner.Build(scope,rules,N,recipes:recipes).Result["bag"],100)==12 &&
            Count(Quick(scope,rules,null,recipes).Result["bag"],100)==12,"Kit minimum protects both quick and full sort");
        var returned=Quick(scope,rules,new(Returns:new Dictionary<uint,KitAmount>{{100,new(20)}}),recipes);
        var route=TransferPlanner.Build(scope,returned);
        test(route.Goal["bag"][0]==M(100,12) && route.Goal["bag"][1]==M(101,30) &&
            route.Visits.SelectMany(x=>x.Moves).All(x=>x.Item.Id==100),"Kit return is scoped to selected IDs and protects other active needs");
        List<Store> mixed=[S("bag",M(100,8),M(100,5,true),null,null),S("A",null,null,null,null)];
        food.Items[100]=new(5,5);
        foreach(var allocation in new[]{Quick(mixed,rules,null,recipes),Planner.Build(mixed,rules,N,recipes:recipes)})
            test(Count(allocation.Result["bag"],100)==8 && allocation.Result["bag"].Contains(M(100,5,true)),
                "Kit exact HQ shares grade-neutral favorite and recipe");
        var gradeReturn=Quick(mixed,new(),new(Returns:food.Items));
        test(gradeReturn.Result["bag"][0]==M(100,8) && gradeReturn.Result["bag"][1]==null,
            "Kit HQ-only return leaves NQ in bag");
        var any=new SupplyKit{Active=true,Items=new(){{100,new(10)}}};
        var combined=new Options{Kits=[any,food]};
        combined.SetDestinations(6,["A"]);
        List<Store> shortage=[S("bag",M(100,10),null),S("A",null,null)];
        foreach(var allocation in new[]{Quick(shortage,combined,null),Planner.Build(shortage,combined,N)})
            test(Count(allocation.Result["bag"],100)==10,"Kit missing HQ cannot displace an active any-grade minimum");
        var exact=new Options{Kits=[food]};
        exact.SetDestinations(6,["A"]);
        test(Count(Quick(shortage,exact,null).Result["bag"],100)==0,"Kit exact HQ alone does not reserve NQ");
        var available=new StockIndex([S("bag",null,null),S("A",M(100,10))],_=>true);
        var wanted=combined.KitBatch();
        test(Restock.Count(available,combined,100,10,wanted.Mix![100])==new Restock.Demand(0,10,0,5) &&
            wanted.ShortKinds(available,combined)==1,"Kit restock covers flexible minimum but still reports missing HQ");
        any.Items[100]=new(5);
        var retireNq=Quick(mixed,new(){Kits=[any]},new(Returns:new Dictionary<uint,KitAmount>{{100,new(8,0,8)}}));
        test(retireNq.Result["bag"][0]==null && retireNq.Result["bag"][1]==M(100,5,true),
            "Kit return credits non-returnable HQ against any-grade quota first");
        var transit=Planner.Build([S("bag",M(100,5),null),S("A",null,null)],new(){Kits=[any]},N,originalBag:[M(101),null]);
        test(transit.Result["A"].Contains(M(100,5)) && Count(transit.Result["bag"],100)==0,
            "Kit does not keep temporary cargo after a deposit or recovery");
        List<Store> crowded=[S("bag",M(110,15),M(110,20),M(111),M(112),M(113)),S("A",null,null),S("B",M(112,25),null)];
        var target=new QuickGoal(2);
        var local=QuickStorage.LocalGoal(crowded[0],new(),new(1));
        test(local!=null && TransferPlanner.Forecast([crowded[0]],local).RetainerVisits==0 &&
            QuickStorage.LocalGoal(crowded[0],new(),target)==null && crowded[0].Slots[0]==M(110,15),
            "Kit local free goal skips missing remote inventory only when bag merges suffice");
        var space=Quick(crowded,new(),target);
        var path=TransferPlanner.Build(crowded,space);
        test(path.Count==2 && path.Visits[0].Key=="bag" && path.RetainerVisits==1 && path.Goal["B"][0]==M(112,26) &&
            path.Goal["bag"].Count(x=>x==null)==2 && path.Target==target,"Kit free space merges locally then matches remote stack and stops exactly at target");
        var stable=path.Goal.Select(x=>S(x.Key,x.Value)).ToList();
        test(Quick(stable,new(),target).Inbound!.Count==0,"Kit free goal is idempotent");
        var guard=new Options{Rules=new(){{111,new(Pin:2)}},Kits=[new(){Active=true,Items=new(){{113,new(1)}}}]};
        var limited=Quick(crowded,guard,new(5));
        test(limited.Warnings.Count>0 && limited.Result["bag"][2]==M(111) && limited.Result["bag"][4]==M(113),
            "Kit unreachable free goal does not evict pinned or protected supplies");
        var run=new TransferRun(TransferPlanner.Forecast(crowded,space),1,2)
            {UsingPreview=true,Executing=true,AutoRecover=true,Visit=1,Completed=1};
        run.Path.Visits[0].Moves.Single().Apply(run.Expected);
        var reward=run.Expected["bag"].ToArray();reward[3]=M(120);
        test(run.TryRecover(500,PreviewDrift.Bell),"Kit free target enters recovery after bell reward");
        run.FinishReread(1200);
        var observed=run.RefreshScope(reward,null);
        run.BeginReplan(1400);
        var after=observed.Select(x=>S(x.Key,x.Value)).ToList();
        var resumed=run.Replan(observed,Quick(after,new(),path.Target));
        test(resumed.Target==target && resumed.Goal["bag"].Count(x=>x==null)==2,"Kit recovery keeps confirmed free target");
        var choice=new SortChoice();
        var defaults=new Options{FreeByDefault=true,FreeSlotTarget=25};
        choice.Select(false,false);
        test(choice.Goal(defaults)==null,"Kit free default allows one-time full sort");
        choice.Reset();
        test(choice.Goal(defaults)?.FreeSlots==25 && choice.Goal(new(){TransitOnly=true,FreeByDefault=true})==null,"Kit default restores without overriding transit");
        {
            test(StockHints.MatchesTitle("宇宙地板块","宇宙地板块") &&
                StockHints.MatchesTitle("宇宙地板块"," 宇宙地板块 \uE03C") &&
                !StockHints.MatchesTitle("宇宙地板块","宇宙地板块（旧）") &&
                !StockHints.MatchesTitle("宇宙地板块","") && !StockHints.MatchesTitle("宇宙地板块","宇宙地板"),
                "Inline hint verifies exact visible title with optional quality glyph");
            byte[] shop=[2,19,2,4,3,.."[商店贩售]\n[市场]\n价格 198"u8];
            static string Visible(byte[] bytes)=>new Lumina.Text.ReadOnly.ReadOnlySeString(bytes).ToString().Replace("\r","");
            static byte[] Color(string text,uint color=45)=>new Lumina.Text.SeStringBuilder()
                .PushColorType(color).Append(text).PopColorType().ToArray();
            byte[] single=StockHints.Section([new("背包",999)],0,false,StockHintMode.Always);
            test(Visible(single)=="\n\n[跨仓整理]\n　背包 999" &&
                single.AsSpan().SequenceEqual([.."\n\n[跨仓整理]\n　背包 "u8,..Color("999")]),
                "Inline hint dark matter uses a single indented row and restores native color");
            byte[] part=StockHints.Section([new("背包",1),new("甲仓\0\u0002",85,true)],0,false,StockHintMode.Always);
            var description=StockHints.Append(shop,part)!;
            test(description.AsSpan(0,shop.Length).SequenceEqual(shop) && description[^1]==0 &&
                !part.Contains((byte)0) && part.AsSpan().SequenceEqual([.."\n\n[跨仓整理]"u8,..Color("（含缓存）",3),
                    .."\n　合计 "u8,..Color("86"),.."　背包 "u8,..Color("1"),.."　甲仓 "u8,..Color("85")]) &&
                Visible(part)=="\n\n[跨仓整理]（含缓存）\n　合计 86　背包 1　甲仓 85",
                "Inline hint preserves native payloads and summarizes only occupied locations");
            var both=StockHints.Section([new("背包",2),new("鸟包",3)],3,true,StockHintMode.Always);
            test(Visible(both)=="\n\n[跨仓整理]（未读全）\n　已读 5　NQ 2　HQ 3\n　背包 2　鸟包 3" &&
                StockHints.Section([],0,true,StockHintMode.Owned).Length==0,
                "Inline hint distinguishes partial totals and mixed quality");
            var collection=new StockHints.Collection(2,true,true);
            test(Visible(StockHints.Section([],0,false,StockHintMode.Owned,collection))==
                "\n\n[跨仓整理]（含缓存）\n　投影台 2　收藏柜已收录" &&
                StockHints.Section([],0,false,StockHintMode.Off,collection).Length==0,
                "Gallery inline hints respect display modes and omit fake zero stock");
            test(Visible(StockHints.Section([new("背包",2),new("鸟包",3)],3,false,StockHintMode.Always,collection))==
                "\n\n[跨仓整理]（含缓存）\n　合计 5　NQ 2　HQ 3\n　背包 2　鸟包 3\n　投影台 2　收藏柜已收录",
                "Gallery inline collection line remains outside warehouse totals");
            var many=StockHints.Section([new("第一名雇员",999),new("第二名雇员",999),new("第三名雇员",999)],0,false,StockHintMode.Always);
            test(Visible(many).Contains("\n　第三名雇员 999"),"Inline hint wraps between locations");
            byte[] tail="\n[其他插件] 交易记录"u8.ToArray();
            byte[] changed=[..description[..^1],..tail];
            test(StockHints.Remove(changed,part)!.SequenceEqual(shop.Concat(tail).Append((byte)0)) &&
                StockHints.Remove("另一件物品"u8,part)==null && StockHints.Remove([..changed,..part],part)==null,
                "Inline hint release keeps later additions and ignores unrelated or ambiguous text");
            test(StockHints.Append(changed,part)==null && StockHints.Append([],part)==null &&
                StockHints.Append(new byte[8193],part)==null && StockHints.Append([65,0,66],part)==null,
                "Inline hint rejects duplicates and unsafe fields");
        }
        test(StockHints.Item(1000100)==100 && StockHints.Item(500100)==100 && StockHints.Item(100)==100 &&
            StockHints.Item(2000000)==0 && StockHints.Item(ulong.MaxValue)==0,"Kit native hover item normalization");
        static Options ReadHint(int value)=>Newtonsoft.Json.JsonConvert.DeserializeObject<Options>(
            $"{{\"StockHints\":{value},\"InlineStockHints\":false}}")!;
        var legacy=ReadHint(0);
        test(ReadHint(1).StockHints==StockHintMode.Off && ReadHint(2).StockHints==StockHintMode.Owned &&
            ReadHint(3).StockHints==StockHintMode.Always,"Inline hint preserves explicit display settings from disk");
        test(legacy.StockHints==StockHintMode.Always && StockHints.Show(legacy.StockHints,0) &&
            !StockHints.Show(StockHintMode.Off,1) && !StockHints.Show(StockHintMode.Owned,0) &&
            StockHints.Show(StockHintMode.Owned,1),"Inline hint migrates Ctrl to automatic and respects off and owned modes");
    }
    private static void CheckBackpack(Action<bool,string> test)
    {
        static Stack M(uint id,int n,bool hq=false)=>new(id,hq,n,99,6);
        static ItemFacts Info(uint id)=>new(id,"item"+id,1,1,false,id==201?44:61,1,1,false,1,false,0,0,11);
        var o=new Options{FoodKitActive=true,Rules=new(){{201,new(5,Quality.HqOnly)},{202,new(0,Pin:0)},{203,new(12)}},
            Kits=[new(){Active=true,Items=new(){{201,new(3,3)},{204,new(2)}}}]};
        List<Store> scope=[new("bag","bag",[M(210,4),M(201,1,true),null,M(202,1),null,null],default),
            new("A","A",[M(201,12,true),M(203,20),M(211,3),null],default),
            new("bird","bird",[M(204,2),M(212,4)],default)];
        var goals=o.KitBatch(null,Info);
        test(goals.Pickup!.Count==2 && goals.Pickup[201]==5 && goals.Mix![201].RequiredHQ==5,
            "Kit flow built-in food list shares the bag rule floor with custom kits");
        Plan Try(QuickGoal goal)=>QuickStorage.Build(scope,o,id=>id.ToString(),
            Schedule.Copy(scope.ToDictionary(s=>s.Key,s=>s.Slots)),[],[],null,Info,goal);
        var p=Try(new(){Refill=true});
        var path=TransferPlanner.Forecast(scope,p);
        test(path.Quick && p.Result["bag"][3]?.Id==202 && p.Result["bag"][1]?.Count==5 &&
            p.Result["bag"].Any(x=>x?.Id==204) && !p.Result["bag"].Any(x=>x?.Id is 203 or 210 or 211 or 212) &&
            p.Result["A"].Any(x=>x?.Id==210),"Kit flow stores unmatched surplus, only takes kit items and preserves untouched slots");
        var arranged=Try(new(){Refill=true,Arrange=true});
        test(TransferPlanner.Forecast(scope,arranged).Goal["bag"][0]?.Id==202,"Kit flow optional pack honors pinned position");
        var limited=Try(new(4){Refill=true});
        test(limited.Result["bag"].Count(x=>x==null)>=4 && TransferPlanner.Forecast(scope,limited).Quick,
            "Kit flow reserves requested space even during refill");
        var storeOnly=Try(new());
        test(storeOnly.Result["bag"][1]?.Count==1 && storeOnly.Result["bird"][0]?.Count==2,
            "Kit flow can turn off all withdrawals");
        var prefs=Options.Defaults();
        int[] roots=prefs.Priority.Where(x=>prefs.ParentOf(x)==0).Take(3).ToArray();
        foreach(int id in roots)prefs.AssignDepot(id,"bird");
        var inserted=Options.InsertRows(roots,new HashSet<int>{roots[0]},roots[2],true)!;
        var priority=prefs.Priority.ToArray();
        prefs.SetLocalRows("bird",inserted);
        var saved=SortingPresets.Copy(prefs);
        var packed=Planner.Pack("bird",roots.Select(i=>M((uint)i,1) with{Group=i}).ToArray(),saved,null,null);
        test(saved.Priority.SequenceEqual(priority) && packed.Select(s=>s!.Group).SequenceEqual(inserted) &&
            saved.LocalRows("A",roots).SequenceEqual(roots) && Options.InsertRows(inserted,new HashSet<int>{roots[0]},roots[1],false)!.SequenceEqual(roots),
            "Depot drag changes one warehouse's physical order without changing matching priority");
    }
}
