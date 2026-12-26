namespace CrossSort;

public enum RouteMode { InOrder, Together, FewMoves }

public sealed partial class Options
{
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

    internal IEnumerable<string> Destinations(int group)
    {
        if(!Routes.TryGetValue(group,out var primary) || primary=="auto")yield break;
        yield return primary;
        if(!Overflow.TryGetValue(group,out var extra))yield break;
        foreach(var key in extra)yield return key;
    }

    internal bool Assigned(int group,string key)=>Routes.GetValueOrDefault(group)==key ||
        Overflow.TryGetValue(group,out var extra) && extra.Contains(key);

    internal void SetDestinations(int group,IEnumerable<string> keys)
    {
        var ordered=keys.Where(k=>!string.IsNullOrWhiteSpace(k) && k!="auto").Distinct().ToList();
        Routes[group]=ordered.FirstOrDefault()??"auto";
        if(ordered.Count<=1){Overflow.Remove(group);RouteModes.Remove(group);}
        else Overflow[group]=ordered[1..];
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
        Overflow??=new();RouteModes??=new();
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
    Dictionary<string,Stack?[]> output,Func<uint,ItemFacts>? facts)
{
    private readonly Dictionary<(int Group,int Category,int Sub,uint Id),int> demand=[];
    private readonly Dictionary<(int Group,int Category,int Sub,uint Id),string[]> ranked=[];
    private (int Group,int Category,int Sub,uint Id) Key(Stack item)
    {
        var f=facts?.Invoke(item.Id);
        return f is {Category:>0}?(item.Group,f.Category,f.Category==58?0:f.Sub,0u):(item.Group,0,0,item.Id);
    }

    internal void Request(Stack item,int count)
    {
        if(count<=0 || rules.RouteModes.GetValueOrDefault(item.Group)!=RouteMode.Together)return;
        var key=Key(item);
        demand[key]=demand.GetValueOrDefault(key)+1+(count-1)/item.Limit;
    }

    internal IEnumerable<string> For(Stack item)
    {
        var order=rules.Destinations(item.Group);
        var mode=rules.RouteModes.GetValueOrDefault(item.Group);
        if(mode==RouteMode.InOrder || !rules.Overflow.ContainsKey(item.Group))return order;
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
                .ThenByDescending(k=>original[k].OfType<Stack>().Count(x=>x.Group==item.Group && Key(x)==key))
                .ToArray();
            ranked[key]=targets;
        }
        return targets;
    }
}
