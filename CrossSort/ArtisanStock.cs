namespace CrossSort;

// Artisan reports deficits after simulating the list in order. Its own output
// (including earlier precrafts) is already credited. Do not expand it again.
internal sealed record ArtisanStock(Dictionary<uint,int> Required,Dictionary<uint,int> Optional,
    Dictionary<uint,Formula> Formulas)
{
    internal static ArtisanStock Resolve(IEnumerable<(Formula Formula,int Count)> rows,
        IReadOnlyDictionary<uint,int> gaps,StockIndex stock,Options settings,
        bool skip,bool literal,bool rawOnly,Func<uint,bool> craftable)
    {
        Dictionary<uint,int> required=new(),optional=new();
        Dictionary<uint,Formula> formulas=new();
        foreach(var (id,n) in gaps)
        {
            if(id<=19 || n<=0 || rawOnly && craftable(id))continue;
            int held=stock.Find(id).Where(x=>x.Store.Key=="bag").Sum(x=>x.Item.Count);
            if(held!=stock.Stock(id,settings.Rules.GetValueOrDefault(id),true))
                throw new InvalidOperationException($"材料 #{id} 含保护或限定品质，无法按 Artisan 总量补货。");
            required[id]=checked(held+n);
        }
        if(settings.PickupPrecrafts && skip && !rawOnly && gaps.Count>0)
        {
            var list=rows.ToArray();
            Dictionary<uint,int> used=new();
            foreach(var (f,count) in list)
                foreach(var (id,n) in f.Materials)used[id]=checked(used.GetValueOrDefault(id)+n*count);
            foreach(var (f,count) in list)
            {
                uint id=f.Product;
                if(!used.ContainsKey(id) || gaps.ContainsKey(id))continue;
                int wanted=literal?checked(f.Yield*count):used[id];
                var d=Restock.Count(stock,settings,id,wanted);
                // Only pick optional precrafts if Artisan can actually skip the row.
                if(d.Take>0 && d.Short==0)
                {
                    optional[id]=wanted;
                    formulas[id]=f;
                }
            }
        }
        return new(required,optional,formulas);
    }

    internal static Dictionary<uint,int> GatherTargets(IReadOnlyDictionary<uint,int> gaps,StockIndex stock,
        Options settings,Func<uint,bool> gatherable)
    {
        Dictionary<uint,int> targets=new();
        foreach(var (id,n) in gaps)
        {
            if(!settings.GatherMissing || !settings.CanRefill(id) || id<=19 || n<=0 || settings.Rules.GetValueOrDefault(id)?.Quality==Quality.HqOnly || !gatherable(id))continue;
            var held=stock.Find(id).Where(x=>x.Store.Key=="bag").Sum(x=>x.Item.Count);
            targets.Add(id,checked(held+n));
        }
        return targets;
    }
}
