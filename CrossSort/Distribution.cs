namespace CrossSort;

// A category occurs once in the list. Its breakdown includes even the
// descendants with independent routes. Only count occupied grid cells.
internal sealed class Distribution
{
    private readonly Options rules;
    private readonly Dictionary<int,Dictionary<string,int>> counts=[];
    private readonly Dictionary<int,List<int>> overrides=[];
    internal readonly Plan Source;
    internal readonly int[] Roots,Split,Inactive;
    // Destination budgets are measured per route owner. An independently
    // routed child must never count against the parent's allocation.
    internal readonly Dictionary<int,int> Outside=[];
    internal readonly bool Ready;
    internal readonly Placement[] Pinned;

    internal sealed record Product(uint Id,bool Hq,long Count,Dictionary<string,long> Before,Dictionary<string,long> After);
    internal sealed record Placement(int Id,string Target,int Slots,int AtTarget,Product[] Items);

    internal Distribution(Options rules,Plan plan,bool complete,IEnumerable<Store>? inventory=null)
    {
        this.rules=rules;Source=plan;
        Ready=complete && !plan.Warnings.Any(w=>w.StartsWith("预览未应用"));
        Roots=rules.Priority.Where(i=>rules.ParentOf(i)==0).ToArray();
        foreach(int i in rules.Priority)
        {
            if(rules.ParentOf(i)==0 || rules.Classes[i].FollowParent)continue;
            for(int p=rules.ParentOf(i);p!=0;p=rules.ParentOf(p))
            {
                if(!overrides.TryGetValue(p,out var list))overrides[p]=list=[];
                list.Add(i);
            }
        }
        var direct=new HashSet<int>();
        var intentional=new HashSet<int>();
        // For the everyday view count each occupied slot under exactly one
        // destination. A child can deliberately opt out of its parent's route.
        var pins=rules.Priority.Where(i=>rules.Active(i) && rules.RouteOwner(i)==i && rules.PrimaryOf(i)!="auto")
            .ToDictionary(i=>i,_=>new List<(string Key,Stack Item)>());
        foreach(var (key,slots) in plan.Result)
        {
            if(key=="bag" && rules.TransitOnly)continue;
            foreach(var x in slots.OfType<Stack>())
            {
                direct.Add(x.Group);
                int owner=rules.RouteOwner(x.Group);
                if(rules.HomeFor(x.Id)!=null)
                {
                    // A personal exception can intentionally split a category.
                    for(int i=x.Group;i!=0;i=rules.ParentOf(i))intentional.Add(i);
                }
                else if(pins.TryGetValue(owner,out var shelf))shelf.Add((key,x));
                if(Ready && plan.WarehouseSort && owner!=0 && !x.Locked && !x.Unique &&
                   !rules.NoBag.Contains(x.Id) && !rules.ItemHomes.ContainsKey(x.Id) && key!="bag" &&
                   rules.PrimaryOf(owner) is not ("auto" or "bag") && !rules.Assigned(owner,key))
                    Outside[owner]=Outside.GetValueOrDefault(owner)+1;
                for(int i=x.Group;i!=0;i=rules.ParentOf(i))
                {
                    if(!counts.TryGetValue(i,out var perStore))counts[i]=perStore=[];
                    perStore[key]=perStore.GetValueOrDefault(key)+1;
                }
            }
        }
        var before=(inventory??[]).Where(s=>plan.Result.ContainsKey(s.Key) && !(s.Key=="bag" && rules.TransitOnly))
            .SelectMany(s=>s.Slots.OfType<Stack>().Select(x=>(s.Key,Item:x)))
            .ToLookup(x=>(x.Item.Id,x.Item.Hq));
        static Dictionary<string,long> Quantities(IEnumerable<(string Key,Stack Item)> slots)=>
            slots.GroupBy(x=>x.Key).ToDictionary(g=>g.Key,g=>g.Sum(x=>(long)x.Item.Count));
        Pinned=pins.Select(p=>{
            var target=rules.PrimaryOf(p.Key);
            var items=p.Value.GroupBy(x=>(x.Item.Id,x.Item.Hq)).Select(g=>
                new Product(g.Key.Id,g.Key.Hq,g.Sum(x=>(long)x.Item.Count),Quantities(before[g.Key]),Quantities(g)))
                .OrderByDescending(i=>i.After.Keys.Any(k=>k!=target)).ToArray();
            return new Placement(p.Key,target,p.Value.Count,p.Value.Count(x=>x.Key==target),items);
        }).ToArray();
        Inactive=Ready?rules.Priority.Where(i=>rules.RouteOwner(i)==i && rules.Active(i) &&
            rules.PrimaryOf(i) is var key && key!="auto" && (!plan.Result.ContainsKey(key) || key=="bag" && rules.TransitOnly)
            && pins.TryGetValue(i,out var rows) && rows.Count>0).ToArray():[];
        foreach(int i in Inactive)Outside.Remove(i);
        // Do not recommend undoing intentional parent/child splits. Materia
        // have one common family even if the individual stats have few slots.
        Split=Ready?direct.Where(i=>i>0 && rules.Classes.ContainsKey(i))
            .Select(i=>rules.Within(i,258) && rules.RouteOwner(i)==rules.RouteOwner(258)?258:i)
            .Distinct().Where(i=>rules.Active(i) && !intentional.Contains(i) && Exceptions(i).Count==0 &&
                rules.PrimaryOf(i)!="bag" && !rules.HasOverflow(i) && !Inactive.Contains(rules.RouteOwner(i)) &&
                Counts(i).Keys.Count(k=>k!="bag")>1)
            .OrderByDescending(i=>Counts(i).Where(kv=>kv.Key!="bag").Sum(kv=>kv.Value))
            .ThenBy(i=>i).ToArray():[];
    }
    private static readonly Dictionary<string,int> Empty=[];
    internal IReadOnlyDictionary<string,int> Counts(int id)=>counts.GetValueOrDefault(id)??Empty;
    internal IReadOnlyList<int> Exceptions(int id)=>overrides.GetValueOrDefault(id)??[];
    internal int Total(int id)=>Counts(id).Values.Sum();
    internal IEnumerable<int> Find(string query,Func<uint,string> name)
    {
        query=query.Trim();
        if(query.Length==0)return [];
        var ids=Source.Result.Where(p=>p.Key!="bag" || !rules.TransitOnly)
            .SelectMany(p=>p.Value).OfType<Stack>().Where(x=>x.Id.ToString()==query ||
                name(x.Id).Contains(query,StringComparison.OrdinalIgnoreCase)).Select(x=>x.Group).ToHashSet();
        var matches=rules.Priority.Where(i=>ids.Contains(i) || rules.GroupName(i).Contains(query,StringComparison.OrdinalIgnoreCase));
        return matches.OrderByDescending(i=>Total(i)>0);
    }
    internal string Best(int id)
    {
        var primary=rules.PrimaryOf(id);
        return primary!="auto"?primary:Counts(id).Where(p=>p.Key!="bag" && !rules.Strict.Contains(p.Key) && !rules.Avoids(id,p.Key))
            .OrderByDescending(p=>p.Value).Select(p=>p.Key).FirstOrDefault()??"";
    }
}

// Try one persistent placement preference without changing the matching
// order, existing single item rules or the already accepted transfer plan.
internal sealed record RouteTrial(Plan Source,int Group,string Target,int Before,int After,
    int StoresBefore,int StoresAfter,int BagDelta,int BirdDelta,int OtherMoved,
    int VisitsBefore,int VisitsAfter,int StepsBefore,int StepsAfter,string Problem)
{
    internal static void Prefer(Options o,int group,string target)
    {
        o.DetachRoute(group);
        o.SetPrimary(group,target);
        o.Classes[group].ReserveSpace=true;
    }
    internal static RouteTrial Compare(List<Store> scope,Options opts,Plan source,int group,string target,
        IReadOnlyDictionary<uint,ItemFacts> facts,Dictionary<uint,List<Formula>>? recipes)
    {
        RouteTrial Fail(string issue)=>new(source,group,target,0,0,0,0,0,0,0,0,0,0,0,issue);
        if(!source.WarehouseSort || source.Deposits!=null || source.Inbound!=null ||
           !source.Result.ContainsKey(target) || target=="bag" || opts.Avoids(group,target) || opts.Strict.Contains(target) && !opts.Assigned(group,target))
            return Fail("当前模式或收纳限制不允许试算。");
        if(opts.Reserves(group) && opts.PrimaryOf(group)==target)
            return Fail("已优先留位。请检查受保护的物品或选择另一仓库。");
        var trial=SortingPresets.Copy(opts);
        Prefer(trial,group,target);
        var next=Planner.Build(scope,trial,id=>facts.TryGetValue(id,out var f)?f.Name:id.ToString(),id=>facts[id],recipes:recipes);
        if(!next.WarehouseSort)return Fail(next.Warnings.FirstOrDefault()??"没有可用空间。");
        bool Here(Stack item)=>trial.Within(item.Group,group);
        int Used(Plan p,string key)=>p.Result.GetValueOrDefault(key)?.Count(x=>x!=null)??0;
        int At(Plan p)=>p.Result[target].OfType<Stack>().Count(Here);
        int Places(Plan p)=>p.Result.Count(e=>e.Key!="bag" && e.Value.OfType<Stack>().Any(Here));
        int a=Places(source),b=Places(next);
        if(b>=a || At(next)<=At(source))return Fail("优先留位后仍无法减少占用的仓库数，建议保持现状。");
        int bag=Used(next,"bag")-Used(source,"bag"),bird=Used(next,"bird")-Used(source,"bird");
        if(bag>0 || target!="bird" && bird>0)return Fail("集中会挤占背包或鸟包的空格，建议保持现状。");
        int other=0;
        foreach(var (key,slots) in source.Result)
        {
            var kept=next.Result[key].OfType<Stack>().Where(i=>!Here(i)).CountBy(i=>(i.Id,i.Hq,i.Count)).ToDictionary();
            foreach(var i in slots.OfType<Stack>().Where(i=>!Here(i)))
            {
                var k=(i.Id,i.Hq,i.Count);
                if(kept.GetValueOrDefault(k)>0)kept[k]--;else other++;
            }
        }
        var old=TransferPlanner.Forecast(scope,source);
        var proposed=TransferPlanner.Forecast(scope,next);
        return new(source,group,target,At(source),At(next),a,b,bag,bird,other,old.RetainerVisits,
            proposed.RetainerVisits,old.Count,proposed.Count,"");
    }
}

// Editing a smart group uses the actual classifier on a private draft.
// No temporary changes to the saved rules or the live planner.
internal sealed class SpecialDraft
{
    internal readonly Options Rules;
    internal readonly int Id;
    internal readonly bool New;
    internal ClassRule Rule=>Rules.Classes[Id];
    internal SpecialDraft(Options current,int id=0)
    {
        Rules=SortingPresets.Copy(current);
        New=id==0;
        Id=New?Rules.AddClass(new(){Preset=false},"auto"):id;
    }
    internal void Pick(Options original,ItemFacts item,bool selected)
    {
        uint key=item.Id;
        if(selected)
        {
            Rule.Excluded.Remove(key);
            if(Rules.Within(Rules.Classify(item,false),Id) && Rules.Within(Rules.Classify(item,true),Id))return;
            Rules.AssignItem(key,Id);
            return;
        }
        // Deselecting a temporary pick must restore an earlier item override.
        if(Rules.ItemGroups.GetValueOrDefault(key)==Id)
        {
            int prior=original.ItemGroups.GetValueOrDefault(key);
            if(prior==0 || prior==Id)Rules.ItemGroups.Remove(key);
            else Rules.ItemGroups[key]=prior;
        }
        if(Rule.Matches(item,false,false) || Rule.Matches(item,true,false) || original.Classes.GetValueOrDefault(Id)?.Excluded.Contains(key)==true)
            Rule.Excluded.Add(key);
    }
    internal string SuggestedName(Func<uint,string> name)
    {
        var parts=new List<string>();
        if(Rule.Dyes)parts.Add("成品染剂");
        if(Rule.Glamour)parts.Add("幻化武器");
        if(Rule.Ultimate)parts.Add("绝武");
        if(Rule.Shop)parts.Add("商城服装候选");
        if(Rule.Weapons)parts.Add("武器与盾");
        if(Rule.Purple)parts.Add("紫色武器");
        if(Rule.All)parts.Add("全部物品");
        parts.AddRange(ClassSource.Roots.SelectMany(r=>r.Nodes()).Where(n=>n.Selected(Rule) && !(Rule.Ultimate && n.Sub==Groups.UltimateSub)).Select(n=>n.Name));
        var ids=Rules.ItemGroups.Where(p=>p.Value==Id).Select(p=>p.Key).ToArray();
        string label=parts.Count>0?string.Join("与",parts.Take(2))+(parts.Count>2?"等":""):
            ids.Length>0?name(ids[0])+(ids.Length>1?$"等 {ids.Length} 种":""):"指定物品";
        label=new string(label.Where(c=>!char.IsControl(c)).ToArray()).Replace("##","＃＃").Trim();
        if(label=="")label="指定物品";
        if(label.Length>88)label=label[..(char.IsHighSurrogate(label[87])?87:88)]+"…";
        var taken=Rules.Priority.Where(i=>i!=Id).Select(Rules.GroupName).ToHashSet();
        string result=label;
        for(int i=2;taken.Contains(result);i++)result=label+" "+i;
        return result;
    }
    internal void Commit(Options current,bool saveRoute=true)
    {
        if(New)
        {
            if(current.Classes.ContainsKey(Id))throw new InvalidOperationException("分组已更改，请重新选择。");
            current.Priority.Insert(0,Id);
        }
        current.Classes[Id]=Rule;
        if(saveRoute)
        {
            if(!Rules.RecommendedRoutes.ContainsKey(Id))current.RecommendedRoutes.Remove(Id);
            current.SetDestinations(Id,Rules.Destinations(Id),false);
            if(Rules.HasOverflow(Id))current.RouteModes[Id]=Rules.ModeOf(Id);
        }
        else if(New)current.SetDestinations(Id,[]);
        current.ItemGroups=Rules.ItemGroups;
        current.OrderTree();
    }
}
