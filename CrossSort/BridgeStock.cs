namespace CrossSort;

// A scan can finish before its tour is committed. Match the exact array on
// commit, then retain the verified pair independently of the live UI sorter.
internal sealed class RetainerReadings
{
    private readonly Dictionary<string,(Stack?[] Slots,DisplayOrder Order,DateTime? Time)> rows=[];
    internal void Clear()=>rows.Clear();
    internal void Invalidate(string key)=>rows.Remove(key);
    internal void Verify(string key,Stack?[] slots,DisplayOrder order)=>rows[key]=(slots,order,null);
    internal void Commit(Store store)
    {
        if(rows.TryGetValue(store.Key,out var row) && ReferenceEquals(row.Slots,store.Slots))
            rows[store.Key]=(row.Slots.ToArray(),row.Order,store.Time);
    }
    internal DisplayOrder? OrderFor(Store store)
    {
        if(!rows.TryGetValue(store.Key,out var row) || row.Time!=store.Time ||
           row.Slots.Length!=175 || store.Slots.Length!=row.Slots.Length)return null;
        // Changing classification rules rebuilds slots while preserving the read time.
        for(int i=0;i<store.Slots.Length;i++)
        {
            var x=store.Slots[i];var y=row.Slots[i];
            if(x!=y && (x==null || y==null || x with{Group=y.Group}!=y))return null;
        }
        return row.Order;
    }
}

// The legacy API has no "incomplete" flag. Only expose usable retainer
// stock after a live roster and a complete, ordered read of every selected retainer.
internal sealed class BridgeStock(ulong owner)
{
    private const int First=10000, Pages=7;
    private readonly HashSet<ulong> owners=[];
    private readonly Dictionary<(uint,ulong,int), (int All,int High)> counts=[];
    private readonly Dictionary<uint,(int All,int High)> totals=[];
    internal static BridgeStock? Read(ulong owner,InventoryScope inventory,
        RetainerReadings readings,Options rules)
    {
        if(owner==0 || inventory.Source!=RosterSource.Live || rules.NoRetainers)return null;
        var result=new BridgeStock(owner);
        foreach(var key in inventory.Keys)
        {
            if(rules.Exclude.Contains(key))continue;
            if(!ulong.TryParse(key,out var retainer) || retainer==0 || owner==retainer ||
               !result.owners.Add(retainer) || inventory.Find(key,true) is not {} store ||
               readings.OrderFor(store) is not {} order || order.DisplayAt(174)<0 || order.DisplayAt(175)>=0)return null;
            for(int i=0;i<store.Slots.Length;i++)
            {
                if(store.Slots[i] is not {Locked:false,Count:>0,Id:>19} x || !rules.CanRefill(x.Id) ||
                   !StockIndex.Allowed(x,rules.Rules.GetValueOrDefault(x.Id)?.Quality??Quality.Any))continue;
                var source=order.PhysicalAt(i);
                if((uint)source.Page>=Pages || (uint)source.Slot>=25)return null;
                var slot=(x.Id,retainer,First+source.Page);
                (int,int) Add((int All,int High) current)=>
                    (checked(current.All+x.Count),checked(current.High+(x.Hq?x.Count:0)));
                result.counts[slot]=Add(result.counts.GetValueOrDefault(slot));
                result.totals[x.Id]=Add(result.totals.GetValueOrDefault(x.Id));
            }
        }
        return result.owners.Count==0?null:result;
    }
    internal HashSet<ulong> Owners(bool includePlayer)=>includePlayer?[..owners,owner]:[..owners];
    internal uint Count(uint id,ulong key,int page,bool high=false)
    {
        if(page==-1)
        {
            uint n=0;
            for(int i=0;i<Pages;i++)n+=Count(id,key,First+i,high);
            return n;
        }
        var pair=counts.GetValueOrDefault((id,key,page));
        return (uint)(high?pair.High:pair.All);
    }
    internal uint Owned(uint id,uint[]? pages)
    {
        if(pages is not {Length:>0 and <=256})return 0;
        uint n=0;
        for(int i=0;i<Pages;i++)
            if(pages.Contains((uint)(First+i)))
                foreach(var key in owners)n+=Count(id,key,First+i);
        return n;
    }
    internal int Total(uint id,bool high)
    {
        var pair=totals.GetValueOrDefault(id);
        return high?pair.High:pair.All;
    }
}
