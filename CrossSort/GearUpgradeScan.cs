using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    // CrossSort.Gear.V1.Recommend 只读。调用方负责复核来源、目标和实际换装。
    private unsafe string RecommendGear(string request)
    {
        try
        {
            if(!framework.IsInFrameworkUpdateThread)return "busy";
            if(!IpcReady || !GearUpgradePlan.Accepts(request,character,player.ClassJob.RowId))return "unavailable";
            if(IpcBusy)return "busy";
            var plan=ScanGearUpgrades(InventoryManager.Instance());
            return plan.Next?.Encode()??"none";
        }
        catch(InvalidOperationException){return "unavailable";}
        catch(Exception e){log.Warning(e,"无法读取当前职业的装备提升。");return "unavailable";}
    }

    private unsafe GearUpgradePlan ScanGearUpgrades(InventoryManager* inv)
    {
        if(!framework.IsInFrameworkUpdateThread || !IpcReady || inv==null ||
           InventoryManager.MemberFunctionPointers.CanEquip==null)
            throw new InvalidOperationException("无法核实当前职业可穿的装备。");
        var state=PlayerState.Instance();
        uint job=player.ClassJob.RowId;
        int level=player.Level;
        if(state==null || !state->IsLoaded || state->ContentId!=character || job is 0 or >255 ||
           state->CurrentClassJobId!=job || level<=0 || state->CurrentLevel!=level || state->IsLevelSynced ||
           state->Race==0 || state->Sex>1 || data.GetExcelSheet<ClassJob>().GetRowOrDefault(job) is not {} role)
            throw new InvalidOperationException("无法核实角色、职业或等级。");
        var stamp=Interlocked.Read(ref lastInventoryChange);
        int cap=data.GetExcelSheet<ParamGrow>().GetRowOrDefault((uint)level)?.ItemLevelSync??0;
        var sheet=data.GetExcelSheet<Item>();
        var plan=new GearUpgradePlan();
        var worn=LoopContainer(inv,InventoryType.EquippedItems);
        if(worn->Type!=InventoryType.EquippedItems || worn->Size<plan.Equipped.Length || worn->Items[0].ItemId==0)
            throw new InvalidOperationException("无法核实当前穿戴或主手。");
        for(int i=0;i<plan.Equipped.Length;i++)
        {
            var slot=&worn->Items[i];
            if(i==5 || slot->ItemId==0)continue;
            if(slot->IsSymbolic || slot->Container!=worn->Type || slot->Slot!=i ||
               sheet.GetRowOrDefault(slot->GetBaseItemId()) is not {} row)
                throw new InvalidOperationException("当前穿戴的装备数据不完整。");
            plan.Wear(i,slot->GetItemId(),row.EquipSlotCategory.RowId,GearUpgradePlan.Level(row,cap));
        }

        foreach(var page in EquipmentPages)
        {
            if(page==InventoryType.EquippedItems)continue;
            var bag=LoopContainer(inv,page);
            if(bag->Type!=page)throw new InvalidOperationException("背包或兵装库页码不符。");
            for(int i=0;i<bag->Size;i++)
            {
                var slot=&bag->Items[i];
                if(slot->ItemId==0)continue;
                if(slot->IsSymbolic || slot->Container!=page || slot->Slot!=i ||
                   sheet.GetRowOrDefault(slot->GetBaseItemId()) is not {} row)
                    throw new InvalidOperationException("无法核实背包或兵装库的物品。");
                if(!GearUpgradePlan.Eligible(row,job,role.ClassJobParent.RowId,level))continue;
                uint category=row.EquipSlotCategory.RowId;
                if(!GearUpgradePlan.MatchesPage(page,category))
                    throw new InvalidOperationException("兵装库页码与装备部位不符。");
                if(InventoryManager.CanEquip(row.RowId,state->Race,state->Sex,(ushort)level,
                    (byte)job,state->GrandCompany,0,null)!=0)continue;
                var flags=slot->Flags;
                bool hq=(flags&InventoryItem.ItemFlags.HighQuality)!=0;
                bool usable=slot->Condition>0 && slot->Quantity==1 && (!hq || row.CanBeHq) &&
                    (flags&~(InventoryItem.ItemFlags.HighQuality|InventoryItem.ItemFlags.CompanyCrestApplied))==0 &&
                    slot->GetItemId()==row.RowId+(hq?1_000_000u:0);
                plan.Consider(page,i,slot->GetItemId(),category,GearUpgradePlan.Level(row,cap),row.IsUnique,usable);
            }
        }
        if(stamp!=Interlocked.Read(ref lastInventoryChange) || !IpcReady || player.ClassJob.RowId!=job || player.Level!=level)
            throw new InvalidOperationException("职业、等级或库存已变化，请重试。");
        return plan;
    }
}
