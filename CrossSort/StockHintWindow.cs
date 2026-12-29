namespace CrossSort;

public sealed partial class Plugin
{
    private long hintRefresh;
    private ulong hintOwner,hintRaw;
    private byte[] hintBytes=[];

    private bool CanShowStock=>character!=0 && !demo && !Running && !sortDialog && native==null &&
        settings.StockHints!=StockHintMode.Off && !gui.GameUiHidden && client.IsLoggedIn && character==player.ContentId;

    private byte[] StockSection(ulong raw)
    {
        long now=Environment.TickCount64;
        if(hintOwner==character && hintRaw==raw && now<hintRefresh)return hintBytes;
        hintOwner=character;hintRaw=raw;hintRefresh=now+400;
        uint id=StockHints.Item(raw);
        hintBytes=[];
        if(id<=19 || !StockItemExists(id))return hintBytes;
        hintBytes=ReadStockSection(id);
        return hintBytes;
    }

    private byte[] ReadStockSection(uint id)
    {
        int local=0,high=0;
        foreach(var page in Bag)
        {
            var items=inventory.GetInventoryItems(page);
            if(items.Length!=35)return [];
            foreach(ref readonly var x in items)
                if(!x.IsEmpty && x.BaseItemId==id){local+=(int)x.Quantity;if(x.IsHq)high+=(int)x.Quantity;}
        }
        List<StockHints.Location> counts=[];
        if(local>0)counts.Add(new("背包",local));
        foreach(var store in LookupStores())
        {
            if(store.Key=="bag")continue;
            int amount=0;
            foreach(var x in store.Slots)
                if(x?.Id==id){amount+=x.Count;if(x.Hq)high+=x.Count;}
            if(amount>0)counts.Add(new(store.Name,amount,store.Cached));
        }
        int dresser=DresserData?.Count(id)??0;
        bool cabinet=cabinetCache?.Contains(id)==true;
        return StockHints.Section(counts,high,requiresRead || MissingStock(freshBag:true).Any(),settings.StockHints,
            new(dresser,cabinet,dresser>0 && !DresserLive || cabinet && !cabinetReady));
    }
}
