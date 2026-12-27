using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Inv = Dalamud.Game.Inventory.GameInventoryType;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly Dictionary<string,DisplayOrder> displayOrders=new();
    private readonly Dictionary<string,bool> orderState=new();
    private void ReportOrder(string key,DisplayOrder? order)
    {
        bool ready=order!=null;
        if(orderState.TryGetValue(key,out bool old) && old==ready)return;
        orderState[key]=ready;
        var container=key switch {"bag"=>"背包","bird"=>"陆行鸟鞍囊",_=>"雇员"};
        if(order!=null) log.Information($"CrossSort {container} 显示顺序已校验，重映射 {order.Reordered} 格");
        else log.Warning($"CrossSort {container} 等待有效的游戏显示顺序");
    }
    private bool Ordered(string key)=>demo || displayOrders.ContainsKey(key);
    private static unsafe bool CopySorter(ItemOrderModuleSorter* sorter,Span<SourceSlot> entries)
    {
        if(sorter==null || sorter->Items.LongCount!=entries.Length)return false;
        for(int i=0;i<entries.Length;i++)
        {
            var entry=sorter->Items[i].Value;
            if(entry==null)return false;
            entries[i]=new(entry->Page,entry->Slot);
        }
        return true;
    }
    private unsafe DisplayOrder? GameOrder(Inv first, ReadOnlySpan<int> lengths,int capacity,out string key)
    {
        key=first==Inv.Inventory1?"bag":"bird";
        var module=ItemOrderModule.Instance();
        Span<SourceSlot> entries=stackalloc SourceSlot[capacity];
        if(first==Inv.SaddleBag1)
        {
            if(module==null || !SaddleLayout.Complete("bird",capacity))return null;
            var main=entries[..SaddleLayout.Standard];
            var extra=entries[SaddleLayout.Standard..];
            if(!CopySorter(module->SaddleBagSorter,main) ||
                !extra.IsEmpty && (module->SaddleBagSorter==module->PremiumSaddleBagSorter ||
                    !CopySorter(module->PremiumSaddleBagSorter,extra)))return null;
            return SaddleLayout.Order(lengths,entries);
        }
        ItemOrderModuleSorter* sorter=null;
        if(first==Inv.RetainerPage1)
        {
            var rm=RetainerManager.Instance();
            var owner=rm==null?0:rm->LastSelectedRetainerId;
            key=owner.ToString();
            if(module==null || owner==0 || module->ActiveRetainerId!=owner) return null;
            sorter=module->GetActiveRetainerSorter();
        }
        else if(module!=null)sorter=module->InventorySorter;
        return CopySorter(sorter,entries)?DisplayOrder.Create(lengths,entries):null;
    }
    private void FocusBagItem(uint id,int physical)
    {
        int slot=displayOrders.TryGetValue("bag",out var order)?order.DisplayAt(physical):-1;
        // Do not pin a different item if the game updated between opening and clicking the menu.
        if(!stores.TryGetValue("bag",out var bag) || slot<0 || bag.Slots[slot]?.Id!=id) slot=-1;
        view="bag";page=Math.Max(0,slot/35);Select(id,slot);section=0;
    }
}
