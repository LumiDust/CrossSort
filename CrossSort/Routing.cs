namespace CrossSort;

public enum RouteMode { InOrder, Together, FewMoves }
public enum StorageMode { Smart, Together, Minimal }

public sealed partial class Options
{
    // The mode only supplies defaults for unassigned stock. Never translate it
    // into permanent class destinations, not even the first time a roster loads.
    public StorageMode StorageMode {get;set;}
    public Dictionary<uint,string> ItemHomes {get;set;}=[];
    public bool? AllowExchanges {get;set;}
    public bool SuggestPreferences {get;set;}=true;
    internal bool Exchanges=>AllowExchanges??StorageMode==StorageMode.Together;
    internal bool ExchangeAutomaticGroups=>StorageMode==StorageMode.Smart && AllowExchanges!=false;
    internal string? HomeFor(uint id)=>NoBag.Contains(id)?NoBagTargets.GetValueOrDefault(id):ItemHomes.GetValueOrDefault(id);
    internal void PreferItem(uint id,string? target)
    {
        ItemHomes.Remove(id);
        NoBagTargets.Remove(id);
        if(string.IsNullOrWhiteSpace(target) || target is "auto" or "bag")return;
        if(NoBag.Contains(id))NoBagTargets[id]=target;
        else ItemHomes[id]=target;
    }
    // Removing a suggested category must also keep automatic placement from
    // immediately putting it back. Independent children keep their own policy.
    public Dictionary<int,HashSet<string>> AvoidStores {get;set;}=[];
    // Key = an applied suggestion, value = whether this class used to inherit.
    // A manual destination is never marked, including in older profiles.
    public Dictionary<int,bool> RecommendedRoutes {get;set;}=[];
    internal bool Recommended(int group)=>RecommendedRoutes.ContainsKey(RouteOwner(group));
    internal bool ManualRoute(int group)=>HasOverflow(group) || PrimaryOf(group)!="auto" && !Recommended(group);
    internal void ClearRecommendations(string? onlyStore=null)
    {
        foreach(var (id,follow) in RecommendedRoutes.ToArray())
        {
            if(!Classes.ContainsKey(id) || onlyStore!=null && PrimaryOf(id)!=onlyStore)continue;
            if(follow && ParentOf(id)!=0)FollowRoute(id);
            else SetDestinations(id,[]);
        }
        if(onlyStore==null)RecommendedRoutes.Clear();
    }
    internal bool Avoids(int group,string key)=>AvoidStores.Count>0 &&
        AvoidStores.TryGetValue(RouteOwner(group),out var keys) && keys.Contains(key);
    internal void AllowStore(int group,string key)
    {
        if(AvoidStores.TryGetValue(group,out var keys) && keys.Remove(key) && keys.Count==0)
            AvoidStores.Remove(group);
    }
    internal void RemoveFromStore(int group,string key)
    {
        if(!Classes.ContainsKey(group) || string.IsNullOrWhiteSpace(key) || key=="auto" || Avoids(group,key))return;
        // Excluding one store must not pin a recommendation in a different one.
        // The exclusion is now an independent policy, even for an inherited child.
        bool keepRecommendation=Recommended(group) && PrimaryOf(group)!=key;
        SetDestinations(group,Destinations(group).Where(k=>k!=key));
        if(keepRecommendation)RecommendedRoutes[group]=false;
        if(!AvoidStores.TryGetValue(group,out var keys))AvoidStores[group]=keys=[];
        keys.Add(key);
    }
    internal bool Accepts(Stack item,string key,ItemFacts? facts=null)=>!NoBag.Contains(item.Id) && ItemHomes.GetValueOrDefault(item.Id)==key ||
        (!Avoids(item.Group,key) || NoBagTargets.GetValueOrDefault(item.Id)==key) &&
        (!Strict.Contains(key) || Assigned(item.Group,key) || Supplements(item,facts).Contains(key));
    // Keep the v1 primary route. Secondary destinations are ordered and optional.
    public Dictionary<int,List<string>> Overflow {get;set;}=new();
    public Dictionary<int,RouteMode> RouteModes {get;set;}=new();
    public bool OpenOnLogin {get;set;}=true;
    public bool FastSort {get;set;}
    public int BatchWidth {get;set;}=3;
    public bool AutoRecover {get;set;}=true;
    public bool QuickByDefault {get;set;}
    public bool WalkToBell {get;set;}=true;
    public bool TravelToBell {get;set;}
    public uint BellDestination {get;set;}
    public bool BellShortcuts {get;set;}=true;

    internal int RouteOwner(int group)
    {
        for(int i=1;i<MaxDepth && Classes.TryGetValue(group,out var r) && r.FollowParent && r.Parent!=0;i++)
            group=r.Parent;
        return group;
    }
    internal string PrimaryOf(int group)=>Routes.GetValueOrDefault(RouteOwner(group),"auto");
    internal bool HasOverflow(int group)=>Overflow.ContainsKey(RouteOwner(group));
    internal bool Reserves(int group)=>Classes.GetValueOrDefault(RouteOwner(group))?.ReserveSpace==true && PrimaryOf(group)!="auto";
    internal RouteMode ModeOf(int group)=>RouteModes.GetValueOrDefault(RouteOwner(group));
    internal void FollowRoute(int group)
    {
        if(ParentOf(group)==0)return;
        RecommendedRoutes.Remove(group);
        Classes[group].FollowParent=true;
        Classes[group].ReserveSpace=false;
        Routes.Remove(group);Overflow.Remove(group);RouteModes.Remove(group);AvoidStores.Remove(group);
    }
    internal void DetachRoute(int group)
    {
        if(RouteOwner(group)!=group)SetDestinations(group,Destinations(group));
    }
    internal IEnumerable<string> Destinations(int group)
    {
        group=RouteOwner(group);
        if(!Routes.TryGetValue(group,out var primary) || primary=="auto")yield break;
        yield return primary;
        if(!Overflow.TryGetValue(group,out var extra))yield break;
        foreach(var key in extra)yield return key;
    }

    internal bool Assigned(int group,string key)
    {
        group=RouteOwner(group);
        return Routes.GetValueOrDefault(group)==key || Overflow.TryGetValue(group,out var extra) && extra.Contains(key);
    }

    internal void SetDestinations(int group,IEnumerable<string> keys,bool explicitEdit=true)
    {
        var ordered=keys.Where(k=>!string.IsNullOrWhiteSpace(k) && k!="auto").Distinct().ToList();
        if(explicitEdit)RecommendedRoutes.Remove(group);
        if(explicitEdit && Classes.TryGetValue(group,out var rule) && rule.FollowParent)
        {
            var mode=ModeOf(group);
            if(AvoidStores.TryGetValue(RouteOwner(group),out var inherited))AvoidStores[group]=[..inherited];
            rule.FollowParent=false;
            if(ordered.Count>1)RouteModes[group]=mode;
        }
        foreach(var key in ordered)AllowStore(group,key);
        Routes[group]=ordered.FirstOrDefault()??"auto";
        if(ordered.Count==0 && Classes.TryGetValue(group,out var owner))owner.ReserveSpace=false;
        if(ordered.Count<=1){Overflow.Remove(group);RouteModes.Remove(group);}
        else Overflow[group]=ordered[1..];
    }

    internal void AssignDepot(int group,string key)
    {
        if(Classes[group].FollowParent)SetDestinations(group,[key]);
        else SetPrimary(group,key);
    }
    internal void SetPrimary(int group,string key)
    {
        if(key=="auto"){SetDestinations(group,[]);return;}
        var current=Destinations(group).ToList();
        if(!current.Remove(key) && current.Count>0)current.RemoveAt(0);
        SetDestinations(group,current.Prepend(key));
    }
    internal void NormalizeRouting()
    {
        if(!Enum.IsDefined(StorageMode))StorageMode=StorageMode.Smart;
        ItemHomes??=[];
        foreach(var (id,dest) in ItemHomes.ToArray())
            if(id==0 || NoBag.Contains(id) || string.IsNullOrWhiteSpace(dest) || dest is "bag" or "auto")ItemHomes.Remove(id);
        Overflow??=new();RouteModes??=new();AvoidStores??=[];RecommendedRoutes??=[];
        foreach(int id in RecommendedRoutes.Keys.ToArray())
            if(!Classes.ContainsKey(id) || RouteOwner(id)!=id || PrimaryOf(id)=="auto" || HasOverflow(id))
                RecommendedRoutes.Remove(id);
        // Retire only destinations generated by old analyses, never manual picks.
        ClearRecommendations("bag");
        foreach(var (id,keys) in AvoidStores.ToArray())
        {
            if(!Classes.ContainsKey(id) || keys==null){AvoidStores.Remove(id);continue;}
            keys.RemoveWhere(k=>string.IsNullOrWhiteSpace(k) || k=="auto" || Assigned(id,k));
            if(keys.Count==0)AvoidStores.Remove(id);
        }
        foreach(int group in Priority)
            if(Classes[group].FollowParent)FollowRoute(group);
        if(BatchWidth is <1 or >5)BatchWidth=3;
        foreach(var group in Overflow.Keys.ToArray())
        {
            if(!Priority.Contains(group) || Overflow[group]==null)Overflow.Remove(group);
            else SetDestinations(group,Destinations(group));
        }
        foreach(var g in RouteModes.Keys.ToArray())
            if(!Overflow.ContainsKey(g) || !Enum.IsDefined(RouteModes[g]))RouteModes.Remove(g);
    }
}

// Both planners rank only the explicitly chosen destinations. Capacity, pins,
// one-off deposits and strict-store checks remain the caller's responsibility.
internal sealed class DestinationOrder(Options rules,Dictionary<string,Stack?[]> original,
    Dictionary<string,Stack?[]> output,Func<uint,ItemFacts>? facts,bool skipBag=false)
{
    private readonly Dictionary<(int Group,int Category,int Sub,uint Id),int> demand=[];
    private readonly Dictionary<(int Group,int Category,int Sub,uint Id),string[]> ranked=[];
    private (int Group,int Category,int Sub,uint Id) Key(Stack item)
    {
        var f=facts?.Invoke(item.Id);
        // Inherited subgroups share a single capacity reservation. A child
        // with its own destinations intentionally starts a separate one.
        int owner=rules.RouteOwner(item.Group);
        return f is {Category:>0}?(owner,f.FamilyCategory,f.Category==58?0:f.Sub,0u):(owner,0,0,item.Id);
    }

    internal void Request(Stack item,int count)
    {
        if(count<=0 || rules.ModeOf(item.Group)!=RouteMode.Together)return;
        var key=Key(item);
        demand[key]=demand.GetValueOrDefault(key)+1+(count-1)/item.Limit;
    }

    internal IEnumerable<string> For(Stack item)
    {
        var extra=rules.Supplements(item,facts?.Invoke(item.Id)).Where(k=>!skipBag || k!="bag");
        return Primary(item).Concat(extra).Distinct();
    }
    private IEnumerable<string> Primary(Stack item)
    {
        var order=rules.Destinations(item.Group);
        if(skipBag)order=order.Where(k=>k!="bag");
        var mode=rules.ModeOf(item.Group);
        if(mode==RouteMode.InOrder || !rules.HasOverflow(item.Group))return order;
        // A bag destination is explicit. Never promote it over a warehouse.
        if(order.Contains("bag"))return order;
        var selected=order.Where(output.ContainsKey);
        if(mode==RouteMode.FewMoves)
            return selected.OrderByDescending(k=>original[k].OfType<Stack>()
                .Where(x=>!x.Locked && Transfer.SameKind(x,item)).Sum(x=>x.Count));
        var key=Key(item);
        if(!ranked.TryGetValue(key,out var targets))
        {
            int slots=demand.GetValueOrDefault(key);
            targets=selected.OrderByDescending(k=>Math.Min(slots,output[k].Count(x=>x==null)))
                .ThenByDescending(k=>original[k].OfType<Stack>().Count(x=>rules.RouteOwner(x.Group)==key.Group && Key(x)==key))
                .ToArray();
            ranked[key]=targets;
        }
        return targets;
    }
}
