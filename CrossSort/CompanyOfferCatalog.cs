using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace CrossSort;

internal sealed record CompanyOffer(uint Id,string Name,uint Icon,int Price,int Rank,int Tier,int Tab,int StackSize,bool Unique);

internal static class CompanyOfferCatalog
{
    // 整表用于界面和只读 IPC。实际兑换时只查目标物品，重新核对所有原始行。
    internal static CompanyOffer[] Read(ExcelSheet<GCScripShopCategory> groups,SubrowExcelSheet<GCScripShopItem> stock,
        byte company,int rank,uint? requested=null)
    {
        if(company is <1 or >3 || rank is <1 or >18)return [];
        Dictionary<uint,CompanyOffer> offers=[];
        HashSet<uint> seen=[];
        foreach(var group in groups)
        {
            if(group.GrandCompany.RowId!=company)continue;
            foreach(var row in stock.GetRow(group.RowId))
            {
                uint id=row.Item.RowId;
                if(requested.HasValue && id!=requested.Value)continue;
                // 先判重，不能因其中一行军衔不符就允许另一行以歧义价格成交。
                if(!seen.Add(id) || id is 0 or >999999 || row.Item.ValueNullable is not {} item ||
                   item.Name.IsEmpty || item.StackSize==0 || row.CostGCSeals is 0 or >100000 ||
                   row.RequiredGrandCompanyRank.RowId is 0 or >18 || group.Tier is <1 or >3 || group.SubCategory is <1 or >4)
                {
                    if(requested.HasValue)throw new InvalidOperationException("无法唯一核实军票兑换商品或价格。");
                    offers.Remove(id);
                    continue;
                }
                if(row.RequiredGrandCompanyRank.RowId>rank)
                {
                    if(requested.HasValue)throw new InvalidOperationException("军衔不足。");
                    continue;
                }
                // 装备可能进入兵装库，无法用背包增量核销。
                if(item.EquipSlotCategory.RowId!=0 || item.IsCollectable)
                {
                    if(requested.HasValue)throw new InvalidOperationException("军票自动兑换仅支持背包普通物品和探险币。");
                    continue;
                }
                int tab=group.SubCategory switch{1=>2,2=>0,3=>1,_=>3};
                offers.Add(id,new(id,item.Name.ToString(),item.Icon,(int)row.CostGCSeals,(int)row.RequiredGrandCompanyRank.RowId,
                    group.Tier-1,tab,checked((int)item.StackSize),item.IsUnique));
            }
        }
        return offers.Values.OrderBy(x=>x.Rank).ThenBy(x=>x.Id).ToArray();
    }

    internal static string Encode(IReadOnlyList<CompanyOffer> offers)=>
        string.Join(',',offers.Select(x=>FormattableString.Invariant($"{x.Id}:{x.Price}")));
}
