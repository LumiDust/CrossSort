namespace CrossSort;

// The preset is a starting point, never a set of writes to the character's
// rules. Both the preview and the executor use this same retainer order.
internal sealed class ShelfLayout
{
    private readonly Options rules;
    private readonly string[] retainers;
    private readonly bool tree;
    private readonly bool bird;
    private readonly Dictionary<int,string> anchors=[];
    internal static bool UnassignedStrict(Options rules,string key)=>key!="bag" && rules.Strict.Contains(key) &&
        !rules.Priority.Any(i=>rules.Active(i) && rules.Assigned(i,key));

    internal ShelfLayout(Options rules,IEnumerable<Store> scope)
    {
        this.rules=rules;
        tree=InitialGroups.HasTree(rules);
        var stores=scope.Where(s=>s.Key!="bag" && !rules.Strict.Contains(s.Key)).ToArray();
        retainers=stores.Where(s=>s.Key!="bird").Select(s=>s.Key).ToArray();
        bird=stores.Any(s=>s.Key=="bird");
        // A clear majority already in one retainer is a better home than
        // moving all its contents to match an untailored starter preset.
        foreach(var family in stores.Where(s=>s.Key!="bird").SelectMany(s=>s.Slots.OfType<Stack>()
            .Where(x=>!x.Locked && rules.HomeFor(x.Id)==null && rules.PrimaryOf(x.Group)=="auto")
            .Select(x=>(s.Key,Group:Section(rules,x.Group)))).GroupBy(x=>x.Group))
        {
            var top=family.GroupBy(x=>x.Key).MaxBy(g=>g.Count())!;
            if(top.Count()*2>family.Count())anchors[family.Key]=top.Key;
        }
    }
    internal static int Section(Options o,int group)
    {
        // Aggregate leaves to a readable purpose. Keep explicit subgroups
        // independent, including a custom group under a built-in category.
        int owner=o.RouteOwner(group);
        if(o.PrimaryOf(group)!="auto")return owner;
        for(int id=group;id!=0;id=o.ParentOf(id))
            if(id==owner || id is >=1 and <=26 or 150 or 151 or >=1000)return id;
        return group;
    }

    internal string? Seed(int group)
    {
        if(!InitialGroups.Known(group) || !rules.Classes.ContainsKey(group) || !rules.Active(group) ||
            rules.PrimaryOf(group)!="auto")return null;
        int root=rules.RouteOwner(group);
        if(rules.ParentOf(root)!=0 || !InitialGroups.Known(root) || !tree && root>26)return null;
        if(retainers.Length==0)return bird && !rules.Avoids(group,"bird")?"bird":null;
        int index=tree?InitialGroups.Home(root,retainers.Length):SortingPresets.Home(root,retainers.Length);
        for(int i=0;i<retainers.Length;i++)
        {
            var key=retainers[(index+i)%retainers.Length];
            if(!rules.Avoids(group,key))return key;
        }
        return null;
    }

    internal string? Preferred(int group)
    {
        var seed=Seed(group);
        if(seed==null)return null;
        var anchor=anchors.GetValueOrDefault(Section(rules,group),seed);
        return rules.Avoids(group,anchor)?seed:anchor;
    }
}

internal sealed class ShelfAnalysis
{
    internal sealed record Row(int Group,uint Sample,int Slots,bool Assigned,bool Starter);
    internal sealed record BagSection(string Title,Stack[] Items);
    internal sealed record Shelf(string Key,int Before,int After,int Capacity,Row[] Rows,Row[] Details,
        Dictionary<int,int> BeforeGroups,Dictionary<int,int> AfterGroups)
    {
        internal BagSection[] BagUsage {get;init;}=[];
    }
    internal sealed record Offer(int Group,uint Sample,int Slots,Dictionary<string,int> At,string Reason,string[] Targets)
    {
        internal int Warehouses=>At.Count;
    }
    internal readonly Shelf[] Shelves;
    internal readonly Offer[] Offers;
    internal readonly Plan Source;
    internal readonly bool Ready;
    internal readonly bool Forecast;
    internal readonly bool Cached;
    internal readonly DateTime Analyzed=DateTime.Now;

    internal string Summary(ShelfAnalysis? prior,int? suggested=null)
    {
        string source=Cached?"含缓存":"当前库存";
        int read=Shelves.Count(s=>s.Capacity>0);
        if(!Ready)return $"库存未读全  {read}/{Shelves.Length} 仓 · {source}，请读取库存后重试。";
        if(!Forecast)return "无法生成方案 · "+source+"，下方显示原仓分布。";
        int changes=Shelves.Count(s=>s.Before!=s.After);
        string result=$"分析完成 · {source}    {read} 仓    {suggested??Offers.Length} 项推荐";
        if(prior?.Forecast!=true)return result+$"    {changes} 仓占用将变化";
        int changed=Shelves.Count(s=>!prior.Source.Result.TryGetValue(s.Key,out var old) ||
            !Source.Result.TryGetValue(s.Key,out var current) || !old.SequenceEqual(current))+
            prior.Shelves.Count(s=>Shelves.All(n=>n.Key!=s.Key));
        bool same=Offers.Length==prior.Offers.Length && Offers.Zip(prior.Offers).All(p=>
            p.First.Group==p.Second.Group && p.First.Slots==p.Second.Slots &&
            p.First.Targets.SequenceEqual(p.Second.Targets) && p.First.At.SequenceEqual(p.Second.At));
        return result+"    "+(changed!=0?$"与上次相比，{changed} 仓布局有变化":same?"布局和推荐均无变化":"布局未变，推荐已更新");
    }

    // Stable IDs from InitialGroups. Only surface options that match real
    // inventory, and never suggest replacing a player's explicit destination.
    private static readonly (int Id,string Reason)[] Special=[
        (258,"不同属性一起收纳"),(255,"染色时方便取用"),(15,"与普通水产分开"),
        (500+Groups.GearBoxSub,"集中查看待开箱装备"),(500+Groups.UltimateSub,"单独收藏绝境战武器"),
        (RelicWeapons.OriginalGroup,"集中保存各阶段肝武和盾"),(RelicWeapons.ReplicaGroup,"将肝武复制品与本体分开"),
        (834,"集中管理藏宝图"),(820,"单独存放典礼请柬"),(812,"集中兑换零式装备"),
        (810,"集中兑换绝境战武器"),(22,"工房与航行材料集中取用"),(24,"种子和土壤一起收纳"),
        (18,"单独收纳生产采集补给"),(17,"战斗前方便补给"),(26,"集中存放维修用品"),
        (21,"寻宝前方便取用"),(13,"与普通制作材料分开"),(16,"特殊用途素材单独收纳")
    ];

    internal ShelfAnalysis(Options rules,Plan plan,List<Store> scope,bool ready,Func<uint,ItemFacts>? facts=null)
    {
        Source=plan;Ready=ready;Cached=scope.Any(s=>s.Cached);
        Forecast=ready && !plan.Warnings.Any(w=>w.StartsWith("预览未应用"));
        var layout=new ShelfLayout(rules,scope);
        var tree=new DepotTree(rules);
        bool hasSupplements=facts!=null && rules.Classes.Any(p=>p.Key>=1000 && p.Value.AfterPreset && rules.Active(p.Key));
        var cards=new List<Shelf>();
        var active=scope.Where(s=>s.Key!="bag" || !rules.TransitOnly).ToArray();
        var duplicates=scope.SelectMany(s=>s.Slots.OfType<Stack>()).Where(x=>x.Unique)
            .GroupBy(x=>x.Id).Where(g=>g.Skip(1).Any()).Select(g=>g.Key).ToHashSet();
        var inStock=active.SelectMany(s=>Forecast?plan.Result.GetValueOrDefault(s.Key)??s.Slots:s.Slots)
            .OfType<Stack>().Select(x=>ShelfLayout.Section(rules,x.Group)).ToHashSet();
        foreach(var store in active.OrderBy(s=>s.Key=="bag"?1:s.Key=="bird"?2:0))
        {
            var key=store.Key;
            var slots=Forecast?plan.Result.GetValueOrDefault(key)??store.Slots:store.Slots;
            Row[] Sections(Func<Stack,int> group)=>slots.OfType<Stack>().GroupBy(group)
                .Select(g=>new Row(g.Key,g.First().Id,g.Count(),rules.Assigned(g.Key,key),false))
                .OrderByDescending(r=>r.Assigned).ThenByDescending(r=>r.Slots).ThenBy(r=>r.Group).ToArray();
            // Count a split stack once per occupied slot under the route that
            // receives it here. Keep its actual preset for matching and sorting.
            int Placed(Stack x)
            {
                if(!hasSupplements || x.Locked || rules.Assigned(x.Group,key) || rules.Avoids(x.Group,key) ||
                    rules.HomeFor(x.Id)==key || key=="bag" && (rules.Rules.ContainsKey(x.Id) || rules.Handy.Contains(x.Id)))return x.Group;
                return rules.SupplementGroups(x,facts!(x.Id)).FirstOrDefault(g=>rules.Assigned(g,key),x.Group);
            }
            var groups=Sections(x=>ShelfLayout.Section(rules,Placed(x))).ToList();
            foreach(int id in rules.Priority.Where(id=>rules.Active(id) && rules.RouteOwner(id)==id && rules.PrimaryOf(id)==key))
                if(groups.All(r=>r.Group!=id))groups.Add(new(id,0,0,true,false));
            if(!rules.Strict.Contains(key) && rules.StorageMode==StorageMode.Smart && plan.Inbound==null)
            {
                foreach(int id in rules.Priority.Where(i=>i is >=1 and <=26 && !inStock.Contains(i) && layout.Seed(i)==key))
                    if(groups.All(r=>r.Group!=id))groups.Add(new(id,0,0,false,true));
            }
            // Keep the editable routes separate from transient inventory.
            // Slot counts include merged stacks once, even if only part was kept.
            string Reason(Stack x)=>!Forecast?"当前持有":
                x.Locked || duplicates.Contains(x.Id)?"受保护":
                plan.BagKeeps?.Contains((x.Id,x.Hq))==true?"常用与备料":
                rules.Assigned(Placed(x),key)?"手动指定分类":"原包余量";
            cards.Add(new(key,store.Slots.Count(x=>x!=null),slots.Count(x=>x!=null),slots.Length,groups.ToArray(),Sections(x=>x.Group),
                tree.Counts(store.Slots,Placed),tree.Counts(slots,Placed)){
                BagUsage=key!="bag"?[]:slots.OfType<Stack>().GroupBy(Reason).Select(g=>new BagSection(g.Key,g.ToArray())).ToArray()
            });
        }
        Shelves=cards.ToArray();
        if(!ready){Offers=[];return;}
        var choices=active.Where(s=>s.Key!="bag" && !rules.Strict.Contains(s.Key)).ToArray();
        var stock=active.SelectMany(s=>s.Slots.OfType<Stack>()
            .Where(x=>!x.Locked && !duplicates.Contains(x.Id) && !rules.Rules.ContainsKey(x.Id) && !rules.NoBag.Contains(x.Id) &&
                !rules.ItemGroups.ContainsKey(x.Id) && !rules.ItemHomes.ContainsKey(x.Id) && !rules.Targets.ContainsKey(x.Id) &&
                rules.PrimaryOf(x.Group)=="auto").Select(x=>(s.Key,Item:x))).ToArray();
        var suggestions=new List<Offer>();
        var custom=rules.Priority.Where(id=>id>=1000 && rules.ParentOf(id)==0).Select(id=>(id,"沿用你的自定义组"));
        foreach(var (id,reason) in custom.Concat(Special))
        {
            if(!rules.Classes.ContainsKey(id) || !rules.Active(id) || rules.PrimaryOf(id)!="auto" ||
                suggestions.Any(o=>rules.Within(o.Group,id)))continue;
            var hits=stock.Where(x=>rules.Within(x.Item.Group,id)).ToArray();
            if(hits.Length==0)continue;
            var counts=hits.ToLookup(x=>x.Key);
            var incumbents=active.Where(s=>ShelfLayout.UnassignedStrict(rules,s.Key) && counts.Contains(s.Key));
            var targets=choices.Concat(incumbents).Where(s=>!rules.Avoids(id,s.Key)).Select(s=>{
                int already=counts[s.Key].Count();
                int room=s.Slots.Count(x=>x==null)+already;
                return (s.Key,Already:already,Fits:room>=hits.Length);
            }).OrderByDescending(x=>rules.Strict.Contains(x.Key))
              .ThenByDescending(x=>x.Fits)
              .ThenByDescending(x=>x.Key=="bird" && id==255)
              .ThenByDescending(x=>x.Already).ThenByDescending(x=>x.Key==layout.Preferred(id))
              .ThenBy(x=>x.Key=="bird").Select(x=>x.Key).ToArray();
            if(targets.Length==0)continue;
            var otherDedicated=active.Where(s=>s.Key!="bag" && rules.Strict.Contains(s.Key) && !targets.Contains(s.Key) && !rules.Avoids(id,s.Key));
            suggestions.Add(new(id,hits[0].Item.Id,hits.Length,counts.ToDictionary(g=>g.Key,g=>g.Count()),reason,
                [..targets,..otherDedicated.Select(s=>s.Key)]));
        }
        Offers=suggestions.OrderByDescending(x=>rules.Strict.Contains(x.Targets[0]))
            .ThenByDescending(x=>x.Group>=1000 && x.Slots>=5)
            .ThenByDescending(x=>x.Warehouses>1).ThenByDescending(x=>x.Slots).ToArray();
    }
}
