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
    internal string? HomeFor(uint id)=>NoBag.Contains(id)?NoBagTargets.GetValueOrDefault(id):ItemHomes.GetValueOrDefault(id);
    internal void PreferItem(uint id,string? target)
    {
        ItemHomes.Remove(id);
        NoBagTargets.Remove(id);
        if(string.IsNullOrWhiteSpace(target) || target is "auto" or "bag")return;
        if(NoBag.Contains(id))NoBagTargets[id]=target;
        else ItemHomes[id]=target;
    }
    internal bool Accepts(Stack item,string key)=>!Strict.Contains(key) || Assigned(item.Group,key) ||
        !NoBag.Contains(item.Id) && ItemHomes.GetValueOrDefault(item.Id)==key;
    // Keep the v1 primary route. Secondary destinations are ordered and optional.
    public Dictionary<int,List<string>> Overflow {get;set;}=new();
    public Dictionary<int,RouteMode> RouteModes {get;set;}=new();
    public bool OpenOnLogin {get;set;}=true;
    public bool FastSort {get;set;}
    public int BatchWidth {get;set;}=3;
    public bool AutoRecover {get;set;}=true;
    public bool QuickByDefault {get;set;}
    public bool WalkToBell {get;set;}=true;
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
        Classes[group].FollowParent=true;
        Classes[group].ReserveSpace=false;
        Routes.Remove(group);Overflow.Remove(group);RouteModes.Remove(group);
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
        if(explicitEdit && Classes.TryGetValue(group,out var rule) && rule.FollowParent)
        {
            var mode=ModeOf(group);
            rule.FollowParent=false;
            if(ordered.Count>1)RouteModes[group]=mode;
        }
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
        Overflow??=new();RouteModes??=new();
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
