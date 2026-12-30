using Lumina.Excel.Sheets;

namespace CrossSort;

// Cost is paid once for the whole row, including both parts of a paladin set.
internal sealed record ExchangeOffer(uint Token,int Cost,uint[] Rewards,uint ShopId);

internal sealed class ExchangeCatalog
{
    private readonly Dictionary<uint,List<ExchangeOffer>> rewards=[],tokens=[];
    internal IReadOnlyList<ExchangeOffer> ForReward(uint id)=>rewards.TryGetValue(id,out var list)?list:[];
    internal IReadOnlyList<ExchangeOffer> ForToken(uint id)=>tokens.TryGetValue(id,out var list)?list:[];

    // LiveRules has already identified the token by its CN name or exact ID.
    // A shop can mix currencies. Only the individual cost slots describe this trade.
    internal void Add(uint shopId,SpecialShop.ItemStruct row,Item token)
    {
        if(shopId==0 || token.RowId==0 || token.Name.IsEmpty || token.EquipSlotCategory.RowId!=0 ||
           token.ItemUICategory.RowId!=61 || token.ItemSortCategory.RowId!=55 ||
           token.IsCollectable || token.CanBeHq || token.StackSize<=1)return;
        var costs=row.ItemCosts;
        var fee=costs[0];
        if(fee.ItemCost.RowId!=token.RowId || fee.CostType!=0 || fee.CollectabilityCost!=0 ||
           fee.CurrencyCost is 0 or >999 || fee.CurrencyCost>token.StackSize)return;
        for(int i=1;i<costs.Count;i++)
        {
            var extra=costs[i];
            if(extra.CurrencyCost!=0 || extra.ItemCost.RowId!=0 || extra.CostType!=0 || extra.CollectabilityCost!=0)return;
        }

        var outputs=row.ReceiveItems;
        if(outputs.Count!=2 || Weapon(outputs[0]) is not {} first)return;
        // Empty output slots can still have ReceiveCount=1 in the CN sheet.
        uint[] ids;
        if(outputs[1].Item.RowId!=0)
        {
            if(Weapon(outputs[1]) is not {} second || first.ItemUICategory.RowId!=2 ||
               second.ItemUICategory.RowId!=11 || first.LevelItem.RowId!=second.LevelItem.RowId)return;
            ids=[first.RowId,second.RowId];
        }
        else
        {
            if(outputs[1].ReceiveCount>1 || outputs[1].ReceiveHq)return;
            ids=[first.RowId];
        }

        int price=(int)fee.CurrencyCost;
        if(!tokens.TryGetValue(token.RowId,out var options))tokens[token.RowId]=options=[];
        if(options.Any(o=>o.Cost==price && o.Rewards.AsSpan().SequenceEqual(ids)))return;
        var offer=new ExchangeOffer(token.RowId,price,ids,shopId);
        options.Add(offer);
        foreach(var id in ids)
        {
            if(!rewards.TryGetValue(id,out var choices))rewards[id]=choices=[];
            choices.Add(offer);
        }
    }

    private static Item? Weapon(SpecialShop.ItemStruct.ReceiveItemsStruct output)
    {
        if(output.ReceiveCount!=1 || output.ReceiveHq || output.Item.RowId==0 ||
           output.Item.ValueNullable is not {} item || item.Name.IsEmpty || item.EquipSlotCategory.RowId==0 ||
           !Groups.Weapons.Contains((int)item.ItemUICategory.RowId) || !item.IsUnique || !item.IsUntradable ||
           item.StackSize!=1 || RelicWeapons.Identify(item,item.Name.ToString())!=0)return null;
        return item;
    }
}
