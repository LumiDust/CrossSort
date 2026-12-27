namespace CrossSort;

internal readonly record struct RetainerIdentity(ulong Id,string Name,bool Available);

internal static class RetainerRoster
{
    // The SDK provides ten physical entries, including suspended contracts.
    // Neither entitlement nor a count of hired retainers is a safe loop bound.
    internal const int Capacity=10;

    // null means an inconsistent read. An empty dictionary is a complete read
    // with no available retainers and must supersede the previous roster.
    internal static Dictionary<string,string>? Available(IReadOnlyList<RetainerIdentity> slots,
        int entitlement,ReadOnlySpan<byte> displayOrder)
    {
        if(slots.Count>Capacity)return null;
        var ids=new HashSet<ulong>();
        var labels=new HashSet<string>();
        var active=new List<int>();
        for(int i=0;i<slots.Count;i++)
        {
            var slot=slots[i];
            if(slot.Id==0)continue;
            if(!ids.Add(slot.Id))return null;
            if(!slot.Available)continue;
            if(string.IsNullOrWhiteSpace(slot.Name) || !labels.Add(slot.Name))return null;
            active.Add(i);
        }
        if(entitlement>0 && active.Count>entitlement)return null;

        // Order is only a hint outside the bell. Never guess a callback index
        // from this array, which can be uninitialized or omit suspended slots.
        var sorted=new List<int>();
        foreach(int index in displayOrder)
            if(active.Contains(index) && !sorted.Contains(index))sorted.Add(index);
        var order=sorted.Count==active.Count?sorted:active;
        return order.ToDictionary(i=>slots[i].Id.ToString(),i=>slots[i].Name);
    }

    internal static List<RetainerRow>? Bind(IReadOnlyDictionary<string,string> names,
        IReadOnlyList<(string Name,int Index)> visible)
    {
        if(visible.Count!=names.Count || names.Count>Capacity)return null;
        var byName=new Dictionary<string,string>();
        foreach(var (id,name) in names)
            if(!byName.TryAdd(name,id))return null;
        var rows=new List<RetainerRow>(visible.Count);
        foreach(var (name,index) in visible)
        {
            if(!byName.Remove(name,out var id))return null;
            rows.Add(new(id,name,index));
        }
        return Valid(rows)?rows:null;
    }

    internal static bool Valid(IReadOnlyList<RetainerRow> rows)
    {
        if(rows.Count>Capacity)return false;
        var ids=new HashSet<string>();
        var names=new HashSet<string>();
        var indices=new HashSet<int>();
        return rows.All(r=>r.Index is >=0 and <Capacity && indices.Add(r.Index) &&
            !string.IsNullOrWhiteSpace(r.Key) && ids.Add(r.Key) &&
            !string.IsNullOrWhiteSpace(r.Name) && names.Add(r.Name));
    }
}
