using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace CrossSort;

public sealed partial class Plugin
{
    // Read immediately, even while the last published snapshot is still
    // catching up after a restore. This does not authorize another request.
    private unsafe bool TryReadLiveDresser(ulong owner,out DresserSlot[] items,out string reason)
    {
        items=[];
        try
        {
            reason="当前角色或场景已变化。";
            if(!framework.IsInFrameworkUpdateThread || framework.IsFrameworkUnloading ||
               owner!=character || !DresserOwner || condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51))
                return false;
            reason="请打开投影台并等待列表加载完成。";
            var addon=Ready("MiragePrismPrismBox");
            if(addon==null || addon->Id==0)return false;
            var agent=AgentMiragePrismPrismBox.Instance();
            if(agent==null || !agent->IsAgentActive() || agent->GetAddonId()!=addon->Id ||
               ReadDresser() is not {} current || owner!=character || Ready("MiragePrismPrismBox")!=addon)return false;
            items=current;reason="";
            return true;
        }
        catch(Exception ex)
        {
            reason="无法核实投影台，请重新打开后检查。";
            log.Warning(ex,"CrossSort 核对投影台失败");
            return false;
        }
    }

    // Exactly one physical slot. A true result means only that a request was
    // sent. The caller must separately verify removal AND receipt in the bag.
    private unsafe bool TryRestoreDresser(ulong owner,DresserSlot expected,out string reason)
    {
        reason=expected.RestoreBlock;
        if(reason!="")return false;
        try
        {
            reason="当前角色或游戏状态不允许取出。";
            if(!framework.IsInFrameworkUpdateThread || framework.IsFrameworkUnloading || owner!=character ||
               !DresserOwner || gui.GameUiHidden || client.IsGPosing || client.IsPvP ||
               condition.Any(ConditionFlag.InCombat,ConditionFlag.TradeOpen,ConditionFlag.Casting,
                   ConditionFlag.Unconscious,ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51))return false;
            reason="装备已被保护。";
            if(settings.GearProtected(expected.Id) || sessionLocks.Contains(expected.Id))return false;
            reason=InventoryConflict();
            if(reason!="")return false;
            reason="请先结束其他道具操作，关闭确认框、模板编辑或套装窗口。";
            if(UnsafeWindow() || Visible("SelectString") || Visible("Talk") || Visible("Request") ||
               Visible("MiragePrismMiragePlate") || Visible("MiragePrismMiragePlateConfirm") ||
               Visible("MiragePrismPrismSetConvert") || Visible("MiragePrismPrismSetConvertC") ||
               SorterBusy("bag"))return false;
            var inventoryManager=InventoryManager.Instance();
            if(inventoryManager==null)return false;
            foreach(ref var op in inventoryManager->PendingOperations)if(!op.IsEmpty)return false;

            if(!TryReadLiveDresser(owner,out var items,out reason))return false;
            reason="投影台格位、物品或保护状态已变化，请重新核对。";
            if(dresserCache is not {} cache || !cache.CanRestore(expected,items))return false;
            var manager=MirageManager.Instance();
            var addon=Ready("MiragePrismPrismBox");
            int slot=expected.Slot;
            if(addon==null || addon->NumBlockingAddons!=0 || manager==null || !manager->PrismBoxLoaded ||
               manager->PrismBoxItemIds[slot]!=expected.Id+(expected.Hq==true?1_000_000u:0u) ||
               manager->PrismBoxStain0Ids[slot]!=0 || manager->PrismBoxStain1Ids[slot]!=0 ||
               DresserPlates(manager)?.Contains(expected.Id)!=false || owner!=character || !DresserOwner)return false;

            cache.ResetObservation();nextDresserRead=0;
            bool sent=manager->RestorePrismBoxItem((uint)slot);
            reason=sent?"":"游戏未接受取出请求，请核对背包空间和独占物品。";
            return sent;
        }
        catch(Exception ex)
        {
            reason="取出结果未确认，请检查投影台和背包。";
            log.Warning(ex,"CrossSort 投影台取出未确认");
            return false;
        }
    }
}
