using Lumina.Excel.Sheets;

namespace CrossSort;

internal readonly record struct LoopItemSlot(uint Id,int Bag,int Slot,int Quantity,ushort Condition,
    ushort Bond,ulong Crafter,bool Modified)
{
    internal bool Allowed(uint targetId,bool reserved,bool registered,bool equipped)=>
        Id!=0 && Id==targetId && Bag is >=0 and <4 && Slot is >=0 and <35 && Quantity==1 &&
        !Modified && Bond==0 && !reserved && !registered && !equipped;
}

internal static class LoopItemsRules
{
    // 只接受主背包物品，排除货币、灵魂水晶、专用库存及仅限收藏品的条目。
    internal static bool RestockCandidate(Item item,bool requireHq)=>
        item.RowId is >19 and <1000000 && !item.Name.IsEmpty && item.Icon!=0 && item.StackSize>0 &&
        !item.AlwaysCollectable && (!requireHq || item.CanBeHq) &&
        item.ItemUICategory.RowId is not (0 or 39 or 59 or 62 or 100) && item.ItemSortCategory.RowId is not (0 or 3);

    // 白装只接受普通可交易件。蓝绿装须同时带副本分配、独占及不可交易标记。
    internal static bool Equipment(int rarity,bool lot,bool unique,bool untradable)=>rarity switch
    {
        1=>!unique && !untradable,
        2 or 3=>lot && unique && untradable,
        _=>false
    };

    // 国服物品表的家具、房屋外装建材、内装建材与庭具。水产品和其他材料不属于这一类。
    internal static bool Housing(Item item)=>item.RowId is >19 and <1000000 && !item.Name.IsEmpty &&
        item.EquipSlotCategory.RowId==0 && item.ItemUICategory.RowId is 57 or >=65 and <=80 &&
        item.StackSize==1 && !item.IsCollectable && !item.AlwaysCollectable && !item.IsIndisposable &&
        item.Desynth>0 && item.LevelItem.RowId>0 && item.Rarity==1 && !item.IsUnique && !item.IsUntradable;

    internal static int BoxSlot(string name)
    {
        var label=name.Split('（',2)[0];
        if(label.EndsWith("武器箱",StringComparison.Ordinal))return 13;
        if(!label.EndsWith("装备箱",StringComparison.Ordinal) || label.Length<5)return 0;
        return label[^5..^3] switch
        {
            "头部"=>3,"身体"=>4,"手臂"=>5,"腿部"=>7,"脚部"=>8,
            "耳部"=>9,"颈部"=>10,"腕部"=>11,"指环"=>12,_=>0
        };
    }

    internal static int BoxLevel(string description)
    {
        const string prefix="装备品级：";
        int start=description.IndexOf(prefix,StringComparison.Ordinal);
        if(start<0)return 0;
        var digits=description.AsSpan(start+prefix.Length);
        int end=digits.IndexOf('）');
        return end>0 && int.TryParse(digits[..end],out int level)?level:0;
    }

    internal static bool Candidate(Item item,bool open)
    {
        if(item.RowId==0 || item.Name.IsEmpty || item.StackSize!=1 || item.IsCollectable ||
           item.AlwaysCollectable || item.IsIndisposable || item.Rarity is <1 or >3)return false;
        if(!open)
            return item.EquipSlotCategory.RowId!=0 && item.Desynth>0 && item.LevelItem.RowId>1 &&
                Equipment(item.Rarity,item.Lot,item.IsUnique,item.IsUntradable);
        if(item.EquipSlotCategory.RowId!=0 || item.ItemUICategory.RowId!=61 || !item.IsUntradable ||
           item.ItemAction.ValueNullable is not {} action)return false;
        var description=item.Description.ToString();
        if(BoxLevel(description)<=1)return false;
        if(item.Rarity==1)
            return (!item.IsUnique || item.Lot) && action.RowId==388 && action.Action.RowId==4647 &&
                BoxSlot(item.Name.ToString())!=0 && description.Contains("相应职业",StringComparison.Ordinal);
        return item.Lot && item.IsUnique && action.RowId==1085 && action.Action.RowId==29153 &&
            description.Contains("单手剑及盾一对",StringComparison.Ordinal);
    }

    // 主包、兵装库和水晶的合计必须恰好少一个源道具，并增加本次确认的全部产物。
    internal static bool Delta(Dictionary<uint,int> before,Dictionary<uint,int> after,uint id,Dictionary<uint,int> drops)
    {
        if(drops.Count==0 || drops.ContainsKey(id) || before.GetValueOrDefault(id)<=0 ||
           after.GetValueOrDefault(id)!=before[id]-1)return false;
        foreach(var (key,n) in drops)
            if(key==0 || n<=0 || after.GetValueOrDefault(key)-before.GetValueOrDefault(key)!=n)return false;
        foreach(var (key,n) in before)
            if(key!=id && !drops.ContainsKey(key) && after.GetValueOrDefault(key)!=n)return false;
        foreach(var key in after.Keys)
            if(!before.ContainsKey(key) && !drops.ContainsKey(key))return false;
        return true;
    }
}
