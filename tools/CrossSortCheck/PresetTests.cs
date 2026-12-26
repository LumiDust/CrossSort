using CrossSort;
using System.Text.Json;

internal static class PresetTests
{
    public static void Run(Action<bool,string> test)
    {
        var roster=new[]{"1100000123456789","2200000123456789","3300000123456789","4400000123456789"};
        var o=new Options{Priority=[..SortingPresets.Order],PendingLayout=true};o.Normalize();
        test(o.Priority.Count==26 && SortingPresets.Order.Order().SequenceEqual(Enumerable.Range(1,26)) &&
            Groups.Defaults.Length==Groups.Names.Length,"initial arrangement covers each category exactly once");
        test(!SortingPresets.Initialize(o,[]) && o.PendingLayout && SortingPresets.Initialize(o,roster) &&
            o.Routes[2]==roster[0] && o.Routes[20]==roster[1] && o.Routes[17]==roster[2] &&
            o.Routes[8]==roster[3] && o.Routes[12]==roster[0] && roster.Contains(o.Routes[14]),"first roster only assigns new characters");
        var stored=new Options();stored.Normalize();
        test(!SortingPresets.Initialize(stored,roster) && stored.Routes.Count==0,"no auto migration of existing routes");
        for(int n=1;n<=10;n++)
        {
            var selected=Enumerable.Range(1,n).Select(i=>"key"+i).ToArray();
            var routes=SortingPresets.Layout(o,selected).Routes;
            test(routes.Count==26 && selected.All(routes.ContainsValue) && routes.Values.All(k=>k=="bag" || selected.Contains(k)),
                "recommended layout respects selected retainer count "+n);
        }
        int group=o.AddClass(new(){Name="雇员分类",Preset=false,Subs=[173,175,301],Contains="头盔",Excluded=[44103]},"bird");
        o.AssignItem(38083,group);
        o.SetDestinations(group,[roster[3],roster[1],"bird"]);o.RouteModes[group]=RouteMode.Together;
        o.Strict.Add(roster[0]);o.Exclude.Add(roster[1]);o.KeepInBag(4552,new(99,Quality.HqFirst,true,true,7));
        o.SetNoBag(8699,true,roster[2]);o.SetHandy(4776,true);o.ProtectedGear.Add(1601);
        bool Valid(uint id)=>id>0;
        var privateText=SortingPresets.Export(o,roster,false);
        var text=SortingPresets.Export(o,roster,true);
        test(!roster.Any(text.Contains) && !text.Contains("ProtectedGear") && !privateText.Contains("8699") &&
            !privateText.Contains("4552"),"portable presets omit identities, gear protection and optional backpack details");
        var other=new[]{"A","B","C","D"};
        var review=SortingPresets.Preview(text,other,Valid);
        var p=review.Result;
        test(review.Bag && review.Missing.Length==0 && p.Priority.SequenceEqual(o.Priority) &&
            p.Destinations(group).SequenceEqual(new[]{"D","B","bird"}) && p.RouteModes[group]==RouteMode.Together &&
            p.Strict.SetEquals(["A"]) && p.Classes[group].Subs.SetEquals([173,175,301]) &&
            p.Classes[group].Excluded.SetEquals([44103]) && p.ItemGroups[38083]==group && p.NoBagTargets[8699]=="C" &&
            p.Handy.Contains(4776) && p.Rules[4552].Pin==7 && p.Rules[4552].Quality==Quality.HqFirst,
            "JSON round trip preserves priority, filters, overflow, HQ, pin, item exceptions and full-roster ordinal");
        var fewer=SortingPresets.Preview(text,["A","B"],Valid);
        test(fewer.Missing.SequenceEqual(new[]{3,4}) && fewer.Result.Destinations(group).SequenceEqual(new[]{"B","bird"}) &&
            fewer.Result.NoBag.Contains(8699) && !fewer.Result.NoBagTargets.ContainsKey(8699) && fewer.Result.Routes[8]=="auto",
            "missing retainer falls through to secondary or auto, no-bag protection retained");
        var target=new Options{BatchWidth=5,NoRetainers=true,ProtectedGear=[1602],Rules=new(){[100]=new()}};
        SortingPresets.Apply(target,p,false);
        test(target.Rules.ContainsKey(100) && target.NoRetainers && target.ProtectedGear.SetEquals([1602]) && target.BatchWidth==5,
            "classification import cannot change automation, protection, scope or unselected backpack rules");
        SortingPresets.Apply(target,p,true);
        test(target.NoBagTargets[8699]=="C" && !target.Rules.ContainsKey(100),"backpack import requires explicit opt-in");
        bool Reject(string value)
        {
            try{SortingPresets.Preview(value,other,Valid);return false;}
            catch(Exception e) when(e is JsonException or InvalidDataException){return true;}
        }
        test(Reject("{}") && Reject(text.Replace("CrossSort","X")) && Reject(text.Replace("\"Version\": 1","\"Version\": 2")) &&
            Reject(text.Replace("\"Pin\": 7","\"Pin\": 140")) && Reject(text.Replace("\"Id\": 1000","\"Id\": 1")) &&
            Reject(text.Replace("\"Name\": \"雇员分类\"","\"Name\": null")) && Reject(text.Replace("\"Amount\": 99","\"Amount\": -99")),
            "reject malformed, foreign, incompatible, duplicate and invalid backpack presets");
    }

    public static void ClassTree(Action<bool,string> test,Func<uint,ItemFacts> facts,Func<uint,ItemFacts> future)
    {
        InitialTree(test,facts,future);
        var nodes=ClassSource.Roots.SelectMany(s=>s.Nodes()).ToArray();
        test(nodes.Where(s=>s.Type!=0).Select(s=>s.Type).Order().SequenceEqual(Groups.Categories.Select(s=>s.Id).Order()) &&
             nodes.Where(s=>s.Sub!=0).Select(s=>s.Sub).Order().SequenceEqual(Groups.Subtypes.Select(s=>s.Id).Order()),
             "every game category and subtype is selectable exactly once in the source picker");
        var o=new Options{Priority=[..SortingPresets.Order]};o.Normalize();
        var flat=SortingPresets.Export(o,[],false);
        var legacy=System.Text.Json.Nodes.JsonNode.Parse(flat)!;
        foreach(var entry in legacy["Groups"]!.AsArray())
        {
            var r=entry!["Rule"]!.AsObject();
            foreach(var field in new[]{"Parent","FollowParent","Branches","UseChildren"})r.Remove(field);
        }
        var loaded=SortingPresets.Preview(legacy.ToJsonString(),[],_=>true).Result;
        test(loaded.Priority.SequenceEqual(o.Priority) && loaded.Classes.Values.All(r=>r.Parent==0 && r.UseChildren),
            "flat v1 presets keep their existing order and accept new children");
        int gear=o.AddClass(new(){Name="装备",Preset=false,Branches=["gear"]},"A");
        int Group(uint id)=>o.Classify(facts(id),false);
        test(new uint[]{52299,38083,38101,20819,1602,49504}.All(id=>Group(id)==gear) &&
            new uint[]{30139,5709,8752,44103}.All(id=>Group(id)!=gear),
            "whole equipment branch includes drops, crafts and exchanges, excludes coffers, fish, food and materia");
        int duty=o.AddClass(new(){Name="副本装备",Parent=gear,FollowParent=true,Branches=["duty"]},"auto");
        int savage=o.AddClass(new(){Name="零式装备",Parent=duty,FollowParent=true,Subs=[173]},"auto");
        test(o.Priority.Take(3).SequenceEqual(new[]{savage,duty,gear}) && Group(38083)==savage &&
             Group(38101)==savage && Group(20819)==duty && Group(52299)==duty && Group(1602)==gear &&
             o.Classify(future(38083),false)==savage && o.Classify(future(20819),false)==gear,
             "most specific active rule wins, unknown dungeon drops fall back to broad equipment");
        test(ClassSource.Branches["materials"].Covers(facts(26532)) &&
            ClassSource.Branches["fishing"].Covers(facts(8752)) && !ClassSource.Branches["materials"].Covers(facts(8752)) &&
            ClassSource.Branches["supplies"].Covers(future(44103)) && ClassSource.Branches["materia"].Covers(future(5709)),
            "broad sources cover current and new fish, medicine, crafting materials and materia");
        o.Classes[gear].UseChildren=false;
        test(Group(38083)==gear && Group(20819)==gear && !o.Active(savage),"whole group mode bypasses all child rules");
        o.Classes[gear].UseChildren=true;
        o.Classes[savage].Enabled=false;
        test(Group(38083)==duty,"disabling leaf falls back to the next parent");
        o.Classes[savage].Enabled=true;
        o.ExcludeItem(38083,duty);
        test(Group(38083)==gear,"parent exclusions constrain all descendant matches");
        o.Classes[duty].Excluded.Clear();
        o.AssignItem(38083,3);
        test(Group(38083)==3,"explicit item still overrides a nested group");
        o.AssignItem(38083,0);
        int byName=o.AddClass(new(){Name="头盔",Parent=duty,FollowParent=true,Contains="头盔",Preset=false},"auto");
        test(Group(38101)==byName && Group(38083)==savage,"filter-only child narrows parent scope");
        o.MoveNear(byName,savage);
        test(Group(38101)==savage && !o.MoveUnder(gear,savage) && !o.MoveUnder(2,gear),
             "sibling priority is editable but cycles and nesting built-in rules are rejected");
        o.RemoveClass(byName);
        o.SetDestinations(gear,["A","B"]);o.RouteModes[gear]=RouteMode.Together;
        test(o.Assigned(savage,"B") && o.ModeOf(savage)==RouteMode.Together &&
            o.Destinations(savage).SequenceEqual(new[]{"A","B"}),"route inheritance includes overflow and policy");
        o.DetachRoute(savage);o.SetDestinations(gear,["A"]);
        test(o.Assigned(savage,"B") && !o.Assigned(duty,"B") && o.ModeOf(savage)==RouteMode.Together,
            "detaching routes freezes the inherited defaults including overflow policy");
        o.SetDestinations(duty,["B"]);o.SetDestinations(savage,["bird"]);
        test(o.PrimaryOf(gear)=="A" && o.PrimaryOf(duty)=="B" && o.PrimaryOf(savage)=="bird",
            "independent routes at every level");
        o.FollowRoute(duty);o.SetDestinations(gear,["A"]);
        o.Strict=["A","bird"];
        Stack Gear(uint id)=>new(id,false,1,1,Group(id));
        List<Store> scope=[new("bag","bag",[Gear(38083),Gear(20819),Gear(1602),null],default),
            new("A","A",new Stack?[4],default),new("bird","bird",new Stack?[4],default)];
        foreach(bool quick in new[]{false,true})
        {
            var plan=Deposits.Build(scope,o,i=>i.ToString(),[],new Dictionary<Cell,Stack>(),facts,quick:quick);
            test(plan.Result["bird"].OfType<Stack>().SingleOrDefault()?.Id==38083 &&
                plan.Result["A"].OfType<Stack>().Select(x=>x.Id).Order().SequenceEqual(new uint[]{1602,20819}),
                $"inherited and separate routes respect strict warehouses, quick={quick}");
        }
        var text=SortingPresets.Export(o,["A","B"],false);
        var p=SortingPresets.Preview(text,["X","Y"],_=>true).Result;
        test(p.ValidTree() && p.GroupPath(savage)=="装备 › 副本装备 › 零式装备" && p.PrimaryOf(duty)=="X" &&
            p.PrimaryOf(savage)=="bird" && p.Classify(facts(38083),false)==savage,"portable rule tree with remapped warehouses");
        p.Classes[gear].UseChildren=false;
        var broad=SortingPresets.Preview(SortingPresets.Export(p,["X","Y"],false),["X","Y"],_=>true).Result;
        test(broad.Classify(facts(38083),false)==gear && broad.PrimaryOf(savage)=="bird" && !broad.Active(savage),
            "whole group choice survives preset export without losing child settings");
        var copy=Newtonsoft.Json.JsonConvert.DeserializeObject<Options>(Newtonsoft.Json.JsonConvert.SerializeObject(o))!;
        copy.Normalize();
        test(copy.Priority.SequenceEqual(o.Priority) && copy.PrimaryOf(duty)=="A" && copy.Classify(facts(38083),false)==savage,
            "Dalamud JSON reload preserves tree and order");
        bool Reject(string value)
        {
            try{SortingPresets.Preview(value,["A","B"],_=>true);return false;}
            catch(InvalidDataException){return true;}
        }
        test(Reject(text.Replace("\"Parent\": "+gear,"\"Parent\": "+savage)) &&
            Reject(text.Replace("\"Parent\": "+gear,"\"Parent\": 7000")) && Reject(text.Replace("\"duty\"","\"unknown\"")),
            "reject cyclic, missing or unknown preset branches");
        test(o.MoveUnder(duty,0) && !o.Classes[duty].FollowParent && o.PrimaryOf(duty)=="A" &&
            o.ParentOf(savage)==duty && o.MoveUnder(duty,gear),"moving a subtree preserves routes and descendants");
        int last=savage;
        for(int i=4;i<=Options.MaxDepth;i++)last=o.AddClass(new(){Parent=last,All=true},"auto");
        int outside=o.AddClass(new(){Name="extra"},"auto");
        test(!o.CanMoveUnder(gear,outside) && !o.CanMoveUnder(outside,last) && o.ValidTree(),"tree depth checked across entire subtree");
    }

    private static void InitialTree(Action<bool,string> test,Func<uint,ItemFacts> facts,Func<uint,ItemFacts> future)
    {
        DepotGroups(test);
        string[] roster=["A","B","C","D"];
        var initial=Options.Defaults();initial.Normalize();
        int Group(uint id)=>initial.Classify(facts(id),false);
        test(Group(1665)==860 && Group(2306)==860 && Group(10054)==860 && Group(13611)==861 &&
             Group(13597)==861 && Group(16063)==861 && Group(17817)==862 && Group(21942)==862 &&
             Group(24722)==862 && Group(30228)==863 && Group(38400)==864 && Group(51021)==865,
             "relic originals include unfinished weapons, blue starters, shields and final stages");
        test(Group(12116)==866 && Group(13776)==867 && Group(23126)==868 && Group(33733)==869 &&
             Group(40972)==870 && Group(51022)==871 && future(51022).Sub==371,
             "relic replicas include matte versions and work without the bundled index");
        test(new uint[]{9511,13790,14886,22868,52299,50777,51740,30139}.All(id=>RelicWeapons.Branch(facts(id).Sub)==null)
            && facts(22868).Ultimate,"relic filters exclude quest materials, coffers, ultimate lookalikes and unrelated purple weapons");
        test(RelicWeapons.Search(facts(16050).Sub,"魂武") && RelicWeapons.Search(facts(20998).Sub,"元灵") &&
             RelicWeapons.Search(facts(12117).Sub,"古武") && RelicWeapons.Search(facts(12117).Sub,"肝武复制品") &&
             !RelicWeapons.Search(facts(10054).Sub,"魂武"),"relic search finds series and aliases independently of item names");
        var relicProfile=SortingPresets.Copy(initial);
        foreach(int id in relicProfile.Priority.Where(i=>i is 157 or 158 or >=860 and <=871).ToArray())
        {relicProfile.Classes.Remove(id);relicProfile.Priority.Remove(id);}
        relicProfile.SetDestinations(152,["A"]);relicProfile.Normalize();
        test(relicProfile.Classify(facts(13611),false)==861 && relicProfile.PrimaryOf(861)=="A",
             "relic branches added to old profiles ahead of native types inherit weapon storage");
        var relicRule=new ClassRule{Name="肝武挑选",Preset=false};
        var main=ClassSource.Branches[RelicWeapons.Originals];
        var copies=ClassSource.Branches[RelicWeapons.Replicas];
        main.Select(relicRule,true);
        main.Children[0].Select(relicRule,false);
        copies.Children[0].Select(relicRule,true);
        test(!main.Checked(relicRule) && !main.Children[0].Checked(relicRule) && main.Children[1].Checked(relicRule)
            && !relicRule.Matches(facts(10054),false,false) && relicRule.Matches(facts(13611),false,false) &&
            relicRule.Matches(facts(12116),false,false) && !relicRule.Matches(facts(13776),false,false),
            "relic shortcuts can deselect one series from all and mix independent replica choices");
        int relicId=relicProfile.AddClass(relicRule,"bird");
        var restore=SortingPresets.Preview(SortingPresets.Export(relicProfile,roster,false),roster,_=>true).Result;
        test(restore.Classify(facts(13611),false)==relicId && restore.Classify(facts(12116),false)==relicId &&
             restore.Classify(facts(10054),false)==860 && restore.PrimaryOf(relicId)=="bird","relic choices round trip");
        test(initial.ValidTree() && initial.Priority.Distinct().Count()==InitialGroups.Nodes.Count &&
             initial.Priority.Where(i=>initial.ParentOf(i)==0).SequenceEqual(InitialGroups.Roots) &&
             InitialGroups.Roots.Length==11 && initial.Priority.All(i=>initial.RouteOwner(i)<150),
             $"prebuilt hierarchy {InitialGroups.Roots.Length} roots, {initial.Priority.Count-InitialGroups.Roots.Length} children");
        test(initial.GroupPath(Group(38083))=="装备 › 副本装备 › 零式装备" &&
             initial.GroupPath(Group(52299)).Contains("副本装备 › 绝武") &&
             initial.GroupPath(Group(20819)).Contains("副本装备 › 四人本装备") &&
             initial.GroupPath(Group(30139))=="装备箱与兑换物 › 装备与武器箱" &&
             initial.GroupPath(Group(8752)).Contains("水产与钓饵 › 鱼王与鱼皇 › 鱼王") &&
             initial.GroupPath(Group(17591)).EndsWith("鱼皇") && initial.Within(Group(26532),16) &&
             initial.Within(Group(5709),20) && initial.Within(Group(5380),5) &&
             initial.Within(initial.Classify(future(20819),false),101),"prebuilt CN item groups and runtime equipment fallback");
        for(int n=1;n<=10;n++)
        {
            var names=Enumerable.Range(1,n).Select(i=>"R"+i).ToArray();
            var sample=SortingPresets.Layout(initial,names);
            test(sample.Routes.Count==11 && names.All(sample.Routes.ContainsValue) && names.Contains(sample.PrimaryOf(14)) &&
                sample.PrimaryOf(673)==names[0] && sample.Classify(facts(38083),false)==673,
                "prebuilt layout allocates roots only, retainer count "+n);
        }
        SortingPresets.Initialize(initial,roster);
        initial.SetDestinations(20,["A","B"]);initial.RouteModes[20]=RouteMode.Together;
        var gems=new uint[]{5669,5674,33932,41772}.Select(i=>new Stack(i,false,1,facts(i).Limit,Group(i))).ToArray();
        test(gems.Select(g=>g.Group).Distinct().Count()>1,"initial preset separates materia stats into multiple leaves");
        foreach(bool quick in new[]{true,false})
        {
            List<Store> scope=[new("bag","bag",[..gems,null],default),new("A","A",new Stack?[2],default),new("B","B",new Stack?[4],default)];
            var result=Deposits.Build(scope,initial,i=>i.ToString(),[],new Dictionary<Cell,Stack>(),facts,quick:quick);
            test(result.Result["B"].OfType<Stack>().Count()==4,
                $"inherited materia leaves reserve space as one family, quick={quick}");
        }
        initial.SetDestinations(673,["bird"]);
        initial.SetDestinations(150,["B","D"]);
        test(initial.PrimaryOf(Group(38083))=="bird" && initial.PrimaryOf(Group(20819))=="B" &&
             initial.PrimaryOf(Group(1602))=="A" && initial.Assigned(Group(52299),"D"),
             "select prebuilt subgroups with inherited overflow, no new rule required");
        initial.Classes[673].Contains="头盔";
        test(Group(38083)==150 && Group(38101)==673 && Group(20819)!=673,"a filter cannot broaden a built-in child");
        initial.Classes[673].Contains="";
        initial.Classes[101].UseChildren=false;
        test(Group(38083)==101 && initial.PrimaryOf(Group(38083))=="A","entire initial branch can be used as a single group");
        initial.Classes[101].UseChildren=true;
        var restored=SortingPresets.Preview(SortingPresets.Export(initial,roster,false),roster,_=>true).Result;
        test(restored.Priority.SequenceEqual(initial.Priority) && restored.Classify(facts(38083),false)==673 &&
            restored.PrimaryOf(673)=="bird" && restored.Assigned(676,"D"),"complete initial hierarchy preset round trip");
        var old=new Options{Priority=[..SortingPresets.Order]};old.Normalize();
        old.SetDestinations(2,["A","C"]);old.RouteModes[2]=RouteMode.Together;
        old.SetDestinations(3,["B"]);old.SetDestinations(4,["A","C"]);old.RouteModes[4]=RouteMode.Together;
        old.KeepInBag(4552,new(99));old.ExcludeItem(4776,6);old.Strict.Add("C");
        int custom=old.AddClass(new(){Name="自定义",Preset=false,Subs=[310]},"bird");
        old.AssignItem(4776,custom);
        int sub=old.AddClass(new(){Name="原有子组",Preset=false,Parent=5,FollowParent=true,Contains="原木"},"auto");
        var upgraded=SortingPresets.Upgrade(old);
        test(upgraded.ValidTree() && upgraded.Priority.Count==InitialGroups.Nodes.Count+2 &&
            upgraded.Priority.Distinct().Count()==upgraded.Priority.Count && upgraded.PrimaryOf(673)=="A" &&
            upgraded.Assigned(673,"C") && upgraded.ModeOf(673)==RouteMode.Together &&
            upgraded.PrimaryOf(3)=="B" && upgraded.Classes[4].FollowParent &&
            upgraded.ParentOf(sub)==5 && upgraded.Classify(facts(4776),false)==custom && upgraded.Classes[6].Excluded.Contains(4776) &&
            upgraded.Strict.Contains("C") && upgraded.Rules[4552].Amount==99 && !InitialGroups.HasTree(old),
            "flat profile upgrade preserves custom children, destinations, filters, strict mode and backpack");
        var undo=SortingPresets.Copy(old);
        SortingPresets.Apply(old,upgraded,false);
        test(old.Classify(facts(38083),false)==673 && old.Rules[4552].Amount==99,"apply upgrade rebuilds the rule index");
        SortingPresets.Apply(old,undo,false);
        test(!InitialGroups.HasTree(old) && old.Classify(facts(38083),false)==2 && old.PrimaryOf(3)=="B",
            "undo upgrade restores the original rules and index");
    }

    private static void DepotGroups(Action<bool,string> test)
    {
        DepotMultiSelect(test);
        var o=Options.Defaults();o.Normalize();
        SortingPresets.Initialize(o,["A","B","C","D"]);
        o.SetDestinations(101,["A","D"]);o.RouteModes[101]=RouteMode.Together;
        var open=new HashSet<(string Key,int Group)>();
        List<DepotRow> Rows(string key)=>new DepotTree(o).Rows(key,open);
        bool Drop(int id,string from,string to,int near=0)=>new DepotTree(o).Drop(id,from,to,near);
        test(Rows("A").All(x=>x.Depth==0 && !x.Open) && Rows("A").Any(x=>x.Id==101 && x.Branch),
            "warehouse cards start with collapsed top-level branches");
        open.Add(("A",101));open.Add(("A",150));
        test(Rows("A").Single(x=>x.Id==673) is {Depth:2,Summary:false} &&
            Rows("D").All(x=>x.Id!=673),"warehouse expansion independent on primary and backup cards");
        var order=o.Priority.ToArray();
        test(Drop(673,"A","bird",20) && o.PrimaryOf(673)=="bird" && !o.HasOverflow(673) &&
            o.Assigned(676,"D") && o.ModeOf(676)==RouteMode.Together && o.PrimaryOf(150)=="A" &&
            o.ParentOf(673)==150 && order.SequenceEqual(o.Priority),
            "warehouse drag detaches a single leaf without copying parent backups or reparenting");
        open.Clear();
        test(Rows("A").Single(x=>x.Id==673) is {Summary:true,Depth:1} &&
            Rows("bird").Single(x=>x.Id==673) is {Summary:false,Depth:0} &&
            Rows("A").All(x=>x.Id!=676),"warehouse summary lists deep overrides and destination shows real assignment");
        test(Drop(673,"A","A",101) && o.Classes[673].FollowParent && Drop(673,"A","bird"),
            "warehouse deep summary can be dropped back onto a collapsed ancestor");
        test(Drop(150,"A","B") && o.PrimaryOf(676)=="B" && o.PrimaryOf(673)=="bird" &&
            Rows("A").Count(x=>x.Summary)==2 && Rows("B").Any(x=>x.Id==673 && x.Summary),
            "warehouse subtree drag moves inheriting leaves and retains deeper exceptions");
        var counts=new DepotTree(o).Counts([new(1,false,1,1,673),new(2,false,1,1,676),new(3,false,1,1,674)]);
        test(counts[150]==2 && counts[676]==1 && counts[673]==1 && !counts.ContainsKey(101),
            "warehouse slot counts exclude independent descendants and avoid double counting");
        test(Drop(673,"bird","B") && o.Classes[673].FollowParent && !Rows("B").Any(x=>x.Id==673) &&
            Drop(150,"A","A",101) && o.Classes[150].FollowParent && !Rows("A").Any(x=>x.Summary),
            "warehouse return to parent restores full inheritance from target card or summary");
        test(!Drop(676,"A","A") && Drop(676,"A","A",673) && o.Classes[676].FollowParent &&
            o.Priority.IndexOf(676)<o.Priority.IndexOf(673),"warehouse reorder keeps inheritance and ignores empty local drops");
        o.SetDestinations(673,["A","B"]);
        open.Add(("A",101));open.Add(("A",150));
        test(Rows("A").Count(x=>x.Id==673)==1 && Drop(673,"A","C") &&
            o.Destinations(673).SequenceEqual(new[]{"C","B"}) && Drop(673,"C","A") &&
            o.Destinations(673).SequenceEqual(new[]{"A","B"}) && !o.Classes[673].FollowParent,
            "warehouse multi-target drag retains explicit backups without duplicate card rows");
        test(Drop(676,"A","auto") && o.PrimaryOf(676)=="auto" && Rows("auto").Any(x=>x.Id==676) &&
            Drop(676,"auto","D") && o.PrimaryOf(676)=="D" && o.PrimaryOf(150)=="A",
            "warehouse automatic and backup destinations accept direct child drops");
        foreach(var key in new[]{"A","B","C","D","bird","auto"})
        {
            foreach(int id in o.Priority)open.Add((key,id));
            var rows=Rows(key);
            test(rows.Select(x=>x.Id).Distinct().Count()==rows.Count && !rows.Any(x=>x.Summary),
                "warehouse fully expanded rows unique on "+key);
        }
    }

    private static void DepotMultiSelect(Action<bool,string> test)
    {
        var o=Options.Defaults();o.Normalize();
        SortingPresets.Initialize(o,["A","B","C","D"]);
        o.SetDestinations(101,["A","D"]);o.RouteModes[101]=RouteMode.Together;
        var selection=new DepotSelection();
        var open=new HashSet<(string Key,int Group)>{("A",101),("A",150),("D",101),("D",150)};
        bool Press(string key,int id,bool ctrl=false,bool shift=false)
        {
            var rows=new DepotTree(o).Rows(key,open);
            int i=rows.FindIndex(x=>x.Id==id);
            if(i<0)throw new Exception($"missing depot row {id} in {key}");
            return selection.Press(key,rows,i,ctrl,shift);
        }
        Press("A",673);Press("A",676,shift:true);
        test(selection.Ids.SetEquals([673,674,675,676]),"multi-select shift uses the visible rows of one card");
        Press("A",672,shift:true);
        test(selection.Ids.SetEquals([672,673]),"multi-select reverse shift keeps the original anchor");
        test(!Press("D",673,ctrl:true) && selection.Ids.SetEquals([672]),"multi-select toggles one identity on a backup card");
        Press("D",673,ctrl:true);Press("B",103,ctrl:true);
        Press("D",673);selection.Context("A",672);
        test(selection.Ids.SetEquals([672,673,103]),"multi-select drag press and right-click inside keep the selection across warehouses");
        Press("B",104,shift:true);
        test(selection.Ids.SetEquals([104]),"multi-select shift never crosses cards");
        Press("A",673,ctrl:true);Press("A",675,ctrl:true,shift:true);
        test(selection.Ids.SetEquals([104,673,674,675]),"multi-select ctrl shift appends a range");
        selection.Context("A",676);
        test(selection.Ids.SetEquals([676]),"multi-select context outside selection targets only the clicked row");
        open.Clear();
        Press("A",101,shift:true);
        test(selection.Ids.SetEquals([101]),"multi-select collapsed anchor never includes hidden descendants");
        open.Add(("A",101));open.Add(("A",150));
        Press("A",673,ctrl:true);Press("A",150,ctrl:true);Press("B",103,ctrl:true);
        var priority=o.Priority.ToArray();
        o.SetDestinations(676,["C"]);
        var batch=selection.Plan(o,"bird",true);
        test(batch.Changes==2 && batch.Inherited==2 && o.PrimaryOf(101)=="A",
            "multi-select preview deduplicates selected parent and inherited descendants without applying");
        batch.Apply(o);
        test(o.PrimaryOf(101)=="bird" && o.Assigned(101,"D") && o.ModeOf(101)==RouteMode.Together &&
            o.PrimaryOf(103)=="bird" && o.PrimaryOf(673)=="bird" && o.Classes[673].FollowParent &&
            o.Classes[150].FollowParent && o.PrimaryOf(676)=="C" && o.Priority.SequenceEqual(priority),
            "multi-select drag keeps backups, independent exceptions, inherited edges and priority");
        test(selection.Plan(o,"bird",true).Changes==0,"multi-select repeat drop is a no-op");
        o.SetDestinations(150,["B","C"]);
        selection.Clear();open.UnionWith([("bird",101),("bird",150)]);
        Press("bird",673);Press("bird",101,ctrl:true);
        batch=selection.Plan(o,"A");batch.Apply(o);
        test(o.PrimaryOf(101)=="A" && o.PrimaryOf(673)=="A" && !o.Classes[673].FollowParent &&
            !o.HasOverflow(673) && o.PrimaryOf(150)=="B" && o.Assigned(150,"C") && o.PrimaryOf(676)=="C",
            "multi-select crosses an independent unselected intermediate route without changing it");
        Press("A",150,ctrl:true);Press("A",676,ctrl:true);
        batch=selection.Plan(o,null);batch.Apply(o);
        test(batch.Changes==3 && o.PrimaryOf(101)=="A" && o.Assigned(101,"D") &&
            new[]{150,673,676}.All(i=>o.Classes[i].FollowParent && o.ModeOf(i)==RouteMode.Together &&
                o.PrimaryOf(i)=="A" && !o.Overflow.ContainsKey(i)) && selection.Plan(o,null).Changes==0,
            "multi-select restore skips roots and clears only selected independent routes");
        selection.Single("A",673);Press("A",676,ctrl:true);
        selection.Plan(o,"C",true).Apply(o);
        open.Clear();
        test(new DepotTree(o).Rows("A",open).Count(r=>r.Summary && selection.Contains(r.Id))==2 &&
            o.PrimaryOf(673)=="C" && o.PrimaryOf(676)=="C" && o.PrimaryOf(672)=="A",
            "multi-select leaves detach to the new retainer and remain visible in the folded summary");
        test(!Press("A",673,ctrl:true) && Press("C",673,ctrl:true) && selection.Count==2,
            "multi-select collapsed summary and target row share selection identity");
        batch=selection.Plan(o,"A",true);batch.Apply(o);
        test(batch.Follow.Count==2 && o.Classes[673].FollowParent && o.Classes[676].FollowParent,
            "multi-select drop back onto parent restores both single-target children");
        selection.Plan(o,"auto").Apply(o);
        test(o.PrimaryOf(676)=="auto" && o.PrimaryOf(673)=="auto" && o.PrimaryOf(101)=="A",
            "multi-select auto allocation is limited to the selection");
        selection.Clear();
        test(selection.Count==0 && selection.Plan(o,"bird").Changes==0,"multi-select clear cancels pending choices");
    }
}
