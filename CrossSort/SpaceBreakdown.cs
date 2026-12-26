namespace CrossSort;

// Header actions apply to the checked keys, including rows hidden by a filter.
// Only the explicit default picker also changes how future rows are checked.
internal static class MergeSelection
{
    internal static bool Assign(Dictionary<MergeKey,string> picks,string target,MergeKey? row=null)
    {
        if(target=="bag" || string.IsNullOrEmpty(target))return false;
        if(row is {} key)
        {
            if(picks.GetValueOrDefault(key)==target)return false;
            picks[key]=target;
            return true;
        }
        if(picks.Count==0 || picks.Values.All(t=>t==target))return false;
        foreach(var selected in picks.Keys.ToArray())picks[selected]=target;
        return true;
    }

    internal static string? CommonTarget(Dictionary<MergeKey,string> picks,string fallback)
    {
        if(picks.Count==0)return fallback;
        string first=picks.Values.First();
        return picks.Values.All(t=>t==first)?first:null;
    }
}

// The report reads final slots, not transfer steps. A temporary trip through
// the bag must not count twice or hide full stacks and retained quantities.
internal readonly record struct SpaceQuantity(int Before,int After)
{
    public string Display=>Before==After ? Before==0?"—":Before.ToString() : $"{Before} → {After}";
}

internal sealed class SpaceBreakdown
{
    internal readonly Plan Source;
    private readonly Dictionary<(MergeKey,string),SpaceQuantity> quantities=new();
    private readonly Dictionary<MergeKey,int> savings=new();
    private readonly Dictionary<string,int> freeChange=new();
    internal int Saved(MergeKey key)=>savings.GetValueOrDefault(key);
    internal int FreeChange(string warehouse)=>freeChange[warehouse];
    internal SpaceQuantity Quantity(MergeKey key,string warehouse)=>quantities.GetValueOrDefault((key,warehouse));

    internal SpaceBreakdown(List<Store> scope,Plan source)
    {
        Source=source;
        foreach(var store in scope)
        {
            var result=source.Result[store.Key];
            freeChange[store.Key]=result.Count(x=>x==null)-store.Slots.Count(x=>x==null);
            Add(store.Slots,true);
            Add(result,false);

            void Add(Stack?[] slots,bool before)
            {
                foreach(var item in slots)
                {
                    if(item==null)continue;
                    var key=new MergeKey(item.Id,item.Hq);
                    var cell=(key,store.Key);
                    var current=quantities.GetValueOrDefault(cell);
                    quantities[cell]=before?new(current.Before+item.Count,current.After)
                        :new(current.Before,current.After+item.Count);
                    savings[key]=savings.GetValueOrDefault(key)+(before?1:-1);
                }
            }
        }
    }
}
