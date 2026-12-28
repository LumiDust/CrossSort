using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Inv=Dalamud.Game.Inventory.GameInventoryType;

namespace CrossSort;

public sealed partial class Plugin
{
    // Neither soul crystals, obsolete belts nor the equipped inventory are movement pages.
    private static readonly Inv[] ArmoryPages=[
        (Inv)InventoryType.ArmoryMainHand,(Inv)InventoryType.ArmoryOffHand,(Inv)InventoryType.ArmoryHead,
        (Inv)InventoryType.ArmoryBody,(Inv)InventoryType.ArmoryHands,(Inv)InventoryType.ArmoryLegs,
        (Inv)InventoryType.ArmoryFeets,(Inv)InventoryType.ArmoryEar,(Inv)InventoryType.ArmoryNeck,
        (Inv)InventoryType.ArmoryWrist,(Inv)InventoryType.ArmoryRings];
    private static readonly string[] ArmoryNames=["主手","副手","头部","身体","手部","腿部","脚部","耳饰","项链","手镯","戒指"];

    private static unsafe ItemOrderModuleSorter* ArmorySorter(ItemOrderModule* order,InventoryType type)=>type switch
    {
        InventoryType.ArmoryMainHand=>order->ArmouryMainHandSorter,
        InventoryType.ArmoryOffHand=>order->ArmouryOffHandSorter,
        InventoryType.ArmoryHead=>order->ArmouryHeadSorter,
        InventoryType.ArmoryBody=>order->ArmouryBodySorter,
        InventoryType.ArmoryHands=>order->ArmouryHandsSorter,
        InventoryType.ArmoryLegs=>order->ArmouryLegsSorter,
        InventoryType.ArmoryFeets=>order->ArmouryFeetSorter,
        InventoryType.ArmoryEar=>order->ArmouryEarsSorter,
        InventoryType.ArmoryNeck=>order->ArmouryNeckSorter,
        InventoryType.ArmoryWrist=>order->ArmouryWristsSorter,
        InventoryType.ArmoryRings=>order->ArmouryRingsSorter,
        _=>null
    };

    private unsafe HashSet<uint> RegisteredGear()
    {
        var sets=RaptureGearsetModule.Instance();
        if(sets==null || character==0 || player.ContentId!=character || sets->CharacterContentId!=character ||
            sets->NumGearsets>sets->Entries.Length)
            throw new InvalidOperationException("无法核对当前角色的套装，已暂停兵装库整理。");
        HashSet<uint> ids=[];
        foreach(ref var entry in sets->Entries)
        {
            if(!entry.Flags.HasFlag(RaptureGearsetModule.GearsetFlag.Exists))continue;
            foreach(ref var slot in entry.Items)
                if(slot.ItemId!=0)ids.Add(slot.ItemId);
        }
        return ids;
    }

    private void CheckArmoryReady(Stack?[] bag)
    {
        try
        {
            var layout=ReadArmory(bag);
            int movable=0;
            for(int i=0;i<layout.Items.Length;i++)
            {
                if(layout.Items[i] is not {Locked:false} candidate)continue;
                Resolve(new(ArmoryLayout.Key,i),candidate);
                movable++;
            }
            log.Information($"CrossSort 兵装库已核对 {layout.Parts.Length} 部位 {layout.Items.Length} 格，"+
                $"装备 {layout.Items.Count(x=>x!=null)} 件，套装保护 {layout.Reasons.Count(r=>r=="套装登记")} 件，可移动 {movable} 件。");
        }
        catch(InvalidOperationException ex){log.Information("CrossSort 兵装库等待就绪 · "+ex.Message);}
        catch(Exception ex){log.Warning(ex,"CrossSort 兵装库读取检查失败");}
    }

    private unsafe ArmoryLayout ReadArmory(Stack?[] bag)
    {
        displayOrders.Remove(ArmoryLayout.Key);
        var manager=InventoryManager.Instance();
        var order=ItemOrderModule.Instance();
        var sets=RaptureGearsetModule.Instance();
        var registered=RegisteredGear();
        if(manager==null || order==null || sets==null || SorterBusy("bag"))
            throw new InvalidOperationException("等待游戏库存和显示顺序就绪。");
        var worn=manager->GetInventoryContainer(InventoryType.EquippedItems);
        if(worn==null || !worn->IsLoaded || worn->Size<=0)throw new InvalidOperationException("无法核对已穿戴装备。");
        HashSet<uint> equipped=[];
        for(int i=0;i<worn->Size;i++)
        {
            var p=worn->GetInventorySlot(i);
            if(p==null)throw new InvalidOperationException("已穿戴装备尚未读全。");
            if(p->ItemId!=0)equipped.Add(p->GetBaseItemId());
        }
        var seen=bag.OfType<Stack>().Select(x=>x.Id).ToHashSet();
        HashSet<uint> duplicates=[];
        var kit=settings.KitGoals();
        List<ArmoryPart> parts=[];
        List<SourceSlot> physical=[];
        List<Stack?> items=[];
        List<string> reasons=[];
        for(int page=0;page<ArmoryPages.Length;page++)
        {
            var type=(InventoryType)ArmoryPages[page];
            var container=manager->GetInventoryContainer(type);
            var sorter=ArmorySorter(order,type);
            string label=ArmoryNames[page];
            if(container==null || !container->IsLoaded || container->Size is <=0 or >100 || sorter==null ||
               sorter->InventoryType!=type || sorter->SortFunctionIndex!=-1 || sorter->Items.LongCount!=container->Size)
                throw new InvalidOperationException($"{label}格位未就绪，请打开兵装库后重试。"+
                    $" 容量 {(container==null?0:container->Size)} · 映射 {(sorter==null?0:sorter->Items.LongCount)}");
            int count=(int)container->Size;
            parts.Add(new(label,items.Count,count));
            for(int i=0;i<count;i++)
            {
                var loc=sorter->Items[i].Value;
                if(loc==null || loc->Page!=0 || loc->Slot>=count)throw new InvalidOperationException($"{label}显示顺序未就绪。");
                var p=container->GetInventorySlot(loc->Slot);
                if(p==null || p->IsSymbolic)throw new InvalidOperationException($"{label}库存暂不可用。");
                physical.Add(new(page,loc->Slot));
                if(p->ItemId==0){items.Add(null);reasons.Add("");continue;}
                uint id=p->GetBaseItemId();
                if(id==0 || p->Quantity!=1)throw new InvalidOperationException($"{label}装备数量或编号异常。");
                if(!seen.Add(id))duplicates.Add(id);
                var x=Make(id,p->IsHighQuality(),1,(p->Flags & ~InventoryItem.ItemFlags.HighQuality)!=0);
                string reason=ArmoryLayout.Protection(x,settings,Info(id),
                    ArmoryLayout.Registered(id,registered) || sets->IsItemRegisteredToGearset(p),equipped.Contains(id),false,
                    p->GetMateriaCount()!=0 || p->GetGlamourId()!=0 || p->GetStain(0)!=0 || p->GetStain(1)!=0,
                    p->SpiritbondOrCollectability>=10000,kit.ContainsKey(id) || supplyTree.Needs.ContainsKey(id));
                items.Add(x with{Locked=reason!=""});reasons.Add(reason);
            }
        }
        for(int i=0;i<items.Count;i++)
            if(items[i] is {Locked:false} item && duplicates.Contains(item.Id))
            {items[i]=item with{Locked=true};reasons[i]="同款多件";}
        displayOrders[ArmoryLayout.Key]=DisplayOrder.Create(parts.Select(p=>p.Length).ToArray(),physical.ToArray())??
            throw new InvalidOperationException("兵装库显示顺序有重复，已停止。");
        return new(parts.ToArray(),items.ToArray(),reasons.ToArray());
    }

    private unsafe void GuardArmoryDeposit(Transfer move)
    {
        var id=move.Item.Id;
        var p=SingleGear(id,true);
        if(p==null || !Bag.Contains((Inv)p->Container) || p->IsHighQuality()!=move.Item.Hq ||
            ArmoryLayout.Registered(id,RegisteredGear()) || settings.GearProtected(id) || sessionLocks.Contains(id) ||
            settings.KitGoals().ContainsKey(id) || settings.Targets.ContainsKey(id) || supplyTree.Needs.ContainsKey(id) ||
            !settings.Accepts(move.Item,move.To.Key,Info(id)))
            throw new InvalidOperationException("中转装备、套装或存放规则已变化，已停止入库。");
    }
}
