using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Inv=Dalamud.Game.Inventory.GameInventoryType;

namespace CrossSort;

public sealed partial class Plugin
{
    // Match SingleGear's scope without updating the sort preview or retaining
    // slot addresses. Empty, loaded pages are valid. Publish only a full read.
    private unsafe bool TryReadDresserCarry(out Dictionary<uint,int> counts,out int free)
    {
        counts=[];free=0;
        ulong owner=character;
        if(!GalleryReady || objects.LocalPlayer==null || CofferInventoryBusy())return false;
        var manager=InventoryManager.Instance();
        var order=ItemOrderModule.Instance();
        if(manager==null || order==null || order->CharacterContentId!=owner)return false;

        static bool Mapped(ItemOrderModuleSorter* sorter,InventoryType type,int size,int pages=1)
        {
            if(sorter==null || sorter->InventoryType!=type || sorter->SortFunctionIndex!=-1)return false;
            Span<SourceSlot> entries=stackalloc SourceSlot[size*pages];
            Span<int> lengths=stackalloc int[pages];
            lengths.Fill(size);
            return CopySorter(sorter,entries) && DisplayOrder.Create(lengths,entries)!=null;
        }

        if(!Mapped(order->InventorySorter,InventoryType.Inventory1,35,Bag.Length))return false;
        Dictionary<uint,int> snapshot=[];
        int empty=0;
        foreach(var type in EquipmentPages)
        {
            var container=manager->GetInventoryContainer(type);
            if(container==null || !container->IsLoaded || container->Type!=type || container->Items==null ||
               container->Size is <=0 or >100)return false;
            var page=(Inv)type;
            var slots=inventory.GetInventoryItems(page);
            if(slots.Length!=container->Size)return false;
            bool bag=Bag.Contains(page);
            if(bag)
            {
                if(slots.Length!=35)return false;
            }
            else if(type==InventoryType.EquippedItems)
            {
                if(slots.Length<=(int)RaptureGearsetModule.GearsetItemIndex.SoulStone)return false;
            }
            else if(!Mapped(ArmorySorter(order,type),type,slots.Length))return false;

            for(int i=0;i<slots.Length;i++)
            {
                ref readonly var item=ref slots[i];
                if(item.IsEmpty){if(bag)empty++;continue;}
                uint id=item.BaseItemId;
                int quantity=item.Quantity;
                if(id==0 || quantity<=0 || !bag && quantity!=1 || item.ContainerType!=page ||
                   item.InventorySlot!=i)return false;
                int prior=snapshot.GetValueOrDefault(id);
                if(quantity>int.MaxValue-prior)return false;
                snapshot[id]=prior+quantity;
            }
        }
        if(character!=owner || !GalleryReady || CofferInventoryBusy())return false;
        counts=snapshot;free=empty;
        return true;
    }
}
