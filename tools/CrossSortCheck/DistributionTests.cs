using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CrossSort;

internal static class DistributionTests
{
    internal static void Run(Action<bool,string> test)
    {
        var o=SortingPresets.Automatic();o.Normalize();
        test(!SortingPresets.Initialize(o,["A","B"]) && o.Routes.Count==0 && o.ValidTree() &&
            o.Priority.All(i=>o.PrimaryOf(i)=="auto"),"automatic board starts without fixed homes even after the roster arrives");
        static Store S(string key,params Stack?[] rows)=>new(key,key,rows,default);
        static Stack X(uint id,int group)=>new(id,false,1,1,group);
        static ItemFacts F(uint id)=>new(id,"sample"+id,1,1,false,id==302?34:61,1,1,id==302,1,false,0,0,id==302?0:11);
        int box=511;
        var x=X(300,box);var y=X(301,box);var z=X(302,101);
        var gifts=new[]{X(400,2),X(401,1),X(402,15),X(403,8),X(404,14)};
        List<Store> fresh=[S("bag",gifts.Cast<Stack?>().Concat(new Stack?[3]).ToArray()),S("A",new Stack?[5]),
            S("B",new Stack?[5]),S("C",new Stack?[5]),S("D",new Stack?[5])];
        var baseline=Planner.Build(fresh,o,i=>i.ToString());
        var cards=new ShelfAnalysis(o,baseline,fresh,true);
        AutomaticHomes(test);
        AutomaticExchanges(test);
        FullCycles(test);
        BagFallback(test);
        test(baseline.Result["A"].Contains(gifts[0]) && baseline.Result["B"].Contains(gifts[1]) &&
            baseline.Result["C"].Contains(gifts[2]) && baseline.Result["D"].Contains(gifts[3]) &&
            baseline.Result["bag"].All(x=>x==null) && baseline.Result["A"].Contains(gifts[4]) && o.Routes.Count==0,
            "shelf preset distributes new stock by the four-retainer layout without writing routes");
        test(cards.Shelves.Length==5 && cards.Shelves.All(s=>s.Rows.Sum(r=>r.Slots)==s.After) &&
            cards.Offers.Any(x=>x.Group==15 && x.Targets[0]=="C") && cards.Offers.All(x=>x.Slots>0) &&
            new ShelfAnalysis(o,baseline,fresh,false).Offers.Length==0,
            "shelf analysis counts each occupied slot once and only suggests present categories with complete stock");
        var custom=SortingPresets.Copy(o);
        custom.Strict.Add("bird");custom.TransitOnly=true;
        int special=custom.AddClass(new(){Name="染剂与幻化武器",Preset=false,Dyes=true,Glamour=true},"auto");
        var oldDye=X(450,special);
        List<Store> dedicated=[S("bag",new Stack?[4]),S("A",x,z),S("bird",oldDye,null)];
        var frozen=JsonConvert.SerializeObject(custom);
        var retain=Planner.Build(dedicated,custom,i=>i.ToString());
        var aware=new ShelfAnalysis(custom,retain,dedicated,true);
        test(retain.WarehouseSort && retain.Result["bird"].OfType<Stack>().Single()==oldDye &&
            aware.Offers.First().Group==special && aware.Offers.First().Targets[0]=="bird" &&
            frozen==JsonConvert.SerializeObject(custom),"shelf retains contents of an unassigned dedicated store and suggests its existing custom group");
        var restricted=Planner.Build([dedicated[0],S("A",oldDye,z),dedicated[2]],custom,i=>i.ToString());
        test(restricted.WarehouseSort && restricted.Result["bird"].OfType<Stack>().Count()==1 &&
            restricted.Result["A"].Contains(oldDye),"shelf never imports another copy into a strict store without an explicit route");
        custom.AssignDepot(special,"bird");
        var added=Planner.Build(dedicated,custom,i=>i.ToString());
        test(added.WarehouseSort && new ShelfAnalysis(custom,added,dedicated,true).Offers.All(r=>r.Group!=special),
            "shelf hides an accepted offer on the next analysis");
        var edited=SortingPresets.Copy(custom);
        edited.RemoveFromStore(special,"bird");
        List<Store> roomy=[dedicated[0],S("A",x,z,null),dedicated[2]];
        var cleared=Planner.Build(roomy,edited,i=>i.ToString());
        var afterRemoval=new ShelfAnalysis(edited,cleared,roomy,true);
        test(afterRemoval.Shelves.Single(s=>s.Key=="bird").Exclusions is [{Before:1,After:0,Status:"预计移出 1 格"}],
            "shelf exclusion identifies stock leaving the bird when a destination is open");
        test(cleared.WarehouseSort && cleared.Result["A"].Contains(oldDye) && cleared.Result["bird"].All(i=>i==null)
            && !edited.Accepts(oldDye,"bird") && afterRemoval.Offers.All(r=>r.Group!=special || !r.Targets.Contains("bird")),
            "shelf removes the last bird assignment, bypasses original-stock retention and rejects future deposits");
        var noSpace=Planner.Build(dedicated,edited,i=>i.ToString());
        var refused=new ShelfAnalysis(edited,noSpace,dedicated,true).Shelves.Single(s=>s.Key=="bird");
        test(refused.Exclusions is [{Before:1,After:1,Status:"原仓暂留 1 格"} held] && held.Reason.Contains("预览未应用") &&
            refused.Automatic.Length==0 && refused.Rows.Sum(r=>r.Slots)==refused.After && refused.After==1,
            "shelf distinguishes an infeasible exclusion from automatic placement without hiding occupied slots");
        var unread=new ShelfAnalysis(edited,cleared,roomy,false).Shelves.Single(s=>s.Key=="bird");
        test(unread.Exclusions is [{After:1} stale] && stale.Reason.Contains("库存未读全") &&
            unread.Automatic.Length==0,"shelf exclusion does not promise moves based on incomplete stock");
        var exceptionsOnly=SortingPresets.Copy(edited);
        test(new ShelfAnalysis.Exclusion(special,2,1,oldDye.Id,"").Status=="占用 2 → 1 格",
            "shelf exclusion never labels a reduced stack count as a verified move");
        exceptionsOnly.PreferItem(oldDye.Id,"bird");
        var pinnedItem=Planner.Build(roomy,exceptionsOnly,i=>i.ToString());
        var pinnedBird=new ShelfAnalysis(exceptionsOnly,pinnedItem,roomy,true).Shelves.Single(s=>s.Key=="bird");
        test(pinnedItem.WarehouseSort && pinnedBird.Exclusions is [{After:1} pinned] && pinned.Reason.Contains("单品指定") &&
            pinnedBird.Automatic.Length==0,"shelf distinguishes a single-item preference from an excluded class");
        {
            var blocked=SortingPresets.Copy(o);
            blocked.Strict.Add("bird");
            blocked.RemoveFromStore(12,"bird");
            blocked.SetPrimary(1,"A");
            var mergeable=new Stack(778,false,4,99,1);
            List<Store> tight=[S("bag",mergeable,null,null),S("A",mergeable),S("bird",x,null)];
            var partialPlan=Planner.Build(tight,blocked,i=>i.ToString());
            var remaining=new ShelfAnalysis(blocked,partialPlan,tight,true).Shelves.Single(s=>s.Key=="bird");
            test(partialPlan.PartialSort && remaining.Exclusions is [{Group:12,After:1,Sample:300} keptByCapacity] &&
                keptByCapacity.Reason.Contains("仅合堆") && remaining.Automatic.Length==0 && remaining.After==1 &&
                partialPlan.Result["A"].Single()?.Count==8,
                "shelf exclusion shows inherited retained stock when full warehouses only allow merges");
            var quickPlan=QuickStorage.Build(tight,blocked,i=>i.ToString(),tight.ToDictionary(s=>s.Key,s=>s.Slots.ToArray()),[],[],null,null);
            var quickShelf=new ShelfAnalysis(blocked,quickPlan,tight,true).Shelves.Single(s=>s.Key=="bird");
            test(quickShelf.Exclusions is [{After:1} unchanged] && unchanged.Reason.Contains("背包整理") &&
                quickShelf.Automatic.Length==0,"shelf distinguishes a deposit-only preview from a complete redistribution");
        }
        test(!noSpace.WarehouseSort && noSpace.Result["bird"].Contains(oldDye) &&
            new ShelfAnalysis(edited,noSpace,dedicated,true).Summary(aware).Contains("无法生成"),
            "shelf refuses an impossible exclusion without changing stock or claiming success");
        test(afterRemoval.Summary(aware).Contains("布局有变化") &&
            new ShelfAnalysis(edited,cleared,roomy,true).Summary(afterRemoval).Contains("均无变化") &&
            new ShelfAnalysis(edited,cleared,roomy,false).Summary(aware).Contains("未读全"),
            "shelf analysis distinguishes unchanged, incomplete and changed layouts");
        var future=new SpecialDraft(edited);
        future.Rules.SetPrimary(future.Id,"bird");
        future.Pick(edited,F(920),true);
        future.Rule.Name="未来物品";
        future.Commit(edited);
        var emptyPlan=Planner.Build(roomy,edited,i=>i.ToString());
        var emptyCard=new ShelfAnalysis(edited,emptyPlan,roomy,true).Shelves.Single(c=>c.Key=="bird");
        var laterItem=X(920,edited.Classify(F(920),false));
        var later=Planner.Build([dedicated[0],S("A",x,z,laterItem),dedicated[2]],edited,i=>i.ToString());
        test(emptyCard.Rows.Any(r=>r.Group==future.Id && r.Slots==0 && r.Assigned) &&
            later.WarehouseSort && later.Result["bird"].Contains(laterItem) && later.Result["A"].Contains(oldDye),
            "shelf saves an absent item, shows a zero-slot group and exchanges it with the removed bird contents when acquired");
        var restoredShelf=SortingPresets.Preview(SortingPresets.Export(edited,["A"],false),["A"],_=>true).Result;
        test(restoredShelf.Avoids(special,"bird") && restoredShelf.Assigned(future.Id,"bird") && restoredShelf.Classify(F(920),true)==future.Id,
            "shelf exclusions and absent item choices survive a preset round trip");
        restoredShelf.AssignDepot(special,"bird");
        test(!restoredShelf.Avoids(special,"bird") && restoredShelf.Accepts(oldDye,"bird"),"shelf reassigning explicitly clears exclusion");
        var limits=SortingPresets.Copy(o);
        limits.SetDestinations(12,["A","B","bird"]);
        limits.RemoveFromStore(box,"A");
        test(limits.Destinations(box).SequenceEqual(["B","bird"]) && limits.Assigned(12,"A") && limits.Avoids(box,"A"),
            "shelf removal detaches a child without losing backups or changing parent");
        limits.FollowRoute(box);
        test(!limits.Avoids(box,"A") && limits.Assigned(box,"A"),"shelf returning to parent clears the child exception");
        var recommended=SortingPresets.Copy(o);
        recommended.AssignDepot(12,"A");
        recommended.RecommendedRoutes[12]=true;
        recommended.RemoveFromStore(box,"bird");
        test(recommended.Recommended(box) && recommended.PrimaryOf(box)=="A" && recommended.Avoids(box,"bird") &&
            !recommended.Avoids(12,"bird"),"shelf exclusion does not pin another warehouse or change its parent");
        recommended.ClearRecommendations();
        test(recommended.PrimaryOf(box)=="auto" && recommended.Avoids(box,"bird") &&
            !recommended.Accepts(x,"bird"),"shelf exclusion survives clearing inherited recommendations");
        recommended.AllowStore(box,"bird");
        test(!recommended.Avoids(box,"bird") && recommended.PrimaryOf(box)=="auto" && recommended.Accepts(x,"bird"),
            "shelf restoring acceptance leaves placement automatic");
        var flex=SortingPresets.Copy(o);
        flex.RemoveFromStore(box,"A");
        foreach(var mode in Enum.GetValues<StorageMode>())
        {
            flex.StorageMode=mode;
            var result=Planner.Build([S("bag",new Stack?[3]),S("A",x,z),S("B",y,null)],flex,i=>i.ToString(),F);
            test(result.WarehouseSort && result.Result["A"].Contains(z) && result.Result["B"].Contains(x) &&
                result.Result["B"].Contains(y),"shelf exclusion survives automatic placement in "+mode);
        }
        var exceptions=SortingPresets.Copy(o);
        var prepared=SortingPresets.Copy(o);
        prepared.AssignDepot(2,"A");
        var staged=new ShelfProposal();
        Plan PreviewDraft(Options rules)=>Planner.Build(fresh,rules,i=>i.ToString());
        SelectiveProposal(test,fresh,prepared);
        string original=JsonConvert.SerializeObject(prepared);
        staged.Analyze(prepared,fresh,PreviewDraft);
        test(staged.CanApply && staged.AutomaticCount>10 && !staged.Rules.Recommended(2) &&
            staged.Rules.Recommended(1) && staged.Rules.PrimaryOf(1)=="B" &&
            staged.Rules.RecommendedRoutes.Keys.All(id=>staged.Rules.PrimaryOf(id)!="bag"),
            "proposal generates per-purpose recommendations and respects a manual group");
        staged.Place(1,"C");staged.Analyze(prepared,fresh,PreviewDraft);
        staged.Analyze(prepared,fresh,PreviewDraft);
        test(staged.Rules.PrimaryOf(1)=="C" && !staged.Rules.Recommended(1) &&
            JsonConvert.SerializeObject(prepared)==original && staged.Report.Source.Result["C"].Contains(gifts[1]),
            "proposal drag survives another analysis with no change to saved rules");
        staged.Apply(prepared);
        var reopened=JsonConvert.DeserializeObject<Options>(JsonConvert.SerializeObject(prepared))!;
        reopened.Normalize();
        test(reopened.PrimaryOf(1)=="C" && !reopened.Recommended(1) && reopened.Recommended(15),
            "proposal saves recommendations separately from manual choices across reload");
        var rerun=new ShelfProposal();
        rerun.Analyze(reopened,fresh,PreviewDraft);
        test(rerun.Rules.PrimaryOf(1)=="C" && !rerun.Rules.Recommended(1) && rerun.Rules.PrimaryOf(2)=="A",
            "proposal subsequent analysis retains both manual routes");
        var fill=SortingPresets.Copy(o);
        fill.SetDestinations(12,["A"]);fill.Strict.Add("B");
        int backup=fill.AddClass(new(){Name="备用箱",Preset=false,Types=[61],Contains="sample300"},"B");
        fill.MoveNear(backup,14);
        ItemFacts Crate(uint id)=>F(id) with {LiveGroup=12,Limit=10};
        ItemGroupActions(test,Crate);
        test(fill.Classify(Crate(300),false)==backup && fill.Classify(Crate(301),false)==box,
            "priority custom beats an earlier preset only for matched items");
        fill.Classes[backup].AfterPreset=true;
        var crate=new Stack(300,false,8,10,fill.Classify(Crate(300),false));
        test(crate.Group==box && fill.Supplements(crate,Crate(300)).SequenceEqual(["B"]) &&
            !fill.Accepts(y,"B",Crate(301)) && fill.Accepts(crate,"B",Crate(300)),
            "supplement keeps preset classification, reserves strict backup only for matching items");
        foreach(int start in new[]{0,7,10})
        {
            List<Store> inventory=[S("bag",crate,null,null),S("A",new Stack?[]{start==0?null:crate with {Count=start}}),S("B",null,null)];
            foreach(bool depositOnly in new[]{false,true})
            {
                var handled=Deposits.Build(inventory,fill,i=>i.ToString(),[],new Dictionary<Cell,Stack>(),Crate,quick:depositOnly);
                int Qty(string key)=>handled.Result[key].OfType<Stack>().Sum(x=>x.Count);
                test(Qty("A")==Math.Min(10,start+8) && Qty("B")==Math.Max(0,start+8-10) && Qty("bag")==0,
                    $"supplement A before B, A already has {start}/10, quick={depositOnly}");
                var card=new ShelfAnalysis(fill,handled,inventory,true,Crate).Shelves.Single(s=>s.Key=="B");
                int used=start==0?0:1;
                test(card.AfterGroups.GetValueOrDefault(backup)==used && card.Rows.Single(r=>r.Group==backup).Slots==used &&
                    card.Rows.Sum(r=>r.Slots)==card.After && !card.AfterGroups.ContainsKey(box),
                    $"supplement occupancy credited only to receiving group start={start}, quick={depositOnly}");
            }
        }
        var multiple=SortingPresets.Copy(fill);
        int second=multiple.AddClass(new(){Name="第二补位",Preset=false,AfterPreset=true,Types=[61],Grade=2},"C");
        test(multiple.Supplements(crate,Crate(300)).SequenceEqual(["C","B"]) &&
            multiple.Supplements(crate with {Hq=true},Crate(300)).SequenceEqual(["B"]),
            "supplement order respects priority and grade");
        multiple.MoveNear(second,backup);
        test(multiple.Supplements(crate,Crate(300)).SequenceEqual(["B","C"]),
            "supplement priority can be reordered");
        multiple.SetNoBag(300,true,"B");
        List<Store> specific=[S("bag",crate,null,null),S("A",null,null),S("B",null,null)];
        foreach(bool depositOnly in new[]{false,true})
        {
            var planForItem=Deposits.Build(specific,multiple,i=>i.ToString(),[],new Dictionary<Cell,Stack>(),Crate,quick:depositOnly);
            test(planForItem.Result["B"].Contains(crate) && planForItem.Result["A"].All(x=>x==null),
                $"supplement strict store accepts a matching single-item override, quick={depositOnly}");
        }
        var extraCopy=SortingPresets.Preview(SortingPresets.Export(fill,["A","B"],false),["A","B"],_=>true).Result;
        test(extraCopy.Classes[backup].AfterPreset && extraCopy.Classify(Crate(300),false)==box &&
            extraCopy.Supplements(crate,Crate(300)).Single()=="B","supplement preference survives preset export");
        fill.AssignItem(301,backup);
        test(fill.Classify(Crate(301),false)==box && fill.Supplements(y,Crate(301)).Single()=="B",
            "supplement individual optional item still uses the preset first");
        fill.RemoveClass(backup);
        test(fill.Classify(Crate(300),false)==box && !fill.ItemGroups.ContainsKey(301) &&
            !fill.Supplements(crate,Crate(300)).Any(),"supplement removal releases item rules and keeps preset");
        exceptions.PreferItem(gifts[2].Id,"A");
        exceptions.SetDestinations(103,["D"]);
        exceptions.KeepInBag(404,new(1,Pin:5));
        var explicitPlan=Planner.Build(fresh,exceptions,i=>i.ToString());
        test(explicitPlan.Result["bag"][5]?.Id==404 && explicitPlan.Result["A"].Contains(gifts[2]) &&
            explicitPlan.Result["D"].Contains(gifts[1]) && new ShelfAnalysis(exceptions,explicitPlan,fresh,true).Offers.All(r=>r.Group!=15),
            "shelf respects protected quantities, class overrides and single-item destinations");
        List<Store> scope=[S("bag",new Stack?[5]),S("A",x,z),S("B",y,null)];
        var facts=new uint[]{300,301,302}.ToDictionary(i=>i,F);
        var initial=Planner.Build(scope,o,i=>i.ToString(),F);
        test(initial.Result["B"].OfType<Stack>().Count(i=>i.Group==box)==2 && initial.Result["A"].Contains(z) &&
            initial.Result["bag"].All(i=>i==null),"automatic board uses an actual vacancy without evicting the unrelated item from A");
        var policy=SortingPresets.Copy(o);
        Plan Repack()=>Planner.Build(scope,policy,i=>i.ToString(),F);
        policy.StorageMode=StorageMode.Minimal;
        var minimal=Repack();
        test(minimal.Result["A"].Contains(x) && minimal.Result["A"].Contains(z) && minimal.Result["B"].Contains(y),
            "storage mode minimal preserves both existing warehouses and avoids changing unrelated stock");
        policy.StorageMode=StorageMode.Together;
        var together=Repack();
        test(together.Result["A"].Contains(x) && together.Result["A"].Contains(y) && together.Result["B"].Contains(z),
            "storage mode together can exchange items to concentrate a family");
        policy.AllowExchanges=false;
        test(Repack().Result["A"].Contains(z),"storage mode explicit exchange policy overrides the selected mode");
        var oldFormat=JObject.FromObject(policy);
        foreach(var key in new[]{"StorageMode","AllowExchanges","ItemHomes","SuggestPreferences"})oldFormat.Remove(key);
        var legacy=oldFormat.ToObject<Options>()!;
        legacy.Normalize();
        test(legacy.StorageMode==StorageMode.Smart && legacy.AllowExchanges==null && legacy.ItemHomes.Count==0 &&
            legacy.Priority.SequenceEqual(policy.Priority) && legacy.ValidTree(),"legacy profiles receive smart defaults with original classification order");
        policy.PreferItem(x.Id,"B");
        policy.SetDestinations(box,["A"]);
        foreach(var mode in Enum.GetValues<StorageMode>())
        {
            policy.StorageMode=mode;
            var planned=Repack();
            var summary=new Distribution(policy,planned,true,scope);
            test(planned.Result["B"].Contains(x) && planned.Result["A"].Contains(y) &&
                !summary.Outside.ContainsKey(box) && !summary.Split.Contains(box) && !policy.Exchanges,
                "storage mode "+mode+" respects single-item decisions over group, and keeps custom settings");
        }
        var imported=SortingPresets.Preview(SortingPresets.Export(policy,["A","B"],true),["C","D"],_=>true);
        test(imported.Result.HomeFor(x.Id)=="D" && !SortingPresets.Export(policy,["A","B"],false).Contains("\"Homes\""),
            "storage mode single-item destinations export only by opt-in and use roster ordinals");
        policy.PreferItem(x.Id,null);
        test(Repack().Result["A"].Contains(x) && policy.PrimaryOf(box)=="A","canceling an item preference restores its class");
        var kept=x with{Count=70,Limit=99,Hq=true};
        var normal=kept with{Count=32,Hq=false};
        policy.KeepInBag(x.Id,new(60,Quality.HqOnly,Pin:2));
        policy.PreferItem(x.Id,"B");
        List<Store> packs=[S("bag",kept,normal,null,null),S("A",new Stack?[2]),S("B",new Stack?[2])];
        var split=Planner.Build(packs,policy,i=>i.ToString());
        var quick=Deposits.Build(packs,policy,i=>i.ToString(),[],new Dictionary<Cell,Stack>(),quick:true);
        test(split.Result["bag"][2] is {Count:60,Hq:true} && split.Result["B"].Contains(kept with{Count=10}) &&
            split.Result["B"].Contains(normal) && quick.Result["B"].Contains(normal) && quick.Result["bag"][0] is {Count:60},
            "storage mode item preference only takes surplus after protected HQ, including one-way deposits");
        var fallback=Planner.Build(packs.Take(2).ToList(),policy,i=>i.ToString());
        test(fallback.Result["A"].Contains(normal) && policy.HomeFor(x.Id)=="B" && fallback.Warnings.Count>0,
            "unavailable preferred store uses class fallback without forgetting intent");
        var full=Planner.Build([packs[0],packs[1],S("B",z with{Locked=true})],policy,i=>i.ToString());
        test(full.Result["A"].Contains(normal) && full.Result["bag"][2] is {Count:60,Hq:true} &&
            full.Result["B"][0] is {Locked:true} && policy.HomeFor(x.Id)=="B","full single-item destination keeps pins and falls back safely");
        var once=Deposits.Build([S("bag",x,null),packs[1],packs[2]],policy,i=>i.ToString(),
            [new(0,new(0,0),x,Target:"A")],new Dictionary<Cell,Stack>(),quick:true);
        test(once.Result["A"].Contains(x) && policy.HomeFor(x.Id)=="B","explicit one-time destination wins without changing the remembered warehouse");
        test(ManualWatch.Deposited([kept,normal],[kept with{Count=51},normal],[null],[kept with{Count=19}])==(kept.Id,true) &&
            ManualWatch.Deposited([kept],[null],[null],[kept with{Hq=false}])==null &&
            ManualWatch.Deposited([kept],[null],[null],[kept with{Count=69}])==null &&
            ManualWatch.Deposited([kept,normal],[null,null],[null,null],[normal,kept])==null &&
            ManualWatch.Deposited([null],[kept],[kept],[null])==null &&
            ManualWatch.Deposited([kept with{Locked=true}],[null],[null],[kept])==null,
            "manual suggestion needs a single matching deposit and rejects quality mismatch, skew, batches, withdrawal and locks");
        o.SetDestinations(101,["A"]);o.SetDestinations(12,["A"]);
        o.SetDestinations(103,["B"]);o.SetDestinations(5,["A","B"]);o.SetDestinations(6,[]);
        o.RouteModes[5]=RouteMode.Together;o.NoBag=[900];o.KeepInBag(901,new(3,Quality.HqOnly,Pin:4));
        var source=Planner.Build(scope,o,i=>i.ToString(),F);
        var old=JsonConvert.SerializeObject(o);
        var d=new Distribution(o,source,true,scope);
        test(d.Outside.GetValueOrDefault(12)==1 && !d.Outside.ContainsKey(511),
            "board attributes overflow to the inherited route once");
        test(d.Split.Contains(box) && d.Total(box)==2 && d.Total(12)==2 &&
            d.Exceptions(103).Order().SequenceEqual([5,6]) && d.Find("sample300",i=>F(i).Name).Single()==box,
            "board lists independent destinations once, finds an inherited coffer by item and sums all depots");
        var coffer=d.Pinned.Single(p=>p.Id==12);
        test(coffer.Slots==2 && coffer.AtTarget==1 && coffer.Items.Single(p=>p.Id==301).Before["B"]==1 &&
            d.Pinned.All(p=>p.Id!=box && p.Id!=6) && new Distribution(SortingPresets.Automatic(),initial,true).Pinned.Length==0,
            "board only shows explicit destinations and preserves actual coffer positions");
        var example=new Distribution(o,new(new(){{"A",[X(310,5),X(310,5) with{Hq=true},X(311,6)]},
            {"B",[X(312,103),X(310,5)]}},[]),true);
        var lumber=example.Pinned.Single(p=>p.Id==5);
        test(example.Pinned.Sum(p=>p.Slots)==4 && example.Pinned.Single(p=>p.Id==103).Slots==1 &&
            lumber.Slots==3 && lumber.Items.Length==2 && lumber.Items.Single(p=>!p.Hq).After.Count==2,
            "board omits explicit auto and keeps HQ and NQ distinct without double counting nested routes");
        test(new Distribution(o,source,false).Split.Length==0,"board with incomplete inventory makes no forecast claims");
        var trial=RouteTrial.Compare(scope,o,source,box,"A",facts,null);
        test(trial.Problem=="" && trial.StoresBefore==2 && trial.StoresAfter==1 &&
            trial.Before==1 && trial.After==2 && trial.OtherMoved==1 && trial.BagDelta==0 &&
            trial.VisitsAfter>0 && JsonConvert.SerializeObject(o)==old,
            "board simulates actual transfers to concentrate into a full warehouse without committing");
        var next=SortingPresets.Automatic(o);
        test(next.PrimaryOf(101)=="auto" && next.PrimaryOf(12)=="auto" && next.Assigned(5,"B") &&
            next.ModeOf(5)==RouteMode.Together && !next.Classes[6].FollowParent &&
            next.NoBag.Contains(900) && next.Rules[901].Pin==4 && JsonConvert.SerializeObject(o)==old,
            "automatic review keeps explicit children, overflow, independent auto, pins and exclusions");
        RouteTrial.Prefer(o,box,"A");
        var after=Planner.Build(scope,o,i=>i.ToString(),F);
        test(after.Result["A"].OfType<Stack>().All(i=>i.Group==box) && after.Result["B"].Contains(z)
            && o.Priority.SequenceEqual(next.Priority),"board applies a reservation without changing matching order");
        var reloaded=SortingPresets.Preview(SortingPresets.Export(o,["A","B"],true),["A","B"],_=>true).Result;
        test(reloaded.Reserves(box) && reloaded.PrimaryOf(box)=="A","board priority survives preset round trip");
        reloaded.FollowRoute(box);
        test(!reloaded.Reserves(box) && reloaded.PrimaryOf(box)=="A","return to parent also clears the independent reservation");
        o.Strict.Add("B");
        test(RouteTrial.Compare(scope,o,source,box,"B",facts,null).Problem!="","board cannot recommend unassigned items into a strict store");
        var f=F(303) with{Equippable=true,Category=Groups.Weapons.First(),Sub=Groups.UltimateSub,Name="复制品"};
        var dye=F(304) with{Category=55,Sub=0,Name="测试染剂"};
        var group=new SpecialDraft(o);
        group.Rule.Name="随身";group.Rule.Dyes=true;group.Rule.Glamour=true;group.Rule.Ultimate=true;
        group.Rules.SetPrimary(group.Id,"bird");
        test(group.Rules.Classify(f,false)==group.Id && group.Rules.Classify(dye,true)==group.Id &&
            !o.Classes.ContainsKey(group.Id),"smart group previews a union without committing a draft");
        test(group.SuggestedName(i=>F(i).Name).StartsWith("成品染剂与幻化武器"),
            "smart group supports automatic naming by purpose");
        group.Pick(o,dye,false);
        test(group.Rules.Classify(dye,true)!=group.Id && group.Rules.Classify(dye,false)!=group.Id,
            "smart group unchecks an item matched by purpose in both qualities");
        group.Pick(o,dye,true);
        test(group.Rules.Classify(dye,true)==group.Id && !group.Rules.ItemGroups.ContainsKey(dye.Id) && !o.ItemGroups.ContainsKey(dye.Id),
            "smart group item checkbox previews on a copy only");
        var existing=SortingPresets.Copy(o);existing.AssignItem(dye.Id,12);
        var pick=new SpecialDraft(existing);pick.Rule.Dyes=true;
        pick.Pick(existing,dye,true);pick.Pick(existing,dye,false);
        test(pick.Rules.Classify(dye,false)==12 && pick.Rules.Classify(dye,true)==12,
            "smart group canceled pick respects the existing single item destination");
        group.Commit(o);
        var edit=new SpecialDraft(o,group.Id);edit.Rule.Ultimate=edit.Rule.Glamour=false;
        edit.Rules.AssignItem(f.Id,group.Id);edit.Commit(o);
        test(o.Priority.Count(i=>i==group.Id)==1 && o.Classify(f,false)==group.Id && o.ValidTree() &&
            o.PrimaryOf(group.Id)=="bird" && o.Reserves(box) && o.Rules[901].Pin==4,
            "smart group edits preserve single item overrides and unrelated routes");
        o.TransitOnly=true;
        var transit=new Distribution(o,new(new(){{"bag",[x,y]},{"A",[x]}},[]),true);
        test(transit.Total(box)==1 && !transit.Counts(box).ContainsKey("bag") && transit.Pinned.Sum(p=>p.Slots)==1,
            "board ignores original bag items during transit only");
    }

    // Optional local read-only compatibility check. The fixture stays outside
    // the source tree and output contains only totals, never character IDs.
    private static void ItemGroupActions(Action<bool,string> test,Func<uint,ItemFacts> facts)
    {
        var o=SortingPresets.Automatic();o.Normalize();
        o.SetDestinations(12,["A"]);
        int normal=o.Classify(facts(300),false);
        int first=o.AddClass(new(){Name="外观",Preset=false},"bird");
        int child=o.AddClass(new(){Name="备用",Preset=false,Parent=first,AfterPreset=true},"B");
        o.ExcludeItem(300,first);
        o.KeepInBag(301,new(4,Quality.HqOnly));
        o.PreferItem(301,"X");
        test(o.CustomGroups().ToHashSet().SetEquals([first,child]) && o.BindCustomItems([0,300,301,300],first)==2 &&
            !o.Classes[first].Excluded.Contains(300) && o.Classify(facts(300),false)==first && o.Classify(facts(300),true)==first &&
            o.Rules[301].Amount==4 && o.HomeFor(301)=="X" && o.BindCustomItems([300],first)==0,
            "item menu deduplicates selections, binds both grades, preserves keeps and storage overrides");
        var match=facts(300);
        var pack=new Store("bag","bag",[new(300,false,2,10,first),null],default);
        var bird=new Store("bird","bird",new Stack?[2],default);
        var store=new Store("A","A",new Stack?[2],default);
        var preview=Planner.Build([pack,store,bird],o,i=>i.ToString(),facts);
        test(preview.Result["bird"][0]?.Id==300 && pack.Slots[0]?.Count==2 && bird.Slots[0]==null,
            "item menu changes the preview destination only, leaving actual inventory intact");
        o.Classes[first].UseChildren=false;
        test(o.BindCustomItems([300],child)==0 && o.BindCustomItems([300],12)==0 && o.BindCustomItems([300],999999)==0 &&
            o.ItemGroups[300]==first,"item menu rejects inactive children, presets and deleted targets");
        o.Classes[first].UseChildren=true;
        test(o.BindCustomItems([300],child)==1 && o.Classify(match,false)==normal &&
            o.Supplements(new Stack(300,false,1,10,normal),match).SequenceEqual(["B"]),
            "item menu explicitly assigned supplementary group still yields to preset");
        o.AssignItem(302,12);
        var reload=JsonConvert.DeserializeObject<Options>(JsonConvert.SerializeObject(o))!;
        reload.Normalize();
        test(reload.ItemGroups[300]==child && reload.BindCustomItems([300,302],0)==1 &&
            reload.ItemGroups[302]==12 && !reload.ItemGroups.ContainsKey(300) && reload.Classify(match,false)==normal,
            "item menu cancellation after reload removes only the requested custom override");
        var before=JsonConvert.SerializeObject(o);
        var draft=new SpecialDraft(o);
        draft.Rules.BindCustomItems([300,301],draft.Id);
        test(JsonConvert.SerializeObject(o)==before && draft.Rules.Classify(match,true)==draft.Id,
            "item menu new group preselects items without committing the draft");
        draft.Rule.Name=draft.SuggestedName(i=>i.ToString());
        draft.Commit(o);
        test(o.PrimaryOf(draft.Id)=="auto" && o.ItemGroups[301]==draft.Id && o.ItemGroups[300]==draft.Id &&
            o.Classify(match,true)==draft.Id,"item menu new group supports automatic storage and explicit single-item binding");
    }

    private static void SelectiveProposal(Action<bool,string> test,List<Store> scope,Options original)
    {
        var saved=SortingPresets.Copy(original);
        saved.SetDestinations(2,["A","D"]);
        saved.AssignDepot(1,"D");
        saved.RecommendedRoutes[1]=true;
        var before=JsonConvert.SerializeObject(saved);
        var draft=new ShelfProposal();
        Plan Allocate(Options rules)=>Planner.Build(scope,rules,i=>i.ToString());
        draft.Analyze(saved,scope,Allocate);
        var order=draft.Groups.ToArray();
        test(draft.AutomaticCount>1 && draft.SelectedCount==draft.AutomaticCount &&
            draft.Target(1)=="B" && draft.Rules.PrimaryOf(1)=="B" && !draft.Suggested(2),
            "optional proposal initially previews all recommendations, excluding manual routes");
        draft.CheckAll(false);
        test(!draft.CanApply && draft.Pending && !draft.NeedsAnalysis,
            "proposal checkbox cannot commit a stale preview");
        draft.Recalculate(saved,scope,Allocate);
        test(!draft.CanApply && draft.SelectedCount==0 && draft.Groups.SequenceEqual(order) &&
            draft.Target(1)=="B" && draft.Rules.PrimaryOf(1)=="D" && draft.Rules.RecommendedRoutes[1] &&
            draft.Report.Source.Result["D"].Any(x=>x?.Id==401) && JsonConvert.SerializeObject(saved)==before,
            "optional proposal clearing recommendations preserves the old route, preview, row order and original policy");
        draft.CheckAll(true,"B");
        test(draft.Checked(1) && draft.SelectedCount==draft.Groups.Count(i=>draft.Suggested(i) && draft.Target(i)=="B"),
            "proposal select per warehouse does not enable other stores");
        draft.CheckAll(false,"B");draft.Check(15,true);draft.Check(2,true);
        draft.Recalculate(saved,scope,Allocate);
        test(draft.SelectedCount==1 && draft.Checked(15) && !draft.Checked(2) && draft.CanApply,
            "proposal checkbox can accept exactly one recommendation without changing manual assignments");
        draft.Analyze(saved,scope,Allocate);
        test(!draft.Checked(1) && draft.Checked(15) && draft.SelectedCount==1,
            "proposal selection survives repeated analysis for the same destination");
        draft.Apply(saved);
        var replay=Allocate(saved);
        test(saved.PrimaryOf(1)=="D" && saved.RecommendedRoutes[1] && saved.RecommendedRoutes.Count==2 &&
            saved.PrimaryOf(15)=="C" && saved.Recommended(15) && saved.Destinations(2).SequenceEqual(["A","D"]) &&
            saved.AvoidStores.Count==0 && replay.Result.All(p=>p.Value.SequenceEqual(draft.Report.Source.Result[p.Key])),
            "partial proposal preserves an older recommendation and backups, and the applied plan matches the checked preview");
        var edits=new ShelfProposal();
        edits.Analyze(saved,scope,Allocate);edits.CheckAll(false);edits.Place(1,"C");edits.Remove(2,"D");
        edits.Analyze(saved,scope,Allocate);
        test(edits.CanApply && edits.ManualCount==2 && edits.SelectedCount==0 && !edits.Suggested(1),
            "optional proposal permits only manual edits after clearing all automatic suggestions");
        edits.Apply(saved);
        test(saved.PrimaryOf(1)=="C" && !saved.Recommended(1) && saved.Avoids(2,"D") &&
            saved.PrimaryOf(2)=="A" && saved.RecommendedRoutes.Count==1 && saved.Recommended(15),
            "proposal apply with none checked saves intended manual moves and exclusions alone");
        var refresh=new ShelfProposal();
        var clean=SortingPresets.Copy(original);
        refresh.Analyze(clean,scope,Allocate);
        refresh.CheckAll(false);refresh.Check(1,true);
        var changed=scope.Where(s=>s.Key!="B").ToList();
        refresh.Analyze(clean,changed,r=>Planner.Build(changed,r,i=>i.ToString()));
        test(refresh.Suggested(1) && refresh.Target(1)!="B" && !refresh.Checked(1) && !refresh.CanApply,
            "proposal selection does not authorize a changed warehouse after reanalysis");
        refresh.Analyze(clean,scope,Allocate);
        test(refresh.Target(1)=="B" && !refresh.Checked(1) && !refresh.CanApply,
            "proposal selection cannot reappear after the destination changed and returned");
        refresh.CheckAll(true);
        refresh.Recalculate(clean,scope,r=>new(scope.ToDictionary(s=>s.Key,s=>s.Slots),["预览未应用，仓库已满。"]));
        test(!refresh.CanApply && !refresh.Report.Forecast && refresh.SelectedCount==refresh.AutomaticCount,
            "proposal checkbox cannot commit an infeasible selection");
    }

    private static void AutomaticHomes(Action<bool,string> test)
    {
        var rules=SortingPresets.Automatic();rules.Normalize();
        static Store S(string key,params Stack?[] slots)=>new(key,key,slots,default);
        static Stack X(uint id,int group)=>new(id,false,1,1,group);
        static ItemFacts Facts(uint id)=>new(id,id.ToString(),1,1,false,(int)(id%100),1,1,false,1,false,0,0,0);
        var wood=X(1057,257);var desk=X(1064,264);var lamp=X(1072,272);var rug=X(1095,295);
        List<Store> stores=[S("bag",new Stack?[8]),S("A",wood,null),S("B",desk,lamp,null),S("C",null,null)];
        Plan Sort()=>Planner.Build(stores,rules,id=>id.ToString(),Facts);
        int Used(Plan plan,string key)=>plan.Result[key].OfType<Stack>().Count(x=>ShelfLayout.Section(rules,x.Group)==8);
        var fit=Sort();
        test(fit.AutoHomes?[8]=="B" && Used(fit,"B")==3 && Used(fit,"A")==0 &&
            rules.PrimaryOf(8)=="auto","automatic home unifies different furniture leaf categories in one store without saving a route");
        stores[0].Slots[0]=rug;
        rules.SetNoBag(rug.Id,true);
        var spill=Sort();
        var report=new ShelfAnalysis(rules,spill,stores,true,Facts);
        test(spill.AutoHomes?[8]=="B" && Used(spill,"B")==3 && Used(spill,"A")+Used(spill,"C")==1 &&
            report.Shelves.SelectMany(s=>s.Automatic).Count(r=>r.Group==8 && r.Home=="B")==1 &&
            report.Shelves.SelectMany(s=>s.Overflow).Single(r=>r.Group==8) is {Home:"B",Slots:1},
            "automatic home fills the primary before splitting only excess stock across no-bag and ordinary passes");
        var path=TransferPlanner.Build(stores,spill);
        var replay=Schedule.Copy(path.Before);
        foreach(var move in path.Visits.SelectMany(v=>v.Moves))move.Apply(replay);
        stores=stores.Select(s=>s with {Slots=replay[s.Key]}).ToList();
        test(spill.Result.All(p=>p.Value.SequenceEqual(replay[p.Key])) && TransferPlanner.Build(stores,Sort()).Count==0,
            "automatic home matches the transfer schedule and stays settled on the next sort");

        rules.SetNoBag(rug.Id,false);
        rules.RemoveFromStore(8,"A");rules.Strict.Add("C");rules.PreferItem(wood.Id,"A");
        stores=[S("bag",rug,null,null),S("A",wood,desk,null,null),S("B",lamp,null,null),S("C",new Stack?[8])];
        var exceptions=Sort();
        var detail=new ShelfAnalysis(rules,exceptions,stores,true,Facts);
        test(exceptions.AutoHomes?[8]=="B" && Used(exceptions,"A")==1 && exceptions.Result["A"].Contains(wood) &&
            Used(exceptions,"B")==3 && Used(exceptions,"C")==0 && detail.Shelves.All(s=>s.Overflow.All(r=>r.Group!=8)),
            "automatic home respects a single item exception without declaring the excluded or dedicated store a backup");

        rules=SortingPresets.Automatic();rules.Normalize();
        stores=[S("bag",new Stack?[8]),S("A",wood,desk,lamp,X(11,22),X(12,22)),
            S("B",rug,X(2057,257),X(13,22),X(14,22),null),S("C",null,null)];
        var chained=Sort();
        test(chained.AutoHomes?[8]=="A" && Used(chained,"A")==5 && Used(chained,"B")==0 &&
            chained.Result["B"].Count(x=>x?.Group==22)==4 && chained.AutoHomes[22]=="B",
            $"automatic home reuses slots released by a later category and keeps sibling purposes independent ({Used(chained,"A")}/{Used(chained,"B")})");

        var merge=new Stack(401,false,4,99,1);
        rules.Strict.Add("bird");rules.RemoveFromStore(8,"bird");
        stores=[S("bag",merge,null,null),S("A",merge,X(11,22)),S("bird",wood,null)];
        var partial=Sort();
        var fallback=new ShelfAnalysis(rules,partial,stores,true,Facts);
        test(partial.PartialSort && fallback.Shelves.All(s=>s.Automatic.Length+s.Overflow.Length==0) &&
            fallback.Shelves.Single(s=>s.Key=="A").Occupancy.Any(r=>r.Group==22 && r.Slots==1),
            "automatic home distinguishes original holdings from a new route during merge-only fallback");
    }

    private static void AutomaticExchanges(Action<bool,string> test)
    {
        static IEnumerable<Stack> Rows(int start,int count,int group)=>
            Enumerable.Range(start,count).Select(i=>new Stack((uint)i,false,1,1,group));
        var single=new Stack(901,false,1,1,22);
        var locked=new Stack(902,false,1,1,22,Locked:true);
        // Both retainers are full. Only the 14 automatic occupants of A can
        // trade places with the 14 remaining pieces of furniture in B.
        List<Store> scope=[
            new("bag","bag",new Stack?[32],default),
            new("A","A",[..Rows(1,139,257),..Rows(300,14,14),..Rows(400,20,9),single,locked],default),
            new("B","B",[..Rows(140,14,264),..Rows(500,161,17)],default),
            new("C","C",new Stack?[175],default)];
        static int Furniture(Plan p)=>p.Result["A"].Count(x=>x?.Group is 257 or 264);
        foreach(bool recommended in new[]{false,true})
        {
            var rules=SortingPresets.Automatic();rules.Normalize();
            rules.AssignDepot(9,"A");rules.AssignDepot(17,"B");
            rules.PreferItem(single.Id,"A");rules.Strict.Add("C");
            if(recommended){rules.AssignDepot(14,"A");rules.RecommendedRoutes[14]=false;}
            Plan Sort()=>Planner.Build(scope,rules,id=>id.ToString());
            var saved=JsonConvert.SerializeObject(rules);
            var plan=Sort();
            test(plan.WarehouseSort && !plan.PartialSort && Furniture(plan)==153 &&
                plan.Result["B"].Count(x=>x?.Group==14)==14 && plan.Result["A"].Count(x=>x?.Group==9)==20 &&
                plan.Result["B"].Count(x=>x?.Group==17)==161 && plan.Result["A"].Contains(single) &&
                plan.Result["A"][174]==locked && plan.Result["C"].All(x=>x==null) &&
                plan.Result["bag"].All(x=>x==null) && JsonConvert.SerializeObject(rules)==saved,
                $"automatic home frees 14 slots without moving manual, locked or dedicated stock, recommended={recommended}");
            var path=TransferPlanner.Build(scope,plan);
            var replay=Schedule.Copy(path.Before);
            foreach(var step in path.Visits.SelectMany(v=>v.Moves))step.Apply(replay);
            var next=scope.Select(s=>s with{Slots=replay[s.Key]}).ToList();
            var repeat=Planner.Build(next,rules,id=>id.ToString());
            test(plan.Result.All(p=>p.Value.SequenceEqual(replay[p.Key])) && repeat.WarehouseSort &&
                !repeat.PartialSort && TransferPlanner.Build(next,repeat).Count==0,
                $"automatic home full retainer exchange replays once and stays settled, recommended={recommended}");
            if(recommended)
            {
                var board=new DepotTree(rules,plan.AutoHomes);
                var view=new ShelfAnalysis(rules,plan,scope,true);
                test(!board.Here(14,"A") && board.Here(14,"B") && rules.PrimaryOf(14)=="A" &&
                    view.Shelves.Single(s=>s.Key=="B").Rows.Single(r=>r.Group==14) is {Assigned:true,Slots:14},
                    "automatic home shows the new retainer while preserving the saved recommendation");
            }
            var tight=scope.Select(s=>s.Key=="bag"?s with{Slots=new Stack?[1]}:s).ToList();
            var safe=Planner.Build(tight,rules,id=>id.ToString());
            test(Furniture(safe)==139 && safe.Result["A"].Count(x=>x?.Group==14)==14,
                $"automatic home avoids an extra full-store swap with only one free bag slot, recommended={recommended}");
            rules.AllowExchanges=false;
            var disabled=Sort();
            test(disabled.WarehouseSort && Furniture(disabled)==139 && disabled.Result["A"].Count(x=>x?.Group==14)==14,
                $"automatic home respects explicit exchange opt-out, recommended={recommended}");
            rules.AllowExchanges=null;
            if(recommended)rules.AssignDepot(14,"A");
            else rules.RemoveFromStore(14,"B");
            var blocked=Sort();
            test(blocked.WarehouseSort && Furniture(blocked)==139 && blocked.Result["A"].Count(x=>x?.Group==14)==14 &&
                blocked.Result["C"].All(x=>x==null),
                $"automatic home refuses to displace a {(recommended?"manual route":"warehouse exclusion")} into a dedicated store");
        }
        // An earlier automatic suggestion must not spend the last slot of
        // a manual destination even before the exchange pass gets to run.
        var pressure=SortingPresets.Automatic();pressure.Normalize();
        pressure.AssignDepot(8,"A");pressure.RecommendedRoutes[8]=false;
        pressure.AssignDepot(17,"A");pressure.SetLocalRows("A",[8,17]);
        List<Store> competing=[
            new("bag","bag",new Stack?[6],default),
            new("A","A",[..Rows(1,1,257),..Rows(2,1,17)],default),
            new("B","B",[..Rows(3,1,257),null],default)];
        var priority=Planner.Build(competing,pressure,id=>id.ToString());
        test(priority.WarehouseSort && !priority.PartialSort && priority.Result["A"].Any(x=>x?.Group==17),
            "automatic home cannot crowd an existing manual assignment out of its destination");
        // A dye group of five needs more space than three outgoing furniture
        // slots. Two unclassified items can use a third retainer's vacancies.
        var soft=SortingPresets.Automatic();soft.Normalize();
        soft.AssignDepot(8,"A");soft.RecommendedRoutes[8]=false;
        soft.AssignDepot(255,"A");soft.RecommendedRoutes[255]=true;
        soft.AssignDepot(17,"B");
        List<Store> mixed=[
            new("bag","bag",new Stack?[6],default),
            new("A","A",[..Rows(1,7,257),..Rows(20,5,255)],default),
            new("B","B",[..Rows(8,3,264),..Rows(25,2,0),..Rows(30,7,17)],default),
            new("C","C",new Stack?[2],default)];
        var together=Planner.Build(mixed,soft,id=>id.ToString());
        var settled=mixed.Select(s=>s with{Slots=together.Result[s.Key]}).ToList();
        var again=Planner.Build(settled,soft,id=>id.ToString());
        test(Furniture(together)==10 && together.Result["B"].Count(x=>x?.Group==255)==5 &&
            together.Result["B"].Count(x=>x?.Group==17)==7 && together.Result["C"].All(x=>x?.Group==0) &&
            together.Result.All(p=>p.Value.SequenceEqual(again.Result[p.Key])),
            "automatic home uses spare retainer slots to keep two recommended categories intact");
    }

    private static void FullCycles(Action<bool,string> test)
    {
        static Stack X(int id,int group)=>new((uint)id,false,1,1,group);
        // Every retainer can send its odd item to the next one, but direct
        // two-way trades are forbidden. Only the final placements matter.
        int[] groups=[8,14,17,9,22,24,18,15,21,26];
        foreach(int n in new[]{3,4,10})
        {
            var rules=SortingPresets.Automatic();rules.Normalize();
            var stores=Enumerable.Range(0,n).Select(i=>new Store($"R{i}",$"R{i}",
                [X(3*i+1,groups[i]),X(3*i+2,groups[i]),X(3*((i+1)%n)+3,groups[(i+1)%n])],default)).ToArray();
            for(int i=0;i<n;i++)
                for(int k=0;k<n;k++)
                    if(k!=i && (k+1)%n!=i)rules.RemoveFromStore(groups[i],stores[k].Key);
            var result=stores.ToDictionary(s=>s.Key,s=>s.Slots.ToArray());
            var homes=stores.Select((s,i)=>(s.Key,i)).ToDictionary(p=>groups[p.i],p=>p.Key);
            RetainerExchange.Consolidate(rules,result,stores,homes,[],null,_=>false);
            test(stores.Select((s,i)=>result[s.Key].All(x=>x?.Group==groups[i])).All(v=>v),
                $"full cycle of {n} retainers concentrates every group without using a forbidden shortcut");
            var bag=new Store("bag","bag",new Stack?[2],default);
            var automatic=Planner.Build([bag,..stores],rules,id=>id.ToString());
            test(automatic.WarehouseSort && !automatic.PartialSort && stores.Select((s,i)=>
                automatic.Result[s.Key].All(x=>x?.Group==groups[i])).All(v=>v),
                $"full cycle of {n} retainers via the normal preview keeps the largest original share");
            var path=TransferPlanner.Build([bag,..stores],automatic);
            var replay=Schedule.Copy(path.Before);
            foreach(var step in path.Visits.SelectMany(v=>v.Moves))step.Apply(replay);
            test(automatic.Result.All(p=>p.Value.SequenceEqual(replay[p.Key])) && path.Count==2*n && path.RetainerVisits==n+1,
                $"full cycle of {n} retainers replays with two free bag slots in {path.Count} steps, {path.RetainerVisits} visits");
            var next=new[]{bag}.Concat(stores).Select(s=>s with{Slots=replay[s.Key]}).ToList();
            var repeat=Planner.Build(next,rules,id=>id.ToString());
            test(repeat.WarehouseSort && !repeat.PartialSort && TransferPlanner.Build(next,repeat).Count==0,
                $"full cycle of {n} retainers stays settled after the first sort");
            if(n==3)
            {
                // All six permutations of the three whole groups are legal.
                // Choosing the wrong one would rewrite up to nine stacks.
                var free=SortingPresets.Automatic();free.Normalize();
                var choice=Planner.Build([bag,..stores],free,id=>id.ToString());
                test(choice.WarehouseSort && !choice.PartialSort && stores.Select((s,i)=>
                    choice.Result[s.Key].All(x=>x?.Group==groups[i])).All(v=>v) &&
                    TransferPlanner.Build([bag,..stores],choice).Count==6,
                    "full cycle chooses the three-stack solution when other concentrated layouts cost more");
            }
        }
        foreach(int first in new[]{14,17})
        {
            var ranked=SortingPresets.Automatic();ranked.Normalize();
            ranked.AssignDepot(14,"A");ranked.RecommendedRoutes[14]=false;
            ranked.AssignDepot(17,"A");ranked.RecommendedRoutes[17]=false;
            ranked.SetLocalRows("A",[first,31-first]);
            Store[] pair=[new("A","A",[X(1,8),X(2,8),X(3,14),X(4,17)],default),
                new("B","B",[X(5,8),X(6,9),X(7,9),X(8,9)],default)];
            var rows=pair.ToDictionary(s=>s.Key,s=>s.Slots.ToArray());
            RetainerExchange.Consolidate(ranked,rows,pair,new(){{8,"A"},{9,"B"}},[],null,_=>false);
            test(rows["A"].Count(x=>x?.Group==8)==3 && rows["A"].Any(x=>x?.Group==first),
                $"full cycle preserves higher local priority {first} when two exchanges cost the same");
        }
        var policy=SortingPresets.Automatic();policy.Normalize();
        policy.AssignDepot(17,"A");
        policy.AssignDepot(8,"A");policy.RecommendedRoutes[8]=false;
        policy.SetNoBag(3,true);
        List<Store> conflict=[new("bag","bag",new Stack?[3],default),
            new("A","A",[X(1,17),X(2,17)],default),new("B","B",[X(3,8),X(4,8)],default)];
        var kept=Planner.Build(conflict,policy,id=>id.ToString());
        test(kept.WarehouseSort && !kept.PartialSort && kept.Result["A"].All(x=>x?.Group==17)
            && kept.Result["B"].All(x=>x?.Group==8),"full cycle gives manual groups precedence over no-bag recommendations");
        foreach(bool single in new[]{false,true})
        {
            var priorities=SortingPresets.Automatic();priorities.Normalize();
            if(single)priorities.PreferItem(1,"A");
            else priorities.AssignDepot(17,"A");
            priorities.AssignDepot(8,"A");priorities.RecommendedRoutes[8]=false;
            priorities.SetNoBag(3,true);
            var source=new Store("bag","bag",[X(1,17),X(3,8),null,null],default);
            var first=new Store("A","A",[null],default);
            var second=new Store("B","B",[null],default);
            var both=Planner.Build([source,first,second],priorities,id=>id.ToString());
            test(both.WarehouseSort && !both.PartialSort && both.Result["A"][0]?.Id==1 &&
                both.Result["B"][0]?.Id==3 && both.Result["bag"].All(x=>x==null),
                $"manual bag stock claims its destination before a no-bag recommendation, single={single}");
            var tight=Planner.Build([source,first],priorities,id=>id.ToString());
            test(tight.WarehouseSort && !tight.PartialSort && tight.Result["A"][0]?.Id==3 &&
                tight.Result["bag"].OfType<Stack>().Single().Id==1,
                $"manual bag surplus can still stay when no-bag stock has no alternative, single={single}");
            var full=Planner.Build([source,first,second with{Slots=[X(4,9)]}],priorities,id=>id.ToString());
            test(full.WarehouseSort && !full.PartialSort && full.Result["A"][0]?.Id==3 &&
                full.Result["B"][0]?.Id==4 && full.Result["bag"].OfType<Stack>().Single().Id==1,
                $"manual bag stock releases a slot when existing remote stock would be displaced, single={single}");
        }
        var handy=SortingPresets.Automatic();handy.Normalize();
        handy.AssignDepot(17,"A");handy.SetHandy(1,true);
        var protectedPlan=Planner.Build([new("bag","bag",new Stack?[3],default),
            new("A","A",[X(1,17)],default),new("bird","bird",[X(2,8)],default)],handy,id=>id.ToString());
        test(protectedPlan.WarehouseSort && !protectedPlan.PartialSort && protectedPlan.Result["A"][0]?.Id==1,
            "full cycle honors manual retainer groups before the keep-near preference");
    }

    private static void BagFallback(Action<bool,string> test)
    {
        static Store S(string key,params Stack?[] slots)=>new(key,key,slots,default);
        static string N(uint id)=>id.ToString();
        var o=SortingPresets.Automatic();o.Normalize();
        var drop=new Stack(70,false,8,10,2);
        var rare=new Stack(71,false,1,1,1);
        var guide=new Stack(72,false,1,1,14);
        o.AssignDepot(2,"A");
        o.AssignDepot(14,"bag");o.RecommendedRoutes[14]=false;
        o.AssignDepot(1,"B");o.RecommendedRoutes[1]=false;
        o.Normalize();
        test(o.PrimaryOf(14)=="auto" && !o.Recommended(14) && o.Recommended(1) && o.PrimaryOf(1)=="B" &&
            o.PrimaryOf(2)=="A","incidental bag migration only retires the old automatic backpack destination");
        List<Store> full=[S("bag",drop,null,null),S("A",rare),S("B",guide)];
        var result=Planner.Build(full,o,N);
        var card=new ShelfAnalysis(o,result,full,true).Shelves.Single(s=>s.Key=="bag");
        test(result.WarehouseSort && result.Result["bag"].OfType<Stack>().SequenceEqual([drop]) &&
            card.BagUsage is [{Title:"原包余量",Items.Length:1}] && !o.Assigned(2,"bag"),
            "incidental bag stock stays only when necessary and never becomes an editable destination");
        var outside=drop with{Count=7};
        var mixed=Planner.Build([S("bag",drop,null),S("A",outside),S("B",rare)],o,N);
        test(mixed.WarehouseSort && mixed.Result["bag"].OfType<Stack>().SequenceEqual([drop with{Count=5}]) &&
            mixed.Result["A"][0]?.Count==10,"bag fallback merges the portion that fits and retains only the original remainder");
        var hq=drop with{Hq=true,Count=2};
        var grades=Planner.Build([S("bag",hq,null),S("A",outside)],o,N);
        test(grades.WarehouseSort && grades.Result["bag"].OfType<Stack>().SequenceEqual([hq]) &&
            grades.Result["A"][0]==outside,"bag fallback cannot exchange original HQ for incoming NQ");
        var transit=Planner.Build([S("bag",drop,rare,null),S("A",guide)],o,N,originalBag:[drop,null,null]);
        test(!transit.WarehouseSort && transit.Warnings[0].StartsWith("预览未应用"),
            "bag fallback refuses to legitimize temporary cargo after a replan");
        var one=Deposits.Build(full,o,N,[new DepositPick(0,new(0,0),drop)],new Dictionary<Cell,Stack>());
        test(one.Deposits==null && one.Warnings[0].StartsWith("预览未应用") && one.Result["bag"][0]==drop,
            "bag fallback cannot use preliminary deposit swaps to bring back unrelated stock");
        o.AssignDepot(14,"bag");o.Normalize();
        o.Rules[70]=new(3,Quality.NqOnly);
        List<Store> selected=[S("bag",null,null,null),S("A",outside),S("B",guide)];
        var draft=new ShelfProposal();
        draft.Analyze(o,selected,r=>Planner.Build(selected,r,N));
        var bag=draft.Report.Shelves.Single(s=>s.Key=="bag");
        test(draft.CanApply && draft.Rules.PrimaryOf(14)=="bag" && !draft.Rules.Recommended(14) &&
            draft.Report.Source.Result["bag"].Contains(guide) && draft.Report.Source.Result["bag"].Contains(drop with{Count=3}) &&
            bag.BagUsage.Select(g=>g.Title).ToHashSet().SetEquals(["常用与备料","手动指定分类"]) &&
            bag.BagUsage.Sum(x=>x.Items.Length)==bag.After,
            "bag fallback preserves explicit group destinations and keeps after reanalysis");
    }

    internal static void Profile(Action<bool,string> test,Func<uint,ItemFacts> facts,Dictionary<uint,List<Formula>> recipes)
    {
        if(Environment.GetEnvironmentVariable("CROSSSORT_TEST_PROFILE") is not {Length:>0} file)return;
        var doc=JObject.Parse(File.ReadAllText(file));
        foreach(var prop in ((JObject)doc["Characters"]!).Properties())
        {
            if(!ulong.TryParse(prop.Name,out var owner))continue;
            var rules=prop.Value.ToObject<Options>()!;
            var expected=prop.Value.ToObject<Options>()!;
            var retired=expected.RecommendedRoutes.Where(p=>expected.Routes.GetValueOrDefault(p.Key)=="bag" &&
                !expected.HasOverflow(p.Key)).ToArray();
            foreach(var (id,follow) in retired)
                if(follow && expected.ParentOf(id)!=0)expected.FollowRoute(id);else expected.SetDestinations(id,[]);
            var saved=JsonConvert.SerializeObject(expected);
            var priorIds=rules.Classes.Keys.ToHashSet();
            rules.Normalize();
            var loaded=JsonConvert.SerializeObject(rules);
            var prior=JsonConvert.DeserializeObject<Options>(loaded)!;
            var added=rules.Classes.Keys.Except(priorIds).ToArray();
            foreach(int id in added){prior.Classes.Remove(id);prior.Priority.Remove(id);}
            test(JsonConvert.SerializeObject(prior)==saved && added.All(i=>
                (i is 157 or 158 or >=860 and <=871) && rules.Classes[i].FollowParent &&
                rules.ParentOf(i)==InitialGroups.Nodes[i].Parent && rules.RouteOwner(i)==rules.RouteOwner(152)),
                $"local profile preserves manual rules, retires {retired.Length} bag recommendations, adds {added.Length} inherited relic nodes");
            rules.Normalize();
            test(JsonConvert.SerializeObject(rules)==loaded,"local profile normalization remains idempotent");
            var cache=new RetainerCache(Path.Combine(Path.GetDirectoryName(file)!,"CrossSort"),owner);
            int skipped=cache.Load();
            var scope=cache.Rows.Values.Select(s=>s.ForPreview(x=>{
                var f=facts(x.Id);
                return x with{Group=rules.Classify(f,x.Hq),Limit=f.Limit};
            })).ToList();
            scope.Insert(0,new("bag","bag",new Stack?[140],default));
            GalleryTests.Profile(test,Path.Combine(Path.GetDirectoryName(file)!,"CrossSort"),owner,scope);
            StockAdviceTests.Profile(test,Path.Combine(Path.GetDirectoryName(file)!,"CrossSort","History",owner+".json"),owner,rules,scope,facts);
            var relics=scope.SelectMany(s=>s.Slots.OfType<Stack>()).Where(x=>RelicWeapons.Branch(facts(x.Id).Sub)!=null).ToArray();
            Console.WriteLine($"Cached relic slots {relics.Length}, locked {relics.Count(x=>x.Locked)}: "+
                string.Join(", ",relics.GroupBy(x=>facts(x.Id).Sub).Select(g=>$"{g.Key} x {g.Count()}")));
            var plan=Planner.Build(scope,rules,id=>id.ToString(),facts,recipes:recipes);
            test(plan.WarehouseSort && plan.Warnings.All(x=>!x.StartsWith("预览未应用")),
                $"local profile builds with {rules.Targets.Count} recipe targets");
            var d=new Distribution(rules,plan,true,scope);
            var shelves=new ShelfAnalysis(rules,plan,scope,true,facts);
            if(plan.AutoHomes!=null && rules.ExchangeAutomaticGroups && !plan.PartialSort)
            {
                var schedule=TransferPlanner.Forecast(scope,plan);
                var parts=plan.Result.Where(p=>p.Key is not ("bag" or "bird"))
                    .SelectMany(p=>p.Value.OfType<Stack>().Where(x=>!x.Locked)
                        .GroupBy(x=>ShelfLayout.Section(rules,x.Group)).Where(g=>g.Key>0)
                        .Select(g=>(Group:g.Key,Slots:g.Count()))).GroupBy(p=>p.Group).ToArray();
                Console.WriteLine($"Room profile {parts.Length} categories, {parts.Count(g=>g.Count()>1)} split, " +
                    $"{parts.Sum(g=>g.Sum(p=>p.Slots)-g.Max(p=>p.Slots))} overflow slots, " +
                    $"{schedule.Visits.SelectMany(b=>b.Moves).Count(m=>m.From.Key!=m.To.Key)} cross-store moves");
                var replay=Schedule.Copy(schedule.Before);
                foreach(var step in schedule.Visits.SelectMany(v=>v.Moves))step.Apply(replay);
                var settled=scope.Select(s=>s with{Slots=replay[s.Key]}).ToList();
                var next=Planner.Build(settled,rules,id=>id.ToString(),facts,recipes:recipes);
                test(plan.Result.All(p=>replay[p.Key].SequenceEqual(p.Value)),
                    $"Room profile saved exchange replay {schedule.Count} moves, {schedule.RetainerVisits} retainer visits, " +
                    $"unchanged on second sort={plan.Result.All(p=>next.Result[p.Key].SequenceEqual(p.Value))}");
            }
            if(plan.AutoHomes!=null)
            {
                var automatic=shelves.Shelves.SelectMany(s=>s.Automatic.Where(r=>!r.Starter)).ToArray();
                var other=shelves.Shelves.SelectMany(s=>s.Overflow.Where(r=>rules.PrimaryOf(r.Group)=="auto")).ToArray();
                var furniture=shelves.Shelves.Select(s=>s.Rows.FirstOrDefault(r=>r.Group==8)?.Slots??0).Where(n=>n>0);
                test(automatic.Select(r=>r.Group).Distinct().Count()==automatic.Length &&
                    other.All(r=>r.Home!=null && plan.Result[r.Home].All(x=>x!=null)),
                    $"local profile automatic homes {automatic.Length}, overflow {other.Length}, furniture slots {string.Join("/",furniture)}");
                if(plan.AutoHomes.TryGetValue(8,out var home))
                {
                    var nextScope=scope.Select(s=>s with{Slots=plan.Result[s.Key]}).ToList();
                    var nextPlan=Planner.Build(nextScope,rules,id=>id.ToString(),facts,recipes:recipes);
                    int Furniture(Stack?[] slots)=>slots.OfType<Stack>().Count(x=>ShelfLayout.Section(rules,x.Group)==8);
                    string initial=string.Join("/",scope.Select(s=>Furniture(s.Slots)).Where(n=>n>0));
                    Console.WriteLine($"Shelf profile furniture from {initial}, primary {Furniture(plan.Result[home])} used {plan.Result[home].Count(x=>x!=null)}/{plan.Result[home].Length}, second preview {string.Join("/",scope.Select(s=>Furniture(nextPlan.Result[s.Key])).Where(n=>n>0))}, same primary {nextPlan.AutoHomes?.GetValueOrDefault(8)==home}");
                }
            }
            foreach(var shelf in shelves.Shelves.Where(s=>s.Key!="bag" && s.Exclusions.Length>0))
            {
                bool Blocked(Stack item)=>rules.Avoids(item.Group,shelf.Key);
                int original=scope.Single(s=>s.Key==shelf.Key).Slots.OfType<Stack>().Count(Blocked);
                int result=plan.Result[shelf.Key].OfType<Stack>().Count(Blocked);
                test(shelf.Exclusions.Sum(e=>e.Before)==original && shelf.Exclusions.Sum(e=>e.After)==result &&
                    shelf.Automatic.All(r=>!rules.Avoids(r.Group,shelf.Key)) && shelf.Exclusions.All(e=>e.After==0 || e.Reason.Length>0),
                    $"Shelf profile exclusions {(shelf.Key=="bird"?"bird":"retainer")} {original} -> {result}, partial={plan.PartialSort}");
            }
            var proposal=new ShelfProposal();
            proposal.Analyze(rules,scope,opts=>Planner.Build(scope,opts,id=>id.ToString(),facts,recipes:recipes),facts);
            test(proposal.CanApply && Totals(proposal.Report.Source.Result.Values).SequenceEqual(Totals(scope.Select(s=>s.Slots))),
                $"local profile shelf proposal {proposal.Groups.Length} routes, {proposal.AutomaticCount} recommended, {proposal.Report.Shelves.Length} stores");
            if(proposal.AutomaticCount>1)
            {
                var copy=SortingPresets.Copy(rules);
                int chosen=proposal.Groups.First(proposal.Suggested);
                proposal.CheckAll(false);proposal.Check(chosen,true);
                Plan PreviewSelected(Options trial)=>Planner.Build(scope,trial,id=>id.ToString(),facts,recipes:recipes);
                proposal.Recalculate(copy,scope,PreviewSelected,facts);
                if(proposal.CanApply)
                {
                    proposal.Apply(copy);
                    var actual=PreviewSelected(copy);
                    test(proposal.SelectedCount==1 && copy.PrimaryOf(chosen)==proposal.Target(chosen) &&
                        actual.Result.All(p=>p.Value.SequenceEqual(proposal.Report.Source.Result[p.Key])) &&
                        rules.Priority.Where(id=>id!=chosen).All(id=>rules.Routes.GetValueOrDefault(id)==copy.Routes.GetValueOrDefault(id)
                            && rules.Classes[id].FollowParent==copy.Classes[id].FollowParent &&
                            rules.RecommendedRoutes.ContainsKey(id)==copy.RecommendedRoutes.ContainsKey(id)),
                        "local profile partial proposal applies just one route and reproduces the slot preview");
                }
                else test(!proposal.Report.Forecast,"local profile partial proposal refused due to space");
            }
            test(shelves.Shelves.All(s=>s.Rows.Sum(r=>r.Slots)==s.After) && shelves.Offers.All(r=>r.Targets.Length>0),
                $"local profile shelves {shelves.Shelves.Length} stores, {shelves.Offers.Length} offers, {shelves.Shelves.Sum(s=>s.Rows.Count(r=>r.Slots>0))} occupied sections");
            if(shelves.Shelves.FirstOrDefault(s=>s.Key=="bird")?.Rows.FirstOrDefault(r=>r.Slots>0 && r.Group>=1000) is {} birdGroup)
            {
                var alternate=SortingPresets.Copy(rules);
                alternate.RemoveFromStore(birdGroup.Group,"bird");
                var other=Planner.Build(scope,alternate,i=>i.ToString(),facts,recipes:recipes);
                int remains=other.Result["bird"].Count(item=>item!=null && alternate.Avoids(item.Group,"bird"));
                var birdReview=new ShelfAnalysis(alternate,other,scope,true,facts).Shelves.Single(s=>s.Key=="bird");
                test(Totals(other.Result.Values).SequenceEqual(Totals(scope.Select(s=>s.Slots))) &&
                    birdReview.Automatic.All(r=>!alternate.Avoids(r.Group,"bird")) &&
                    birdReview.Exclusions.Sum(e=>e.After)==remains && birdReview.Exclusions.All(e=>e.After==0 || e.Reason.Length>0) &&
                    (other.WarehouseSort || other.Warnings.Any(w=>w.StartsWith("预览未应用"))) &&
                    (other.WarehouseSort || scope.All(s=>s.Slots.SequenceEqual(other.Result[s.Key]))),
                    $"local profile shelf removal #{birdGroup.Group}, original {birdGroup.Slots}, remaining {remains}, partial={other.PartialSort}");
            }
            foreach(var pick in shelves.Offers.Take(3))
            {
                var edited=SortingPresets.Copy(rules);
                edited.AssignDepot(pick.Group,pick.Targets[0]);
                var result=Planner.Build(scope,edited,id=>id.ToString(),facts,recipes:recipes);
                test(pick.At.Values.Sum()==pick.Slots && Totals(result.Result.Values).SequenceEqual(Totals(scope.Select(s=>s.Slots))) &&
                    rules.PrimaryOf(pick.Group)=="auto" && (result.WarehouseSort || result.Warnings.Any(w=>w.StartsWith("预览未应用"))),
                    $"local profile shelf trial #{pick.Group}, {pick.Slots} slots in {pick.Warehouses} stores, feasible={result.WarehouseSort}");
            }
            var shown=d.Pinned.Where(p=>p.Slots>0).ToArray();
            test(d.Pinned.All(p=>p.Target!="auto" && rules.RouteOwner(p.Id)==p.Id) &&
                d.Pinned.Sum(p=>p.Slots)==plan.Result.Where(p=>p.Key!="bag" || !rules.TransitOnly)
                .SelectMany(p=>p.Value.OfType<Stack>()).Count(x=>rules.HomeFor(x.Id)==null && rules.PrimaryOf(x.Group)!="auto" && rules.Active(x.Group)),
                $"local profile board shows {shown.Length} active assignments across {shown.Select(p=>p.Target).Distinct().Count()} preferred stores, {shown.Sum(p=>p.Slots)} slots");
            var draft=new SpecialDraft(rules);
            draft.Rule.Dyes=true;draft.Rules.SetDestinations(draft.Id,["bird"]);
            var preview=SortingPresets.Automatic(rules);
            static (uint,bool,long)[] Totals(IEnumerable<Stack?[]> source)=>source.SelectMany(x=>x).OfType<Stack>()
                .GroupBy(x=>(x.Id,x.Hq)).OrderBy(g=>g.Key).Select(g=>(g.Key.Id,g.Key.Hq,g.Sum(x=>(long)x.Count))).ToArray();
            var amounts=Totals(scope.Select(s=>s.Slots));
            foreach(var mode in Enum.GetValues<StorageMode>())
            {
                var scenario=SortingPresets.Copy(rules);
                scenario.StorageMode=mode;
                var result=Planner.Build(scope,scenario,id=>id.ToString(),facts,recipes:recipes);
                test(result.WarehouseSort && amounts.SequenceEqual(Totals(result.Result.Values)),
                    $"local profile {mode} conserves item totals separately for each quality");
            }
            var repeat=Planner.Build(scope,rules,id=>id.ToString(),facts,recipes:recipes);
            test(plan.WarehouseSort && d.Ready && repeat.Result.All(p=>p.Value.SequenceEqual(plan.Result[p.Key])) &&
                 preview.ValidTree() && JsonConvert.SerializeObject(rules)==loaded,
                $"local profile unchanged after board and automatic review, {rules.Classes.Count} groups, {rules.Rules.Count+rules.NoBag.Count} bag rules, {scope.Count-1} caches, {skipped} invalid, simulated empty bag");
        }
    }
}
