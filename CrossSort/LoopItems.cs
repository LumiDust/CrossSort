using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private enum LoopItemStep { Prepare,Selector,Select,Confirm,Result,Settling,Closing }
    private sealed class LoopItemRun(ulong owner,uint zone,uint job,bool open,uint id,int limit,DesynthOptions? options,
        bool protectRecommended)
    {
        internal readonly ulong Owner=owner;
        internal readonly uint Zone=zone,Job=job,Target=id;
        internal uint Id=>Target!=0?Target:Selected.Id;
        internal readonly DesynthOptions? Options=options;
        internal readonly DesynthRecommendation? Recommended=protectRecommended?new():null;
        internal AgentSalvage.SalvageItemCategory Category=options?.Next(-1)??AgentSalvage.SalvageItemCategory.InventoryEquipment;
        internal readonly bool Open=open;
        internal readonly int Limit=limit;
        internal int Completed;
        internal LoopItemStep Step;
        internal long Deadline,Next;
        internal nint Menu;
        internal ushort MenuId;
        internal int Row;
        internal ushort WarningDialog;
        internal bool SentQuality;
        internal ushort DialogId;
        internal nint Dialog;
        internal LoopItemSlot Selected;
        internal Dictionary<uint,int> Before=[];
        internal void Enter(LoopItemStep step,long now)
        {
            if(step is LoopItemStep.Prepare or LoopItemStep.Confirm)Recommended?.Reset();
            Step=step;Deadline=now+15000;Next=now+200;
        }
    }

    private LoopItemRun? loopItems;
    private string? loopItemsResult;

    private unsafe void ResetLoopItems()
    {
        var run=loopItems;
        loopItems=null;loopItemsResult=null;
        // 只清理由本次任务打开且仍然空闲的列表，不处理遗留确认框或结果框。
        if(run==null || run.Menu==0 || run.Step is not (LoopItemStep.Prepare or LoopItemStep.Select or LoopItemStep.Settling) ||
           !framework.IsInFrameworkUpdateThread || !IpcReady || player.ContentId!=run.Owner || client.TerritoryType!=run.Zone ||
           UnsafeWindow() || Visible("SalvageResult") || Visible("SalvageAutoDialog"))return;
        var menu=Ready("SalvageItemSelector");
        if(menu!=null && (nint)menu==run.Menu && menu->Id==run.MenuId)menu->Close(true);
    }

    private bool LoopItemAllowed(bool open,uint itemId,bool housing=false)
    {
        if(itemId is 0 or >=1000000 || data.GetExcelSheet<Item>().GetRowOrDefault(itemId) is not {} row ||
           !(housing?LoopItemsRules.Housing(row):LoopItemsRules.Candidate(row,open)) || ReservedGear(itemId))return false;
        var info=Info(itemId);
        return info.Icon!=0 && !info.Shop && !info.Ultimate && !info.Glamour &&
            RelicWeapons.Identify(row,info.Name)==0;
    }

    private static unsafe InventoryContainer* LoopContainer(InventoryManager* inv,InventoryType page)
    {
        var bag=inv->GetInventoryContainer(page);
        if(bag==null || !bag->IsLoaded || bag->Items==null || bag->Size is 0 or >140 ||
           (uint)page<4 && bag->Size!=35)
            throw new InvalidOperationException("无法核实主背包、兵装库或水晶库存。");
        return bag;
    }

    private static unsafe Dictionary<uint,int> LoopItemCounts(InventoryManager* inv)
    {
        Dictionary<uint,int> counts=[];
        foreach(var page in EquipmentPages)Count(LoopContainer(inv,page));
        Count(LoopContainer(inv,InventoryType.Crystals));
        return counts;

        void Count(InventoryContainer* bag)
        {
            for(int i=0;i<bag->Size;i++)
            {
                var slot=&bag->Items[i];
                if(slot->ItemId==0 || slot->Quantity==0)continue;
                uint id=slot->GetBaseItemId();
                if(id==0 || slot->Quantity<0)throw new InvalidOperationException("库存数据无效。");
                counts[id]=checked(counts.GetValueOrDefault(id)+slot->Quantity);
            }
        }
    }

    private unsafe LoopItemSlot SelectLoopItem(InventoryManager* inv,LoopItemRun run)
    {
        if(run.Recommended?.Protects(run.Id)==true)return default;
        if(!LoopItemAllowed(run.Open,run.Id))throw new InvalidOperationException("所选物品不符合装备箱或分解保护规则。");
        var sets=RaptureGearsetModule.Instance();
        if(sets==null)throw new InvalidOperationException("无法检查套装。");
        bool registered=ArmoryLayout.Registered(run.Id,RegisteredGear());
        var worn=LoopContainer(inv,InventoryType.EquippedItems);
        bool equipped=false;
        for(int i=0;i<worn->Size;i++)
            if(worn->Items[i].ItemId!=0 && worn->Items[i].GetBaseItemId()==run.Id)equipped=true;
        for(int page=0;page<4;page++)
        {
            var bag=LoopContainer(inv,(InventoryType)page);
            for(int i=0;i<35;i++)
            {
                var p=&bag->Items[i];
                if(p->ItemId!=run.Id || p->IsSymbolic || (int)p->Container!=page || p->Slot!=i)continue;
                var candidate=new LoopItemSlot(p->ItemId,page,i,p->Quantity,p->Condition,p->SpiritbondOrCollectability,
                    p->CrafterContentId,p->Flags!=0 || p->GetMateriaCount()!=0 || p->GetStain(0)!=0 ||
                    p->GetStain(1)!=0 || p->GetGlamourId()!=0);
                if(candidate.Allowed(run.Id,ReservedGear(run.Id),registered || sets->IsItemRegisteredToGearset(p),equipped))
                    return candidate;
            }
        }
        return default;
    }

    private string TickLoopItems(bool open,LoopAccess access,DesynthOptions? options=null)
    {
        if(loopItemsResult!=null)return loopItemsResult;
        try
        {
            var result=AdvanceLoopItems(open,access,options);
            if(result!="running")loopItemsResult=result;
            return result;
        }
        catch(InvalidOperationException ex){return loopItemsResult="failed:"+ex.Message;}
        catch(Exception ex)
        {
            log.Warning(ex,"CrossSort 循环物品操作中止");
            return loopItemsResult="failed:无法核实背包或游戏窗口，未重试。";
        }
    }

    private unsafe string AdvanceLoopItems(bool open,LoopAccess access,DesynthOptions? options)
    {
        if(!framework.IsInFrameworkUpdateThread || !IpcReady || gui.GameUiHidden || client.IsGPosing || client.IsPvP ||
           condition.Any(ConditionFlag.InCombat,ConditionFlag.BoundByDuty,ConditionFlag.BoundByDuty56,
               ConditionFlag.BoundByDuty95,ConditionFlag.Unconscious,ConditionFlag.TradeOpen) ||
           typeof(IDataManager).Assembly.GetName().Version?.Major!=15 ||
           typeof(InventoryManager).Assembly.GetName().Version is not {Major:7,Minor:58})
            return "failed:角色、客户端版本或副本状态不允许处理物品。";
        uint job=player.ClassJob.RowId;
        uint itemId=open?access.CofferId:access.DesynthId;
        int limit=open?access.CofferLimit:access.DesynthLimit;
        bool byCategory=!open && options is {Mask:>0};
        bool protectRecommended=!open && (options?.ProtectRecommended??access.DesynthProtectRecommended);
        if(job==0 || (itemId==0)!=byCategory || limit<(byCategory?0:1) || limit>99)
            return "failed:物品编号、职业或处理上限无效。";
        if(open && !access.CanOpen(job))return "failed:当前职业与指定开箱职业不符，未开箱。";
        if(!open && !byCategory && (data.GetExcelSheet<Item>().GetRowOrDefault(itemId) is not {} item ||
            !access.CanDesynth(item.LevelItem.RowId,item.Rarity)))
            return "failed:指定装备不符合分解的品级或稀有度限制。";
        long now=Environment.TickCount64;
        if(loopItems==null)
        {
            if(Visible("SalvageItemSelector") || Visible("SalvageDialog") || Visible("SalvageResult") ||
               BellOpen() || UnsafeWindow() || BlockingReason()!="")return "failed:请先关闭当前交互窗口。";
            loopItems=new(player.ContentId,client.TerritoryType,job,open,itemId,limit,options,protectRecommended);
            loopItems.Enter(LoopItemStep.Prepare,now);
        }
        var run=loopItems;
        if(run.Owner!=player.ContentId || run.Zone!=client.TerritoryType || run.Job!=job ||
           run.Open!=open || run.Target!=itemId || run.Limit!=limit || run.Options!=options ||
           (run.Recommended!=null)!=protectRecommended)
            return "failed:角色、区域、职业或物品设置发生变化。";
        if(now>=run.Deadline)return $"failed:等待物品操作超时（{run.Step}），请核实库存，未重试。";
        if(now<run.Next)return "running";
        run.Next=now+150;
        if(Visible("SelectYesno") || Visible("SelectString") || Visible("Request") || Visible("Talk") ||
           Visible("SalvageAutoDialog") || Visible("InputNumeric") || Visible("ContextMenu") || BellOpen() ||
           Visible("SalvageDialog") && (open || run.Step is not (LoopItemStep.Confirm or LoopItemStep.Result)) ||
           Visible("SalvageResult") && (open || run.Step!=LoopItemStep.Result) ||
           open && Visible("SalvageItemSelector"))return "failed:检测到无关的操作或确认窗口。";
        var inv=InventoryManager.Instance();
        if(inv==null)return "failed:背包接口不可用。";
        if(run.Step==LoopItemStep.Closing)return Visible("SalvageItemSelector")?"running":"succeeded";
        if(run.Step==LoopItemStep.Result)return LoopItemResult(inv,run,now);
        if(run.Step==LoopItemStep.Settling)
        {
            if(!ActionIdle() || CofferInventoryBusy() || BlockingReason()!="" ||
               now-Interlocked.Read(ref lastInventoryChange)<600)return "running";
            run.Enter(LoopItemStep.Prepare,now);
        }
        if(run.Step==LoopItemStep.Prepare)
        {
            if(!ActionIdle() || CofferInventoryBusy() || BlockingReason()!="" || InventoryConflict()!="")return "running";
            if(limit>0 && run.Completed>=limit)return CloseLoopSelector(run,now);
        }
        if(run.Recommended is {} recommendation && !CheckRecommended(inv,run,recommendation,now))return "running";
        if(run.Step!=LoopItemStep.Prepare || options!=null)return LoopDesynth(inv,run,access,now);
        if((run.Selected=SelectLoopItem(inv,run)).Id==0)return CloseLoopSelector(run,now);
        if(inv->GetEmptySlotsInBag()<(open?2u:3u))return "failed:开箱需留两格，分解需留三格。";
        run.Before=LoopItemCounts(inv);
        if(!open)return LoopDesynth(inv,run,access,now);
        var context=AgentInventoryContext.Instance();
        var actions=ActionManager.Instance();
        if(context==null || actions==null || actions->GetActionStatus(ActionType.Item,itemId)!=0)
            return "failed:当前职业或状态无法使用该装备箱。";
        run.Enter(LoopItemStep.Result,now);
        context->UseItem(itemId,(InventoryType)run.Selected.Bag,(uint)run.Selected.Slot);
        return "running";
    }

    private unsafe string CloseLoopSelector(LoopItemRun run,long now)
    {
        if(run.Open || run.Menu==0)return "succeeded";
        var menu=Ready("SalvageItemSelector");
        if(menu==null || (nint)menu!=run.Menu || menu->Id!=run.MenuId)return "failed:分解列表已切换。";
        run.Enter(LoopItemStep.Closing,now);
        menu->Close(true);
        return "running";
    }
}
