namespace CrossSort;

internal enum RosterSource { Legacy, Invalid, Cached, Live }

// Search can show unselected warehouses. Completeness and pickup apply only
// to selected sources. The backpack is always needed, even for transit.
internal readonly record struct InventoryScope(
    IReadOnlyDictionary<string,Store> Live, IReadOnlyDictionary<string,Store>? Archive,
    IReadOnlyDictionary<string,string> Roster, RosterSource Source,
    int BirdCapacity)
{
    internal IEnumerable<string> Keys=>Source switch
    {
        RosterSource.Legacy when Archive!=null=>RetainerCache.LegacyKeys(Archive),
        RosterSource.Live or RosterSource.Cached=>Roster.Keys,
        _=>[]
    };

    internal bool HasRoster=>Source==RosterSource.Live || Source==RosterSource.Cached && Roster.Count!=0;

    private static bool Fits(string key,Store row,int? birdCapacity)=>
        row.Key==key && (key=="bird" && birdCapacity!=null
            ?SaddleLayout.Matches(row.Slots.Length,birdCapacity.Value)
            :SaddleLayout.Complete(key,row.Slots.Length));

    internal Store? Find(string key,bool liveOnly=false)
    {
        if(key=="bag")return Live.TryGetValue(key,out var bag) && bag is {Key:"bag",Cached:false,Slots.Length:140}?bag:null;
        var row=Live.GetValueOrDefault(key)??(liveOnly?null:Archive?.GetValueOrDefault(key));
        return row!=null && (!liveOnly || !row.Cached) && Fits(key,row,BirdCapacity)?row:null;
    }

    internal IEnumerable<Store> Stores(bool liveOnly=false)
    {
        if(Find("bag") is {} bag)yield return bag;
        if(!liveOnly || Source==RosterSource.Live)
            foreach(var key in Keys)
                if(Find(key,liveOnly) is {} store)
                    yield return Roster.TryGetValue(key,out var name) && name!=store.Name?store with{Name=name}:store;
        if(Find("bird",liveOnly) is {} bird)yield return bird;
    }

    internal IEnumerable<string> Missing(Func<string,bool> included,bool useRetainers,
        bool liveOnly=false,bool freshBag=false)
    {
        if(!freshBag && Find("bag")==null)yield return "bag";
        if(useRetainers)
        {
            // Legacy rows without a reliable roster can locate items but
            // cannot establish whether every selected retainer is present.
            if(!HasRoster || liveOnly && Source!=RosterSource.Live)yield return "roster";
            if(!liveOnly || Source==RosterSource.Live)
                foreach(var key in Keys)
                    if(included(key) && Find(key,liveOnly)==null)yield return key;
        }
        if(included("bird") && Find("bird",liveOnly)==null)yield return "bird";
    }

    internal static Dictionary<string,Store> VerifiedSources(IReadOnlyDictionary<string,Store> verified,
        HashSet<string> available,int? birdCapacity=null)=>
        verified.Where(p=>p.Key!="bag" && available.Contains(p.Key) && !p.Value.Cached &&
            Fits(p.Key,p.Value,birdCapacity)).ToDictionary(p=>p.Key,p=>p.Value);

    // Keep this a whitelist. No character, warehouse or item identifiers,
    // outstanding requests, exception text, paths or settings are exported.
    internal string Diagnostics(Version? version,bool demo,bool useRetainers,Func<string,bool> included,
        bool requiresRead,bool busy,BirdRead bird)
    {
        int selected=0,live=0,cached=0;
        if(useRetainers)
            foreach(var key in Keys)
            {
                if(!included(key))continue;
                selected++;
                if(Find(key) is {} row){if(row.Cached)cached++;else live++;}
            }
        string source=Source switch
        {
            RosterSource.Live=>"本次读取",RosterSource.Cached=>"缓存",
            RosterSource.Invalid=>"缓存无效",_=>"未核对"
        };
        int disk=Archive?.GetValueOrDefault("bird")?.Slots.Length??0;
        int current=Live.GetValueOrDefault("bird")?.Slots.Length??0;
        return string.Join("\n",
            $"CrossSort {version} · {(demo?"示例":"角色")} · {(busy?"任务中":"空闲")}",
            $"背包 {(Find("bag")==null?"未就绪":"已读取")} · 需重读 {(requiresRead?"是":"否")}",
            $"雇员名单 {source} · 已选 {selected} · 本次读取 {live} · 缓存 {cached} · 未读 {selected-live-cached}",
            $"鸟包 {(included("bird")?"参与":"未参与")} · 容量 {BirdCapacity} · 本次库存 {current} 格 · 缓存 {disk} 格",
            $"窗口 {(bird.Visible?"打开":"关闭")} · 最近读取 {bird.Slots} 格 · 顺序 {(bird.Ordered?"已核对":"未核对")} · 未知容器 {(bird.UnknownPages?"有":"无")}",
            $"鸟包状态  {(demo?"示例数据":bird.Stage(BirdCapacity))}");
    }
}

internal readonly record struct BirdRead(int Slots,bool Visible,bool Ordered,bool UnknownPages)
{
    internal string Stage(int capacity)=>capacity switch
    {
        0=>"角色权限待核对",
        _ when Slots==0=>"暂无完整容器读数",
        SaddleLayout.Expanded when Slots==SaddleLayout.Standard=>"只读到第一页，等待扩展页",
        _ when Slots!=capacity=>"容器未读全",
        _ when !Ordered=>"格位已读全，顺序待核对",
        _=>"格位与顺序已核对"
    };
}
