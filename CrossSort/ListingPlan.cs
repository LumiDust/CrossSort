namespace CrossSort;

internal sealed record SaleSeller(string Key,string Name,int Occupied);
internal sealed record SaleSource(string Store,int Slot);
internal sealed record SaleVisit(string Seller,bool Own,int[] Indices);
internal sealed record SaleLeg(string Seller,bool Own,int[] Indices,bool Withdraw=false)
{
    internal uint MenuLabel=>Withdraw?2378u:Own?2381u:2380u;
}
internal sealed record SaleWave(int[] Pickups,SaleVisit[] Visits)
{
    internal SaleLeg[] Route(SaleSource[] sources)
    {
        var pickups=Withdrawals(sources).GroupBy(i=>sources[i].Store)
            .Select(g=>new SaleLeg(g.Key,false,g.ToArray(),true));
        return pickups.Concat(Visits.Select(v=>new SaleLeg(v.Seller,v.Own,v.Indices))).ToArray();
    }

    internal int[] Withdrawals(SaleSource[] sources)=>Visits.Where(v=>!v.Own)
        .SelectMany(v=>v.Indices).Where(i=>sources[i].Store is not ("bag" or "bird"))
        .GroupBy(i=>sources[i].Store).SelectMany(g=>g.Order()).ToArray();
}

// All indices refer to the original approved selection, not a sorted copy or
// a temporary backpack slot. One selected stack consumes one market listing.
internal sealed record ListingPlan(SaleWave[] Waves,string Error)
{
    internal static ListingPlan Build(IReadOnlyList<SaleSource> items,IReadOnlyList<SaleSeller> sellers,
        int freeBag,string preferred="")
    {
        static ListingPlan Fail(string reason)=>new([],reason);
        if(items is not {Count:>0})return Fail("请勾选要上架的物品。");
        if(sellers is not {Count:>0 and <=RetainerRoster.Capacity})return Fail("请先读取可用雇员的出售栏。");
        if(freeBag is <0 or >140)return Fail("背包空位异常，请重新读取。");

        var owners=new Dictionary<string,List<int>>();
        var names=new HashSet<string>();
        foreach(var seller in sellers)
        {
            if(seller==null || string.IsNullOrWhiteSpace(seller.Key) || seller.Key is "bag" or "bird" or ArmoryLayout.Key ||
               string.IsNullOrWhiteSpace(seller.Name) || !names.Add(seller.Name) || !owners.TryAdd(seller.Key,[]))
                return Fail("雇员名单重复或不完整，请重新读取。");
            if(seller.Occupied is <0 or >MarketListing.Capacity)return Fail($"无法核对「{seller.Name}」的出售栏。");
        }
        if(preferred!="" && (preferred==null || !owners.ContainsKey(preferred)))return Fail("首选雇员不可用，请重新选择。");

        var bag=new List<int>();
        var bird=new List<int>();
        var seen=new HashSet<SaleSource>();
        for(int i=0;i<items.Count;i++)
        {
            var item=items[i];
            if(item==null || string.IsNullOrWhiteSpace(item.Store) || item.Slot<0 ||
                item.Slot>=(item.Store switch{"bag"=>140,"bird"=>SaddleLayout.Expanded,_=>175}))
                return Fail("所选仓库或格位无效，请重新选择。");
            if(!seen.Add(item))return Fail("同一仓库的格位不能重复上架。");
            if(item.Store=="bag")bag.Add(i);
            else if(item.Store=="bird")bird.Add(i);
            else if(owners.TryGetValue(item.Store,out var own))own.Add(i);
            else return Fail("所选物品的原雇员不可用，请重新读取或取消勾选。");
        }
        // Reserve the maximum possible own stock before considering player
        // inventory. Only the excess goes via the bag to another seller.
        var transit=new List<int>(bird);
        foreach(var s in sellers)
        {
            int direct=MarketListing.Capacity-s.Occupied;
            var own=owners[s.Key];
            if(own.Count<=direct)continue;
            transit.AddRange(own.GetRange(direct,own.Count-direct));
            own.RemoveRange(direct,own.Count-direct);
        }
        if(transit.Count>0 && freeBag==0)
            return Fail("鸟包或雇员满栏转交至少需要 1 个背包空位，请先腾出空位或取消勾选中转物品。");
        int Free(SaleSeller s)=>MarketListing.Capacity-s.Occupied-owners[s.Key].Count;
        var order=sellers.OrderByDescending(s=>s.Key==preferred)
            .ThenByDescending(s=>owners[s.Key].Count>0).ThenByDescending(Free).ToArray();
        int needed=transit.Count+bag.Count;
        var quota=new Dictionary<string,int>();
        foreach(var s in order)
        {
            int n=Math.Min(needed,Free(s));
            quota[s.Key]=n;
            needed-=n;
        }
        if(needed>0)return Fail($"全部雇员的出售栏还差 {needed} 个，请减少勾选或腾出出售栏。");

        // A partial sale need not free the original backpack slot. No wave
        // assumes that the previous sale made more space than we started with.
        var waves=transit.Chunk(Math.Max(1,freeBag)).DefaultIfEmpty(Array.Empty<int>()).ToArray();
        var result=new List<SaleWave>(waves.Length);
        var first=new Dictionary<string,int>();
        var batches=new List<Dictionary<string,List<int>>>();
        foreach(var pickups in waves)
        {
            var batch=new Dictionary<string,List<int>>();
            int at=0;
            while(at<pickups.Length)
            {
                // Fit a batch into one seller if possible, otherwise fill
                // the largest available allowance before changing retainers.
                int left=pickups.Length-at;
                var next=order.Where(s=>quota[s.Key]>0)
                    .OrderBy(s=>quota[s.Key]<left)
                    .ThenBy(s=>quota[s.Key]>=left?quota[s.Key]:-quota[s.Key])
                    .First();
                int count=Math.Min(left,quota[next.Key]);
                first.TryAdd(next.Key,batches.Count);
                batch.Add(next.Key,[..pickups.AsSpan(at,count)]);
                quota[next.Key]-=count;
                at+=count;
            }
            batches.Add(batch);
        }

        // Attach backpack and own-stock visits to a seller's first batch
        // instead of summoning them again for an unrelated wave.
        int bagAt=0;
        for(int w=0;w<waves.Length;w++)
        {
            var visits=new List<SaleVisit>();
            foreach(var seller in order)
            {
                string key=seller.Key;
                var fromBag=batches[w].GetValueOrDefault(key)??[];
                if(first.GetValueOrDefault(key)==w)
                {
                    if(owners[key].Count>0)visits.Add(new(key,true,owners[key].ToArray()));
                    fromBag.AddRange(bag.GetRange(bagAt,quota[key]));
                    bagAt+=quota[key];
                }
                if(fromBag.Count>0)visits.Add(new(key,false,fromBag.ToArray()));
            }
            result.Add(new(waves[w].Where(i=>items[i].Store=="bird").ToArray(),visits.ToArray()));
        }
        return new(result.ToArray(),"");
    }
}
