using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using WornSlot=FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureGearsetModule.GearsetItemIndex;

namespace CrossSort;

public sealed partial class Plugin
{
    private static string CollectionWornPart(WornSlot slot)=>slot switch
    {
        WornSlot.MainHand=>"主手",WornSlot.OffHand=>"副手",WornSlot.Head=>"头部",
        WornSlot.Body=>"身体",WornSlot.Hands=>"手部",WornSlot.Belt=>"腰部",
        WornSlot.Legs=>"腿部",WornSlot.Feet=>"脚部",WornSlot.Ears=>"耳饰",
        WornSlot.Neck=>"项链",WornSlot.Wrists=>"手镯",WornSlot.RingRight=>"右手戒指",
        WornSlot.RingLeft=>"左手戒指",_=>""
    };

    // Read physical slots independently of the order used for moves. A missing
    // or ambiguous sorter only costs us the cell number, never the item itself.
    private unsafe bool TryReadCollectionEquipment(out List<(uint Id,string Place)> items)
    {
        items=[];
        ulong owner=character;
        if(demo || owner==0 || !client.IsLoggedIn || player.ContentId!=owner || objects.LocalPlayer==null ||
           condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut))return false;
        var manager=InventoryManager.Instance();
        if(manager==null)return false;
        foreach(ref var op in manager->PendingOperations)
            if(!op.IsEmpty)return false;

        var order=ItemOrderModule.Instance();
        List<(uint Id,string Place)> snapshot=[];
        bool ReadPage(InventoryType type,string label)
        {
            var container=manager->GetInventoryContainer(type);
            if(container==null || !container->IsLoaded || container->Type!=type || container->Items==null ||
               container->Size is <=0 or >100)return false;
            int count=container->Size;
            bool worn=type==InventoryType.EquippedItems;
            if(worn && count<=(int)WornSlot.RingLeft)return false;
            DisplayOrder? display=null;
            if(!worn && order!=null && order->CharacterContentId==owner)
            {
                var sorter=ArmorySorter(order,type);
                Span<SourceSlot> entries=stackalloc SourceSlot[count];
                if(sorter!=null && sorter->InventoryType==type && sorter->SortFunctionIndex==-1 &&
                   CopySorter(sorter,entries))display=DisplayOrder.Create([count],entries);
            }
            for(int i=0;i<count;i++)
            {
                if(worn && i==(int)WornSlot.SoulStone)continue;
                var p=container->GetInventorySlot(i);
                if(p==null || p->IsSymbolic)return false;
                if(p->ItemId==0)continue;
                uint id=p->GetBaseItemId();
                if(id==0 || p->Quantity!=1 || p->Container!=type || p->Slot!=i)return false;
                string place=label;
                if(worn)
                {
                    string part=CollectionWornPart((WornSlot)i);
                    if(part!="")place+=" · "+part;
                }
                else if(display!=null)place+=$" 第 {display.DisplayAt(i)+1} 格";
                snapshot.Add((id,place));
            }
            return true;
        }

        if(!ReadPage(InventoryType.EquippedItems,"角色穿戴"))return false;
        for(int page=0;page<ArmoryPages.Length;page++)
            if(!ReadPage((InventoryType)ArmoryPages[page],"兵装库 · "+ArmoryNames[page]))return false;
        if(character!=owner || !client.IsLoggedIn || player.ContentId!=owner)return false;
        items=snapshot;
        return true;
    }
}
