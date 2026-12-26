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
    internal static void Profile(Action<bool,string> test,Func<uint,ItemFacts> facts,Dictionary<uint,List<Formula>> recipes)
    {
        if(Environment.GetEnvironmentVariable("CROSSSORT_TEST_PROFILE") is not {Length:>0} file)return;
        var doc=JObject.Parse(File.ReadAllText(file));
        foreach(var prop in ((JObject)doc["Characters"]!).Properties())
        {
            if(!ulong.TryParse(prop.Name,out var owner))continue;
            var rules=prop.Value.ToObject<Options>()!;
            var loaded=JsonConvert.SerializeObject(rules);
            rules.Normalize();
            test(JsonConvert.SerializeObject(rules)==loaded,"local profile normalization leaves saved rules unchanged");
            var cache=new RetainerCache(Path.Combine(Path.GetDirectoryName(file)!,"CrossSort"),owner);
            int skipped=cache.Load();
            var scope=cache.Rows.Values.Select(s=>s.ForPreview(x=>{
                var f=facts(x.Id);
                return x with{Group=rules.Classify(f,x.Hq),Limit=f.Limit};
            })).ToList();
            scope.Insert(0,new("bag","bag",new Stack?[140],default));
            var plan=Planner.Build(scope,rules,id=>id.ToString(),facts,recipes:recipes);
            test(plan.WarehouseSort && plan.Warnings.All(x=>!x.StartsWith("预览未应用")),
                $"local profile builds with {rules.Targets.Count} recipe targets");
            var d=new Distribution(rules,plan,true,scope);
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
