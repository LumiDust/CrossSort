namespace CrossSort;

internal record Stack(uint Id, bool Hq, int Count, int Limit, int Group, bool Locked = false, bool Unique = false)
{
    public string Grade => Hq ? "HQ" : "NQ";
}
internal record Store(string Key, string Name, Stack?[] Slots, DateTime Time)
{
    public bool Cached {get;init;}
    public bool Prepared {get;private init;}
    public Store ForPreview(Func<Stack,Stack> rebuild)=>!Cached?this:this with
    {
        Slots=Slots.Select(x=>x==null?null:rebuild(x)).ToArray(),Prepared=true
    };
}
public enum Quality { Any, HqOnly, HqFirst, NqOnly, NqFirst }
public sealed record Rule(int Amount = 0, Quality Quality = Quality.Any, bool Refill = true,
                          bool Front = false, int Pin = -1);
public sealed partial class Options
{
    public Dictionary<uint, Rule> Rules { get; set; } = new();
    public HashSet<uint> NoBag { get; set; } = [];
    public Dictionary<uint,string> NoBagTargets { get; set; } = new();
    internal void SetNoBag(uint id,bool enabled,string? target=null)
    {
        NoBagTargets.Remove(id);
        if(!enabled){NoBag.Remove(id);return;}
        ItemHomes.Remove(id);
        if(!string.IsNullOrWhiteSpace(target) && target is not ("auto" or "bag"))NoBagTargets[id]=target;
        Rules.Remove(id);
        Handy.Remove(id);
        NoBag.Add(id);
    }
    internal void KeepInBag(uint id,Rule? rule=null)
    {
        SetNoBag(id,false);
        if(rule==null)Rules.TryAdd(id,new());
        else Rules[id]=rule;
    }
    public bool PendingLayout { get; set; }
    public static Options Defaults()=>InitialGroups.Create();
    public Dictionary<int,string> Routes { get; set; } = new();
    public HashSet<string> Strict { get; set; } = new();
    // Json.NET otherwise appends the saved order after the initialized defaults.
    [Newtonsoft.Json.JsonProperty(ObjectCreationHandling=Newtonsoft.Json.ObjectCreationHandling.Replace)]
    public List<int> Priority { get; set; } = Enumerable.Range(1,Groups.Names.Length-1).ToList();
    public HashSet<string> Exclude { get; set; } = new();
    public bool NoRetainers { get; set; }
    public bool UseBird { get; set; }
    public bool TransitOnly { get; set; }
    // Preserve the character's routing tree and single-item destinations. Bag
    // keep/refill, pin and crafting rules must not reserve warehouse stock.
    internal Options WithoutBagRequests()
    {
        var copy=(Options)MemberwiseClone();
        copy.Rules=[];copy.Targets=[];copy.Handy=[];copy.Kits=[];copy.StockBands=[];
        return copy;
    }
    internal void SetHandy(uint id,bool enabled)
    {
        if(!enabled){Handy.Remove(id);return;}
        if(!NoBag.Contains(id)){Handy.Add(id);KeepSpace=true;}
    }
    internal bool CanRefill(uint id)=>!NoBag.Contains(id) && Rules.GetValueOrDefault(id)?.Refill!=false;
}
internal sealed record Plan(Dictionary<string,Stack?[]> Result, List<string> Warnings)
{
    public CapacityBlock? Block {get;init;}
    public bool WarehouseSort {get;init;}
    public bool PartialSort {get;init;}
    internal IReadOnlyDictionary<int,string>? AutoHomes {get;init;}
    public TransitBag? Transit {get;init;}
    public DepositStage? Deposits {get;init;}
    public List<Transfer>? Inbound {get;init;}
    internal HashSet<uint>? KitPickups {get;init;}
    public QuickGoal? Goal {get;init;}
    public MergePlan? Merge {get;init;}
    public IReadOnlySet<(uint Id,bool Hq)>? BagKeeps {get;init;}
}
internal static class Planner
{
    private static int Rank(int n)=>n<0?int.MaxValue:n;

    // Use the same order when reserving capacity and when arranging final
    // slots. Never let the order in which retainers were read break up a family.
    private static (int Group,int Subgroup,int Theme,int Box,int Category,int Sub,int Native,int Job,int Level,uint Id)
        Order(Stack item,Options settings,Func<uint,ItemFacts>? facts,string? store=null)
    {
        int priority=settings.PlacementRank(store??settings.PrimaryOf(item.Group),item.Group);
        var info=facts?.Invoke(item.Id);
        int subgroup=Rank(settings.Priority.IndexOf(item.Group));
        if(info==null)return (priority,subgroup,0,0,0,0,0,0,0,item.Id);
        int theme=settings.Classes.GetValueOrDefault(item.Group)?.Dyes==true
            ?info.Weapon?0:info.Dye?1:2:0;
        int level=info.GearBox?info.BoxLevel:info.Equippable || info.Category==58?info.ItemLevel:0;
        return (priority,subgroup,theme,info.GearBox?0:1,info.FamilyCategory,info.Sub,
            info.Sub==0?info.SortCategory:info.Category,info.Equippable?info.JobCategory:0,level,item.Id);
    }
    private static bool Preferred(Stack item,Options settings)=>
        item.Hq==(settings.Rules.GetValueOrDefault(item.Id)?.Quality is not (Quality.NqFirst or Quality.NqOnly));

    public static Plan Build(List<Store> scope, Options settings, Func<uint,string> name,Func<uint,ItemFacts>? facts=null,
        Stack?[]? originalBag=null,Dictionary<uint,List<Formula>>? recipes=null,IReadOnlySet<int>? depositKept=null,
        TransitBag? transit=null)=>BuildCore(scope,settings,name,facts,originalBag,recipes,depositKept,transit,false);

    private static Plan BuildCore(List<Store> scope,Options settings,Func<uint,string> name,Func<uint,ItemFacts>? facts,
        Stack?[]? originalBag,Dictionary<uint,List<Formula>>? recipes,IReadOnlySet<int>? depositKept,
        TransitBag? transit,bool deferBagClaims)
    {
        const string bag = "bag";
        var before = scope.ToDictionary(s=>s.Key,s=>s.Slots);
        var output = scope.ToDictionary(s=>s.Key,s=>new Stack?[s.Slots.Length]);
        var notes = new List<string>();
        CapacityBlock? block=null;
        Plan Abort(string error) => new(before, ["预览未应用，保留原布局。"+error]){Block=block};
        if (!output.ContainsKey(bag)) return Abort("请先读取背包。");
        if(settings.TransitOnly || transit!=null)
        {
            if(before.Count==1)return Abort("背包只作中转，请至少勾选一名雇员或鸟包。");
            if(depositKept!=null)return Abort("背包只作中转，不能同时执行指定入库。");
            transit??=new(before[bag]);
            transit.Check(before[bag]);
            settings=settings.WithoutBagRequests();
            // No final capacity. A replan may still have outbound cargo in
            // the previously empty slots, so keep the real input snapshot.
            output[bag]=[];
        }
        // Partial deposits lock their remainder through cross-store allocation.
        // Credit these quantities toward existing keeps without moving them twice.
        var keptInBag=depositKept?.Select(i=>before[bag][i]!).ToArray()??[];
        int Credit(uint id,Quality quality)=>keptInBag.Where(x=>x.Id==id && StockIndex.Allowed(x,quality)).Sum(x=>x.Count);
        // A retainer can have its own copy. Never gather duplicate UNIQUE items
        // in one inventory, even temporarily in the player's bag.
        var duplicates=scope.SelectMany(s=>s.Slots).OfType<Stack>().Where(x=>x.Unique)
            .GroupBy(x=>x.Id).Where(g=>g.Skip(1).Any()).Select(g=>g.Key).ToHashSet();
        foreach(var id in duplicates) notes.Add($"{name(id)} 有多件同款唯一物品，各自留在原仓库。");
        var items = new List<(string Key, Stack Item)>();
        var localCopies=new List<Stack>();
        foreach (var s in scope)
        for (int i=0; i<s.Slots.Length; i++)
        {
            if(s.Slots[i] is not {} x) continue;
            if(s.Key==bag && transit!=null)
            {
                if(transit.Protected(i))continue;
                if(x.Locked || duplicates.Contains(x.Id))return Abort($"中转中的「{name(x.Id)}」受保护或唯一性冲突。");
            }
            if(s.Key==bag && settings.NoBag.Contains(x.Id) && (x.Locked || duplicates.Contains(x.Id)))
                return Abort($"「{name(x.Id)}」设为不放入背包，但{(x.Locked?"该格受保护或指定了部分存入":"存在多件同款唯一物品")}，无法移出。");
            if(x.Locked) output[s.Key][i]=x;
            else if(duplicates.Contains(x.Id))
            {
                if(s.Key==bag)localCopies.Add(x);
                else output[s.Key][i]=x;
            }
            else items.Add((s.Key,x));
        }
        var remaining = items.GroupBy(x=>(x.Item.Id,x.Item.Hq)).ToDictionary(g=>g.Key,g=>g.Sum(x=>x.Item.Count));
        int Add(string key, Stack item, int amount, int at=-1)
        {
            var slots = output[key];
            int Put(int i)
            {
                var slot = slots[i];
                if(slot!=null && (slot.Locked || slot.Id!=item.Id || slot.Hq!=item.Hq)) return 0;
                int current = slot?.Count??0;
                int n = Math.Min(item.Limit-current,amount);
                if(n>0) slots[i]=item with {Count=current+n};
                return n;
            }
            if(at>=0) return at<slots.Length ? Put(at) : 0;
            int start=amount;
            for(int i=0;i<slots.Length && amount>0;i++) if(slots[i]!=null) amount-=Put(i);
            for(int i=0;i<slots.Length && amount>0;i++) if(slots[i]==null) amount-=Put(i);
            return start-amount;
        }

        // Plan protected totals across all selected inventories, one grade at a time.
        var protectedStacks = new List<(Stack Item,int Count,int Pin,bool Front)>();
        foreach(var x in localCopies)
        {
            var r=settings.Rules.GetValueOrDefault(x.Id);
            protectedStacks.Add((x,x.Count,r?.Pin??-1,r?.Front??false));
        }
        foreach(var (id,rule) in settings.Rules)
        {
            if(duplicates.Contains(id) || settings.NoBag.Contains(id)) continue;
            var sources=items.Where(x=>x.Item.Id==id).ToList();
            // "Keep existing" is measured before transit. Temporary cargo
            // must not become a new reservation when a later store changes.
            if(rule.Amount==0 && originalBag!=null)
            {
                bool pinUsed=depositKept?.Contains(rule.Pin)==true;
                foreach(var quality in originalBag.OfType<Stack>().Where(x=>x.Id==id && !x.Locked).GroupBy(x=>x.Hq))
                {
                    var current=sources.Where(x=>x.Key==bag && x.Item.Hq==quality.Key).ToArray();
                    int retain=Math.Min(quality.Sum(x=>x.Count)-keptInBag.Where(x=>x.Id==id && x.Hq==quality.Key).Sum(x=>x.Count),current.Sum(x=>x.Item.Count));
                    if(retain<=0)continue;
                    protectedStacks.Add((current[0].Item,retain,pinUsed?-1:rule.Pin,rule.Front));
                    pinUsed=true;remaining[(id,quality.Key)]-=retain;
                }
                continue;
            }
            int target=rule.Amount==0?sources.Where(x=>x.Key==bag).Sum(x=>x.Item.Count):rule.Amount-Credit(id,rule.Quality);
            if (target<=0) continue;
            bool firstHq = rule.Quality is Quality.HqOnly or Quality.HqFirst ||
                rule.Quality==Quality.Any && sources.FirstOrDefault(x=>x.Key==bag).Item?.Hq==true;
            bool pinned=depositKept?.Contains(rule.Pin)==true;
            foreach(bool hq in new[]{firstHq,!firstHq})
            {
                if (rule.Amount>0 && ((hq && rule.Quality==Quality.NqOnly)||(!hq && rule.Quality==Quality.HqOnly))) continue;
                var available=sources.Where(x=>x.Item.Hq==hq && (x.Key==bag || rule.Amount>0 && rule.Refill)).ToArray();
                int take=Math.Min(target,available.Sum(x=>x.Item.Count));
                if(take<=0) continue;
                protectedStacks.Add((available[0].Item,take,pinned?-1:rule.Pin,rule.Front));
                pinned=true;
                remaining[(id,hq)]-=take;
                target-=take;
            }
            if(target>0) notes.Add($"{name(id)} 还缺 {target} 个（按所选品质和补充范围）");
        }
        // A recipe is a minimum, shared with all permanent keeps. Never
        // rewrite a pin, count a transit stack twice, or mix grades.
        var supplies=settings.Targets.Count==0?new SupplyTree():
            SupplyTree.Calculate(new StockIndex(scope,_=>true),settings,recipes??new());
        if(supplies.Error!="")return Abort(supplies.Error);
        var needs=supplies.Needs;
        foreach(var (id,amount) in needs)
        {
            if(settings.NoBag.Contains(id))continue;
            var rule=settings.Rules.GetValueOrDefault(id)??new();
            var kept=protectedStacks.Where(p=>p.Item.Id==id).ToList();
            int left=amount-Credit(id,rule.Quality)-kept.Where(p=>StockIndex.Allowed(p.Item,rule.Quality)).Sum(p=>p.Count);
            bool pinned=kept.Count>0 || depositKept?.Contains(rule.Pin)==true;
            foreach(var row in items.Where(r=>r.Item.Id==id && StockIndex.Allowed(r.Item,rule.Quality) &&
                (r.Key==bag || rule.Refill))
                .OrderByDescending(r=>rule.Quality==Quality.Any || Preferred(r.Item,settings))
                .ThenByDescending(r=>r.Key==bag).ThenBy(r=>r.Item.Hq).DistinctBy(r=>r.Item.Hq))
            {
                if(left<=0)break;
                var key=(id,row.Item.Hq);
                int available=remaining[key];
                if(!rule.Refill)
                    available=Math.Min(available,items.Where(x=>x.Key==bag && x.Item.Id==id && x.Item.Hq==key.Hq)
                        .Sum(x=>x.Item.Count)-kept.Where(p=>p.Item.Hq==key.Hq).Sum(p=>p.Count));
                int count=Math.Min(left,available);
                if(count<=0)continue;
                protectedStacks.Add((row.Item,count,pinned?-1:rule.Pin,rule.Front));
                pinned=true;remaining[key]-=count;left-=count;
            }
            if(left>0)notes.Add($"备料 · {name(id)} 还缺 {left} 个，请检查库存、品质和补充设置。");
        }
        // Active kits only guard current holdings. Taking missing items is an
        // explicit refill, never a side effect of a warehouse sort.
        var kitGoals=settings.BagGoals(originalBag??before[bag]);
        foreach(var (id,goal) in kitGoals)
        {
            if(duplicates.Contains(id))continue;
            var local=items.Where(x=>x.Key==bag && x.Item.Id==id).Select(x=>x.Item).ToArray();
            int Held(bool hq)=>protectedStacks.Where(p=>p.Item.Id==id && p.Item.Hq==hq).Sum(p=>p.Count)+
                keptInBag.Where(x=>x.Id==id && x.Hq==hq).Sum(x=>x.Count);
            int Supply(bool hq)
            {
                int original=originalBag?.OfType<Stack>().Where(x=>x.Id==id && x.Hq==hq && !x.Locked).Sum(x=>x.Count)??int.MaxValue;
                int now=local.Where(x=>x.Hq==hq).Sum(x=>x.Count)+keptInBag.Where(x=>x.Id==id && x.Hq==hq).Sum(x=>x.Count);
                return Math.Max(Held(hq),Math.Min(original,now));
            }
            int ah=Supply(true),an=Supply(false),h=Held(true),n=Held(false);
            var keep=settings.Rules.GetValueOrDefault(id);
            var desired=goal.Reserve((ah,an),(h,n),
                (keep==null || keep is {Amount:>0,Pin:<0,Quality:Quality.Any}) && !keptInBag.Any(x=>x.Id==id),
                keep?.Quality??Quality.Any);
            int shift=Math.Max(0,n-desired.Nq)-Math.Max(0,h-desired.Hq);
            if(shift!=0)
            {
                int release=Math.Abs(shift);
                for(int i=protectedStacks.Count-1;i>=0 && release>0;i--)
                {
                    var prior=protectedStacks[i];
                    if(prior.Item.Id!=id || prior.Item.Hq!=(shift<0))continue;
                    int count=Math.Min(prior.Count,release);
                    remaining[(id,prior.Item.Hq)]+=count;
                    release-=count;prior.Count-=count;
                    if(prior.Count==0)protectedStacks.RemoveAt(i);
                    else protectedStacks[i]=prior;
                }
                h=Held(true);n=Held(false);
            }
            foreach(var x in local.DistinctBy(x=>x.Hq))
            {
                int add=x.Hq?desired.Hq-h:desired.Nq-n;
                if(add<=0)continue;
                protectedStacks.Add((x,add,-1,keep?.Front??false));
                remaining[(id,x.Hq)]-=add;
            }
        }
        foreach(var p in protectedStacks.Where(p=>p.Pin>=0))
        {
            if(Add(bag,p.Item,p.Count,p.Pin)==0) return Abort($"背包第 {p.Pin+1} 格固定位置冲突。");
        }
        foreach(var p in protectedStacks.OrderByDescending(p=>p.Front))
        {
            int left=p.Count-(p.Pin>=0?Math.Min(p.Count,p.Item.Limit):0);
            if(Add(bag,p.Item,left)!=left) return Abort("背包没有足够空格保留常用物品。");
        }

        // Only the player's own surplus can spill back. A replan or a
        // preliminary deposit may have parked cargo in previously empty slots.
        static Dictionary<(uint Id,bool Hq),int> Totals(Stack?[] slots)=>slots.OfType<Stack>()
            .GroupBy(x=>(x.Id,x.Hq)).ToDictionary(g=>g.Key,g=>g.Sum(x=>x.Count));
        var bagLimit=Totals(before[bag]);
        if(originalBag!=null)
        {
            var initial=Totals(originalBag);
            foreach(var (kind,count) in bagLimit.ToArray())
                bagLimit[kind]=Math.Min(count,initial.GetValueOrDefault(kind));
        }
        int BagRoom(Stack x)
        {
            if(!bagLimit.TryGetValue((x.Id,x.Hq),out int limit) || limit==0)return 0;
            return Math.Max(0,limit-output[bag].OfType<Stack>().Where(y=>y.Id==x.Id && y.Hq==x.Hq).Sum(y=>y.Count));
        }

        // Don't evict a stack already in a full destination just because a
        // different stack of equal priority would appear earlier on the grid.
        var groups=items.GroupBy(x=>(x.Item.Id,x.Item.Hq))
            .Select(g=>{
                var item=g.First().Item;
                return (Rows:g,Sort:Order(item,settings,facts),Home:g.Any(x=>settings.Assigned(item.Group,x.Key)));
            })
            .OrderBy(x=>x.Sort.Group).ThenBy(x=>x.Sort.Theme).ThenByDescending(x=>x.Home)
            .ThenBy(x=>x.Sort).ThenByDescending(x=>Preferred(x.Rows.First().Item,settings))
            .Select(x=>x.Rows).ToArray();
        bool keepSpace=settings.KeepSpace && scope.Any(s=>s.Key is not ("bag" or "bird"));
        bool dedicatedBird=output.ContainsKey("bird") && settings.Routes.Any(p=>settings.Assigned(p.Key,"bird") &&
            settings.Active(p.Key));
        var layout=settings.StorageMode==StorageMode.Smart?new ShelfLayout(settings,scope,duplicates):null;
        // Automatic routes share the same category that the board displays.
        // IDs and grades remain separate when stacking and ordering the slots.
        (int Category,int Sub,uint Fallback) Family(Stack x)
        {
            if(layout!=null && x.Group>0 && settings.PrimaryOf(x.Group)=="auto")
                return (0,ShelfLayout.Section(settings,x.Group),0u);
            var f=facts?.Invoke(x.Id);
            return f is {Category:>0} ? (f.FamilyCategory,f.Category==58?0:f.Sub,0u) : (0,0,x.Id);
        }
        bool Reserved(Stack x)=>settings.Rules.ContainsKey(x.Id) || needs.ContainsKey(x.Id) || kitGoals.ContainsKey(x.Id);
        var existing=scope.ToDictionary(s=>s.Key,s=>s.Slots.OfType<Stack>().Where(x=>!x.Locked && !duplicates.Contains(x.Id)).ToLookup(Family));
        // Keep existing homes when concentrating would displace unrelated stock.
        // Only reserve a slot if the item can stay without wasting a partial stack.
        var flexible=scope.Where(s=>s.Key is not ("bag" or "bird") && !settings.Strict.Contains(s.Key)).ToArray();
        var freeBefore=flexible.ToDictionary(s=>s.Key,s=>s.Slots.Count(x=>x==null));
        var originals=items.ToLookup(x=>(x.Item.Id,x.Item.Hq));
        void PreferExisting(List<(Stack Item,int Count,string? Full)> rows)
        {
            if(flexible.Length==0 || settings.Exchanges)return;
            var retained=new Dictionary<(uint,bool),int>();
            var spare=new Dictionary<string,int>(freeBefore);
            foreach(var batch in rows.Where(r=>settings.PrimaryOf(r.Item.Group)=="auto" && settings.HomeFor(r.Item.Id)==null)
                .GroupBy(r=>Family(r.Item)).OrderByDescending(b=>b.Sum(r=>1+(r.Count-1)/r.Item.Limit)))
            {
                int demand=batch.Sum(r=>1+(r.Count-1)/r.Item.Limit);
                // Reuse existing slots plus real vacancies. Charge vacancies once,
                // and allow large families to consolidate into two or more stores.
                if(settings.StorageMode!=StorageMode.Minimal)
                {
                    string? seed=layout?.Preferred(batch.First().Item.Group);
                    var fit=flexible.Select(s=>{
                        int home=existing[s.Key][batch.Key].Count(x=>!duplicates.Contains(x.Id) &&
                            settings.PrimaryOf(x.Group)=="auto" && settings.HomeFor(x.Id)==null);
                        int available=Math.Min(spare[s.Key]+home,output[s.Key].Count(x=>x==null));
                        return (s.Key,Home:home,Available:available,
                            Assigned:output[s.Key].OfType<Stack>().Count(x=>!x.Locked && !duplicates.Contains(x.Id) && Family(x)==batch.Key));
                    }).Where(s=>s.Available>0).OrderByDescending(s=>Math.Min(demand,s.Available))
                      .ThenByDescending(s=>s.Assigned).ThenByDescending(s=>s.Home)
                      .ThenByDescending(s=>s.Key==seed).ToArray();
                    if(fit.Any(s=>s.Home+s.Assigned>0 || s.Key==seed && s.Available>=demand) &&
                        fit.Sum(s=>s.Available)>=demand)
                    {
                        int used=0;
                        var pending=batch.ToDictionary(r=>(r.Item.Id,r.Item.Hq),r=>r.Count);
                        foreach(var s in fit)
                        {
                            int slots=Math.Min(demand-used,s.Available);
                            if(slots==0)break;
                            int budget=slots;
                            foreach(var (item,amount,_) in batch.OrderByDescending(r=>
                                originals[(r.Item.Id,r.Item.Hq)].Any(x=>x.Key==s.Key)))
                            {
                                var id=(item.Id,item.Hq);
                                int wanted=(int)Math.Min(pending[id],(long)budget*item.Limit);
                                if(wanted<=0)continue;
                                int placed=Add(s.Key,item,wanted);
                                pending[id]-=placed;
                                if(placed>0)budget-=1+(placed-1)/item.Limit;
                                if(budget==0)break;
                            }
                            used+=slots-budget;
                            spare[s.Key]-=Math.Max(0,slots-budget-s.Home);
                        }
                        foreach(var (id,left) in pending)retained[id]=left;
                        continue;
                    }
                }
                foreach(var (item,count,_) in batch)
                {
                    var key=(item.Id,item.Hq);
                    var homes=originals[key].Where(x=>freeBefore.ContainsKey(x.Key))
                        .GroupBy(x=>x.Key).Select(g=>(Key:g.Key,Amount:g.Sum(x=>x.Item.Count)))
                        .OrderByDescending(g=>g.Amount).ThenBy(g=>g.Key,StringComparer.Ordinal);
                    int left=count;
                    foreach(var home in homes)
                    {
                        int want=Math.Min(left,home.Amount);
                        if(want<left)want=want/item.Limit*item.Limit;
                        if(want>0)left-=Add(home.Key,item,want);
                        if(left==0)break;
                    }
                    if(left!=count)retained[key]=left;
                }
            }
            for(int n=rows.Count-1;n>=0;n--)
            {
                var row=rows[n];
                if(!retained.TryGetValue((row.Item.Id,row.Item.Hq),out var left))continue;
                if(left==0)rows.RemoveAt(n);else rows[n]=(row.Item,left,row.Full);
            }
        }
        string? PlaceFamilies(List<(Stack Item,int Count,string? Full)> rows,bool away,bool remoteOnly=false)
        {
            if(rows.Count==0)return null;
            var planned=output.ToDictionary(s=>s.Key,s=>s.Value.OfType<Stack>().Where(x=>!x.Locked && !duplicates.Contains(x.Id)).ToLookup(Family));
            // Large families need uninterrupted capacity. A destination that
            // fits the family beats an original holder with only a few slots.
            var batches=rows.GroupBy(r=>(Key:Family(r.Item),r.Full,
                    Limit:settings.AvoidStores.GetValueOrDefault(settings.RouteOwner(r.Item.Group)),
                    Handy:!away && keepSpace && settings.Handy.Contains(r.Item.Id)))
                .Select(g=>(Rows:g,Slots:g.Sum(r=>1+(r.Count-1)/r.Item.Limit)))
                .OrderByDescending(b=>b.Rows.Key.Limit?.Count??0).ThenBy(b=>b.Rows.Key.Handy).ThenByDescending(b=>b.Slots);
            foreach(var (batch,slots) in batches)
            {
                var family=batch.Key.Key;
                var group=batch.First().Item.Group;
                string? seed=away?null:layout?.Preferred(group);
                bool keepLocal=!keepSpace && !away && !batch.Any(r=>Reserved(r.Item));
                var candidates=scope.Where(s=>s.Key==bag?!away && !remoteOnly && transit==null:!settings.Strict.Contains(s.Key) ||
                        away && batch.All(r=>settings.Assigned(r.Item.Group,s.Key)))
                    .Where(s=>batch.Key.Limit?.Contains(s.Key)!=true)
                    .Select(s=>(s.Key,Free:output[s.Key].Count(x=>x==null),
                        Assigned:planned[s.Key][family].Count(),Home:existing[s.Key][family].Count(),
                        Related:s.Slots.Any(x=>x?.Group==group)))
                    .OrderBy(s=>s.Key==batch.Key.Full?4:
                        s.Key=="bird" && !away && dedicatedBird?3:
                        s.Key==bag && !(keepLocal && s.Home>0)?2:
                        s.Key=="bird" && !away && keepSpace?1:
                        s.Key=="bird" && away && s.Home==0?1:0)
                    .ThenByDescending(s=>Math.Min(s.Free,slots))
                    .ThenByDescending(s=>s.Assigned).ThenByDescending(s=>s.Home)
                    .ThenByDescending(s=>s.Key==seed)
                    .ThenByDescending(s=>s.Related).Select(s=>s.Key).ToArray();
                foreach(var (item,amount,_) in batch)
                {
                    int left=amount;
                    foreach(var k in candidates)
                    {
                        int placed=Add(k,item,k==bag?Math.Min(left,BagRoom(item)):left);
                        if(placed>0 && k==bag && Reserved(item))
                            notes.Add($"{name(item.Id)} {item.Grade} 多出 {placed} 个，其他仓库无可用空间，留在背包。");
                        if(placed>0 && k=="bird" && dedicatedBird)
                            notes.Add($"{name(item.Id)} 其余仓库已满，借用鸟包放置 {placed} 个。");
                        left-=placed;
                        if(left==0)break;
                    }
                    if(left==0)continue;
                    block=CapacityBlock.Describe(item,left,settings,before,output,transit!=null,remoteOnly,BagRoom(item));
                    if(batch.Key.Limit!=null)return $"「{name(item.Id)}」排除指定仓库后空间不足，请增加其他仓位或恢复接收该分类。";
                    if(left>0 && !away && transit==null && left>BagRoom(item))
                        return $"「{name(item.Id)}」{item.Grade} 有 {left} 个无仓位。背包只留原有余量，不从其他仓库取回杂物。请腾出仓位或调整去向。";
                    if(left>0)return away?$"「{name(item.Id)}」设为不放入背包，仍有 {left} 个没有可用仓位。背包只留原有余量，不能取回其他物品腾位。请勾选更多仓库或检查「只收指定组」。":
                        $"{name(item.Id)} 无处放置，请放宽“只收指定组”或扩大范围。";
                }
            }
            return null;
        }

        // Reserve preferred destinations before any fallback can consume them.
        // Credit same-grade stacks already there, even if the store is full.
        var vacancies=scope.ToDictionary(s=>s.Key,s=>s.Slots.Count(x=>x==null));
        var routing=new DestinationOrder(settings,before,output,facts,skipBag:transit!=null);
        foreach(var g in groups)routing.Request(g.First().Item,remaining[g.Key]);
        var awayRows=new List<(Stack Item,int Count,string? Full)>();
        var awayGroups=groups.Where(g=>settings.NoBag.Contains(g.Key.Id)).ToArray();
        foreach(var g in awayGroups)
        {
            var item=g.First().Item;
            if(!settings.NoBagTargets.TryGetValue(item.Id,out var target))continue;
            if(!output.ContainsKey(target) || target==bag || !settings.Accepts(item,target,facts?.Invoke(item.Id)))
            {
                notes.Add($"{name(item.Id)} 首选仓库未参与或只收其他分类，本次自动分配。");
                continue;
            }
            int home=g.Count(x=>x.Key==target);
            int amount=Math.Min(remaining[g.Key],(home+vacancies[target])*item.Limit);
            int placed=Add(target,item,amount);
            vacancies[target]+=home-(placed==0?0:1+(placed-1)/item.Limit);
            remaining[g.Key]-=placed;
        }
        // "Never keep in bag" restricts a destination. It does not promote
        // an automatic recommendation above a player's assigned group.
        // First give all manually assigned surplus a chance, even when it
        // starts in the bag. A hard capacity conflict may release those
        // claims once, but must not pull other inventory back into the bag.
        bool claimedBag=false;
        if(layout!=null && awayGroups.Length>0)
        {
            void Claim(Stack item,string key)
            {
                var kind=(item.Id,item.Hq);
                int room=transit!=null || settings.NoBag.Contains(item.Id)?0:BagRoom(item);
                int amount=remaining[kind]-(deferBagClaims?room:0);
                if(amount<=0)return;
                int placed=Add(key,item,amount);
                remaining[kind]-=placed;
                if(placed>0 && remaining[kind]<room)claimedBag=true;
            }
            foreach(var g in groups.Where(g=>settings.ItemHomes.ContainsKey(g.Key.Id)))
            {
                var item=g.First().Item;
                string key=settings.ItemHomes[item.Id];
                if(key!=bag && output.ContainsKey(key) && settings.Accepts(item,key))Claim(item,key);
            }
            foreach(var g in groups.Where(g=>settings.ManualRoute(g.First().Item.Group))
                .OrderByDescending(g=>settings.Reserves(g.First().Item.Group)))
            {
                var item=g.First().Item;
                if(remaining[g.Key]==0)continue;
                foreach(string key in routing.For(item))
                {
                    if(key==bag && !settings.NoBag.Contains(item.Id) && !Reserved(item))break;
                    if(key==bag || !output.ContainsKey(key))continue;
                    Claim(item,key);
                    if(remaining[g.Key]==0)break;
                }
            }
        }
        foreach(var g in awayGroups)
        {
            var item=g.First().Item;
            int left=remaining[g.Key];
            if(left==0)continue;
            string? preferred=settings.NoBagTargets.GetValueOrDefault(item.Id);
            foreach(var target in routing.For(item))
            {
                if(target==bag || target==preferred || !output.ContainsKey(target))continue;
                left-=Add(target,item,left);
                if(left==0)break;
            }
            if(left>0)awayRows.Add((item,left,preferred));
            remaining[g.Key]=0;
        }
        // Discard speculative placements. A blocked destination doesn't
        // invalidate independent merges into existing stacks.
        Plan CapacityFallback(string error)
        {
            if(claimedBag && !deferBagClaims)
                return BuildCore(scope,settings,name,facts,originalBag,recipes,depositKept,transit,true);
            if(transit!=null || depositKept is {Count:>0} || originalBag!=null &&
               Totals(before[bag]).Any(p=>p.Value>bagLimit.GetValueOrDefault(p.Key)))return Abort(error);
            var picks=items.Where(p=>!p.Item.Unique && p.Item.Limit>p.Item.Count)
                .GroupBy(p=>new MergeKey(p.Item.Id,p.Item.Hq))
                .Where(g=>g.Count()>1 && g.Sum(p=>(long)p.Item.Count)<=(long)(g.Count()-1)*g.First().Item.Limit)
                .ToDictionary(g=>g.Key,_=>MergePlanner.Auto);
            if(picks.Count==0)return Abort(error);
            var partial=MergePlanner.Build(scope,picks,settings,supplies,[],name);
            if(partial.Merge is not {Targets.Count:>0} done)return Abort(error);
            var packed=BagOnly(partial.Result[bag],settings,facts);
            if(packed.Warnings.Count!=0)return Abort(error);
            partial.Result[bag]=packed.Result[bag];
            foreach(var s in scope.Where(s=>s.Key!=bag))
                partial.Result[s.Key]=Pack(s.Key,partial.Result[s.Key],settings,facts,null);
            string warning=$"部分整理 · 可合并 {done.Targets.Count} 项，省 {done.Savings.Values.Sum()} 格。仅合堆并排列仓内顺序，其他跨仓分配暂缓。"+error;
            return new(partial.Result,[warning]){WarehouseSort=true,PartialSort=true,
                BagKeeps=protectedStacks.Select(p=>(p.Item.Id,p.Item.Hq)).ToHashSet()};
        }
        if(PlaceFamilies(awayRows,true) is {} awayError)return CapacityFallback(awayError);
        foreach(var g in awayGroups)
        {
            var item=g.First().Item;
            if(!settings.NoBagTargets.TryGetValue(item.Id,out var key) || key==bag ||
                !output.ContainsKey(key) || !settings.Accepts(item,key,facts?.Invoke(item.Id)))continue;
            foreach(var s in scope.Where(s=>s.Key!=key))
            {
                int n=output[s.Key].OfType<Stack>().Where(x=>!x.Locked && x.Id==item.Id && x.Hq==item.Hq).Sum(x=>x.Count);
                if(n>0)notes.Add($"{name(item.Id)} {item.Grade} · {scope.First(t=>t.Key==key).Name} 目标已满，转存 {s.Name} ×{n}。");
            }
        }

        string? Allocate(Dictionary<(uint Id,bool Hq),int> stock,bool remoteOnly=false)
        {
            // A correction applies only to the surplus. Keep quantities, pins,
            // crafting minimums and explicit one-time deposits are already protected.
            foreach(var g in groups.Where(g=>settings.ItemHomes.ContainsKey(g.Key.Id)))
            {
                var item=g.First().Item;
                var key=settings.ItemHomes[item.Id];
                int left=stock.GetValueOrDefault(g.Key);
                if(left==0)continue;
                if(!output.ContainsKey(key) || key=="bag" || !settings.Accepts(item,key))
                {notes.Add($"{name(item.Id)} 单品首选未参与，本次按分类分配。");continue;}
                stock[g.Key]-=Add(key,item,left);
                if(stock[g.Key]>0)notes.Add($"{name(item.Id)} 单品首选已满，余下 {stock[g.Key]} 个按分类分配。");
            }
            // Honor every explicit category destination before placing overflow.
            // Preserve explicit reservations, then give manual routes first
            // claim in smart mode. A recommendation may sort earlier in the UI.
            var spill=new List<(Stack Item,int Count,string? Full)>();
            // If the last assignment was cleared, a dedicated warehouse should
            // not be emptied into the other stores. Retain only its own stock,
            // after explicit withdrawals, and never offer its spare slots.
            var unassignedStrict=scope.Where(s=>ShelfLayout.UnassignedStrict(settings,s.Key)).Select(s=>s.Key).ToHashSet();
            foreach(var g in groups.OrderByDescending(g=>settings.Reserves(g.First().Item.Group))
                .ThenByDescending(g=>layout!=null && settings.ManualRoute(g.First().Item.Group)))
            {
                int left=stock.GetValueOrDefault(g.Key);
                if(left==0)continue;
                var item=g.First().Item;
                bool attempted=false;
                foreach(var target in routing.For(item))
                {
                    if(!output.ContainsKey(target) || Reserved(item) && target==bag)continue;
                    attempted=true;
                    left-=Add(target,item,left);
                    if(left==0)break;
                }
                if(left>0 && unassignedStrict.Count>0 && settings.PrimaryOf(item.Group)=="auto" && settings.HomeFor(item.Id)==null)
                    foreach(var held in g.Where(x=>unassignedStrict.Contains(x.Key) && !settings.Avoids(item.Group,x.Key)).GroupBy(x=>x.Key))
                    {
                        left-=Add(held.Key,item,Math.Min(left,held.Sum(x=>x.Item.Count)));
                        if(left==0)break;
                    }
                if(left==0)continue;
                if(attempted)notes.Add($"{name(item.Id)} 目标已满，另放 {left} 个。");
                spill.Add((item,left,null));
            }
            // Place restricted stock before reserving flexible stock at its old
            // locations. A full warehouse may need to free space for an exchange.
            if(settings.AvoidStores.Count>0)
            {
                var restricted=spill.Where(r=>settings.AvoidStores.ContainsKey(settings.RouteOwner(r.Item.Group))).ToList();
                if(PlaceFamilies(restricted,false,remoteOnly) is {} why)return why;
                spill.RemoveAll(r=>settings.AvoidStores.ContainsKey(settings.RouteOwner(r.Item.Group)));
            }
            PreferExisting(spill);
            return PlaceFamilies(spill,false,remoteOnly);
        }

        // First try the normal family layout. If an outgoing stack took the
        // last slot of another item, give warehouse stock first claim on space
        // and send only the surplus that fits. No real moves are issued here.
        var deferred=new Dictionary<(uint Id,bool Hq),int>();
        if(transit==null)
        {
            foreach(var g in groups)
            {
                var item=g.First().Item;
                if(remaining[g.Key]==0 || settings.Avoids(item.Group,bag))continue;
                int amount=Math.Min(remaining[g.Key],BagRoom(item));
                if(amount>0)deferred[g.Key]=amount;
            }
        }
        var checkpoint=deferred.Count>0?output.ToDictionary(p=>p.Key,p=>p.Value.ToArray()):null;
        int priorNotes=notes.Count;
        if(Allocate(new(remaining)) is {} error)
        {
            if(checkpoint==null)return CapacityFallback(error);
            output=checkpoint;block=null;
            notes.RemoveRange(priorNotes,notes.Count-priorNotes);
            foreach(var (kind,amount) in deferred)remaining[kind]-=amount;
            if((Allocate(remaining,true)??Allocate(deferred)) is {} reason)return CapacityFallback(reason);
        }
        if(keepSpace && settings.Handy.Count>0)
        {
            // A category may already have filled its retainer. Exchange only
            // whole, unprotected stacks in flexible stores, before packing.
            bool Free(Stack x)=>!x.Locked && !x.Unique && !settings.NoBag.Contains(x.Id) && !settings.Rules.ContainsKey(x.Id)
                && !needs.ContainsKey(x.Id) && !kitGoals.ContainsKey(x.Id) && !settings.ItemGroups.ContainsKey(x.Id) && !settings.ItemHomes.ContainsKey(x.Id);
            var options=output.Where(e=>e.Key is not ("bag" or "bird") && !settings.Strict.Contains(e.Key))
                .SelectMany(e=>Enumerable.Range(0,e.Value.Length).Where(i=>e.Value[i] is {} x &&
                    Free(x) && settings.Handy.Contains(x.Id) &&
                    !settings.ManualRoute(x.Group) && !settings.Supplements(x,facts?.Invoke(x.Id)).Contains(e.Key))
                    .Select(i=>(Key:e.Key,Index:i))).ToList();
            foreach(string key in new[]{"bag","bird"})
            {
                if(!output.TryGetValue(key,out var slots) || settings.Strict.Contains(key))continue;
                for(int i=0;i<slots.Length && options.Count>0;i++)
                {
                    if(slots[i] is not {} cold || !Free(cold) || settings.Handy.Contains(cold.Id) ||
                       settings.Assigned(cold.Group,key) || settings.Supplements(cold,facts?.Invoke(cold.Id)).Contains(key))continue;
                    bool CanSwap((string Key,int Index) o)=>!settings.Avoids(cold.Group,o.Key) &&
                        output[o.Key][o.Index] is {} candidate && !settings.Avoids(candidate.Group,key) &&
                        (key!=bag || candidate.Count<=BagRoom(candidate));
                    int at=options.FindIndex(o=>settings.Assigned(cold.Group,o.Key) && CanSwap(o));
                    if(at<0)at=options.FindIndex(CanSwap);
                    if(at<0)continue;
                    var (other,j)=options[at];options.RemoveAt(at);
                    (slots[i],output[other][j])=(output[other][j],slots[i]);
                }
            }
        }
        var homes=layout?.Concentrate(output,duplicates,facts,dedicatedBird);
        // Two full retainers need two real transit slots for a reciprocal move.
        // The original plan is still usable when the extra exchanges are unsafe.
        if(homes!=null && settings.ExchangeAutomaticGroups && flexible.Length>1 &&
            before[bag].Count(x=>x==null)>=2 && (transit!=null || output[bag].Count(x=>x==null)>=2))
            RetainerExchange.Consolidate(settings,output,flexible,homes,duplicates,facts,Reserved);
        var pins=protectedStacks.Where(p=>p.Pin>=0).Select(p=>p.Pin).ToHashSet();
        foreach(var store in scope)
            output[store.Key]=Pack(store.Key,output[store.Key],settings,facts,store.Key==bag?pins:null,homes);
        if(transit!=null)output[bag]=transit.Restored();
        return new(output,notes){Transit=transit,WarehouseSort=true,AutoHomes=homes,
            BagKeeps=protectedStacks.Select(p=>(p.Item.Id,p.Item.Hq)).ToHashSet()};
    }

    // Keep the bag as a verification snapshot. Neither it nor another warehouse
    // is available as a destination or as temporary space in this mode.
    internal static Plan RetainerOnly(Store bag,Store retainer,Options settings,Func<uint,ItemFacts> facts)
    {
        if(bag.Key!="bag" || retainer.Key is "bag" or "bird" or "auto")
            throw new ArgumentException("请选择已读取的雇员。");
        return new(new(){{"bag",bag.Slots},{retainer.Key,Pack(retainer.Key,retainer.Slots,settings,facts,null)}},[]);
    }

    // Only permute existing stacks. Quantity and refill preferences belong to cross-store planning.
    internal static Plan BagOnly(Stack?[] slots,Options settings,Func<uint,ItemFacts>? facts=null)
    {
        var work=slots.ToArray();
        var pinned=new HashSet<int>();
        foreach(var (id,r) in settings.Rules)
        {
            int target=r.Pin;
            if(target<0)continue;
            var source=Enumerable.Range(0,work.Length)
                .Where(i=>work[i] is {Locked:false} x && x.Id==id &&
                    (r.Amount==0 || (x.Hq ? r.Quality!=Quality.NqOnly : r.Quality!=Quality.HqOnly)))
                .OrderByDescending(i=>r.Quality==Quality.Any || work[i]!.Hq==(r.Quality is Quality.HqOnly or Quality.HqFirst))
                .ThenByDescending(i=>i==target).ThenByDescending(i=>work[i]!.Count).FirstOrDefault(-1);
            if(source<0)continue;
            if(target>=work.Length || work[target]?.Locked==true || !pinned.Add(target))
                return new(new(){{"bag",slots}},[$"预览未应用，背包第 {target+1} 格固定位置冲突。"]);
            (work[source],work[target])=(work[target],work[source]);
        }
        return new(new(){{"bag",Pack("bag",work,settings,facts,pinned)}},[]);
    }

    // Warehouse membership and slot position are independent. Work in display
    // order, moving whole stacks only. An explicit pin anchors just its first stack.
    internal static Stack?[] Pack(string key,Stack?[] slots,Options settings,Func<uint,ItemFacts>? facts,HashSet<int>? pinned,
        IReadOnlyDictionary<int,string>? homes=null)
    {
        var result=new Stack?[slots.Length];
        var loose=new List<Stack>();
        for(int i=0;i<slots.Length;i++)
        {
            if(slots[i] is not {} item)continue;
            if(item.Locked || pinned?.Contains(i)==true)result[i]=item;
            else loose.Add(item);
        }
        bool bag=key=="bag";
        var front=bag?settings.Rules.Where(p=>p.Value.Front).Select(p=>p.Key).ToList():null;
        bool supplements=!bag && key!="bird" && facts!=null &&
            settings.Classes.Any(p=>p.Key>=1000 && p.Value.AfterPreset && settings.Active(p.Key));
        // Pack by the row in this retainer, then by the original subtype.
        // Dragging an automatic parent must move all of its inherited leaves.
        (int Tier,int Row) Placement(Stack x)
        {
            if(bag)return (0,0);
            if(key=="bird")return (settings.Assigned(x.Group,key)?0:1,0);
            int group=x.Group;
            if(supplements && !settings.Assigned(group,key) && !settings.Avoids(group,key) && settings.HomeFor(x.Id)!=key)
                group=settings.SupplementGroups(x,facts!(x.Id)).FirstOrDefault(g=>settings.Assigned(g,key),group);
            if(group==0)return (5,0);
            int section=ShelfLayout.Section(settings,group);
            bool here=settings.Assigned(group,key);
            // Assigned leaves have a draggable position of their own. The
            // automatic list only exposes a row for the aggregate section.
            int rank=settings.PlacementRank(key,here?group:section);
            if(settings.ManualRoute(group))return (here?0:4,rank);
            if(homes!=null && homes.TryGetValue(section,out var home))here=home==key;
            // A temporarily displaced recommendation comes after this
            // retainer's own rows. A small incoming group should not push
            // a whole page of already arranged stock down by one slot.
            if(settings.Recommended(group))return (here?(settings.Assigned(group,key)?1:2):4,rank);
            return (here || homes==null || !homes.ContainsKey(section)?3:4,rank);
        }
        // Repack only after allocation, including overflow and duplicate UNIQUE
        // copies. A shared route must not interleave coffers and exchange tokens.
        var ordered=loose.OrderBy(x=>Rank(front?.IndexOf(x.Id)??-1))
            .ThenBy(Placement)
            .ThenBy(x=>Order(x,settings,facts,key))
            .ThenByDescending(x=>Preferred(x,settings))
            .ThenByDescending(x=>x.Count);
        int next=0;
        foreach(var item in ordered)
        {
            while(result[next]!=null)next++;
            result[next++]=item;
        }
        return result;
    }
}
