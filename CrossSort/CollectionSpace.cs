namespace CrossSort;

// Locations are evidence, not a count of disposable copies. Only a verified
// standalone dresser slot can contribute to the estimate.
internal readonly record struct CollectionEstimate(int Read,int Cached,int? Slot,string Reason)
{
    internal int Savings=>Slot.HasValue?1:0;
}

internal readonly record struct CollectionCheck(bool Eligible,bool? Stored,bool CabinetChecked,
    bool Reserved,bool? BagSpace,string? TransferBlock);

internal sealed class CollectionSpace
{
    internal CollectionIndex Index {get;}
    private readonly Dictionary<uint,DresserSlot> entries=[];
    private readonly HashSet<int> shared=[];

    internal CollectionSpace(CollectionIndex index)
    {
        Index=index;
        if(index.Dresser==null)return;
        HashSet<int> occupied=[];
        foreach(var entry in index.Dresser.Items)
        {
            entries.TryAdd(entry.Id,entry);
            if(!occupied.Add(entry.Slot))shared.Add(entry.Slot);
        }
    }

    internal CollectionEstimate Inspect(uint id,CollectionCheck check)
    {
        var rows=Index.Find(id);
        int cached=rows.Count(r=>r.Cached);
        int read=rows.Count-cached;
        CollectionEstimate Skip(string reason)=>new(read,cached,null,reason);
        if(rows.Count==0)return Skip("没有当前格位记录。");
        if(check.Reserved)return Skip("已保护或预留，请核对装备保护、背包常用、清单和备料。");
        if(!entries.TryGetValue(id,out var item))
        {
            if(cached>0)return Skip("请重新读取标为缓存的位置，核对是否为同一件装备。");
            if(rows.Any(r=>r.Storage?.Item.Locked==true))return Skip("库存中有受保护的装备，请核对物品属性。");
            return Skip("未定位到投影台独立装备。其他位置的同款请逐件核对。");
        }
        if(item.OutfitId!=0)return Skip("套装部件共用投影台格位，请在游戏内核对整套。");
        if(shared.Contains(item.Slot))return Skip("投影台格位重复，请重新打开投影台核对。");
        if(Index.Dresser!.Count(id)!=1)return Skip("投影台有多件同款，请在游戏内逐件核对。");
        if(!check.Eligible)return Skip("不在收藏柜目录，无法通过转存腾出格位。");
        if(rows.Any(r=>r.Source==ExhibitSource.Dresser && r.Cached))
            return Skip("请打开投影台，等装备列表同步后再核对。");
        if(!item.Restorable)return Skip(item.RestoreBlock);
        if(item.Hq!=false)return Skip("转存仅支持普通品质装备。");
        if(check.Stored==true || rows.Any(r=>r.Source==ExhibitSource.Cabinet))
            return Skip(check.CabinetChecked?"收藏柜已收录，不能重复收纳。":"收藏柜有收录记录，请重新开柜核对。");
        if(cached>0)return Skip("同款还有缓存记录，请先重新读取对应仓库。");
        if(rows.Any(r=>r.Source==ExhibitSource.Equipment || r.Storage?.Store.Key=="bag"))
            return Skip("身上已有同款，请核对背包、兵装库和穿戴位置。");
        if(rows.Any(r=>r.Storage?.Item.Locked==true))return Skip("库存中有受保护的同款，请核对物品属性。");
        // A missing result from the normal transfer checks is not approval.
        if(check.TransferBlock==null)return Skip("请等待背包、兵装库和套装核对完成。");
        if(check.TransferBlock!="")return Skip(check.TransferBlock);
        if(!check.CabinetChecked || check.Stored!=false)
            return Skip("请先打开收藏柜同步收录状态，再返回投影台核对。");
        if(check.BagSpace==null)return Skip("背包未核实，请刷新库存后再核对。");
        if(check.BagSpace==false)return Skip("背包已满，请先腾出 1 格中转。");
        return new(read,cached,item.Slot,"");
    }

    internal HashSet<uint> Candidates(IEnumerable<uint> ids,Func<uint,CollectionCheck> check)
    {
        // Inspect has ruled out shared physical slots and duplicate item IDs.
        HashSet<uint> result=[];
        foreach(uint id in ids)
            if(entries.ContainsKey(id) && Inspect(id,check(id)).Slot!=null)result.Add(id);
        return result;
    }
}
