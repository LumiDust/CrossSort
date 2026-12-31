using Dalamud.Game.ClientState.Conditions;
using Dalamud.Memory;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private enum MateriaStep { Opening,Scan,Confirm,Verify,Closing }
    private sealed class MateriaRun(ulong owner,uint territory,uint job)
    {
        internal readonly ulong Owner=owner;
        internal readonly uint Territory=territory,Job=job;
        internal MateriaStep Step;
        internal long Next,Deadline;
        internal nint Window;
        internal ushort WindowId;
        internal int CompletedSlots;
        internal LoopMateriaPiece Selected;
        internal Dictionary<uint,int> Before=[];
        internal void Enter(MateriaStep step,long now)
        {
            Step=step;
            Next=now+250;
            Deadline=now+12000;
        }
    }

    private MateriaRun? loopMateria;
    private HashSet<uint>? loopMateriaIds;

    private unsafe void ResetLoopMateria()
    {
        var run=loopMateria;
        loopMateria=null;
        if(run==null || run.Step is MateriaStep.Opening or MateriaStep.Closing ||
            !framework.IsInFrameworkUpdateThread || !IpcReady || run.Owner!=player.ContentId ||
            run.Territory!=client.TerritoryType || run.Job!=player.ClassJob.RowId || gui.GameUiHidden)return;
        try
        {
            var menu=Ready("Materialize");
            var agent=AgentMaterialize.Instance();
            if(menu==null || (nint)menu!=run.Window || menu->Id!=run.WindowId || UnsafeWindow() ||
                agent==null || !agent->IsAgentActive() || agent->GetAddonId()!=menu->Id || agent->Category!=0)return;
            // 只撤销由本轮选中且尚未确认的装备，不回应通用确认框，不重试已发出的请求。
            if(Visible("MaterializeDialog"))
            {
                var dialog=(AddonMaterializeDialog*)Ready("MaterializeDialog");
                if(run.Step!=MateriaStep.Confirm || dialog==null || dialog->NoButton==null ||
                    !dialog->NoButton->IsEnabled || !MateriaDialogMatches(dialog,agent,run.Selected))return;
                CompanyClick(&dialog->AtkUnitBase,dialog->NoButton->OwnerNode);
                if(Visible("MaterializeDialog"))return;
                menu=Ready("Materialize");
            }
            if(menu!=null && (nint)menu==run.Window && menu->Id==run.WindowId)menu->Close(true);
        }
        catch(Exception e){log.Warning(e,"精炼已停止，请人工检查剩余窗口");}
    }

    private static unsafe LoopMateriaPiece EquippedPiece(InventoryItem* item)
    {
        if(item==null || item->ItemId==0 || item->Quantity!=1 || item->IsSymbolic ||
            item->Container!=InventoryType.EquippedItems)return default;
        return new(item->Slot,item->ItemId,(item->Flags&InventoryItem.ItemFlags.HighQuality)!=0,
            item->CrafterContentId,item->SpiritbondOrCollectability);
    }

    private static unsafe bool HasBondedGear(InventoryContainer* equipped)
    {
        for(int i=0;i<=12;i++)
            if(EquippedPiece(&equipped->Items[i]).Eligible)return true;
        return false;
    }

    private unsafe bool MateriaDialogMatches(AddonMaterializeDialog* dialog,AgentMaterialize* agent,LoopMateriaPiece selected)
    {
        if(dialog->ItemName==null || dialog->ItemName->GetText().Value==null ||
            !selected.Eligible || EquippedPiece(agent->SelectedItem)!=selected)return false;
        var text=MemoryHelper.ReadSeStringNullTerminated((nint)dialog->ItemName->GetText().Value).TextValue;
        return LoopMateriaRules.Matches(data.GetExcelSheet<Item>().GetRow(selected.Id).Name.ToString(),text,selected.Hq);
    }

    private unsafe Dictionary<uint,int> ReadLoopMateria(InventoryManager* manager)
    {
        if(loopMateriaIds==null)
        {
            var ids=new HashSet<uint>();
            foreach(var row in data.GetExcelSheet<Materia>())
                foreach(var item in row.Item)
                    if(item.RowId!=0)ids.Add(item.RowId);
            if(ids.Count==0)throw new InvalidOperationException("魔晶石数据不可用。");
            loopMateriaIds=ids;
        }
        Dictionary<uint,int> counts=[];
        for(int page=0;page<4;page++)
        {
            var bag=manager->GetInventoryContainer((InventoryType)page);
            if(bag==null || !bag->IsLoaded || bag->Size!=35 || bag->Items==null)
                throw new InvalidOperationException("背包尚未加载。");
            for(int i=0;i<bag->Size;i++)
            {
                var item=&bag->Items[i];
                if(!loopMateriaIds.Contains(item->ItemId))continue;
                counts[item->ItemId]=checked(counts.GetValueOrDefault(item->ItemId)+item->Quantity);
            }
        }
        return counts;
    }

    private static unsafe void MateriaCallback(AtkUnitBase* menu,int action,int index)
    {
        AtkValue* args=stackalloc AtkValue[2];
        args[0]=default;args[1]=default;
        args[0].SetInt(action);args[1].SetInt(index);
        menu->FireCallback(2,args,action==2);
    }

    private unsafe string TickLoopMateria(LoopAccess access)
    {
        if(!framework.IsInFrameworkUpdateThread || !IpcReady || gui.GameUiHidden ||
            condition.Any(ConditionFlag.InCombat,ConditionFlag.BoundByDuty,ConditionFlag.BoundByDuty56,
                ConditionFlag.BoundByDuty95,ConditionFlag.Unconscious) ||
            typeof(InventoryManager).Assembly.GetName().Version is not {Major:7,Minor:58})
            return "failed:当前角色、游戏状态或客户端版本不支持精炼。";
        var now=Environment.TickCount64;
        var run=loopMateria;
        if(run!=null)
        {
            if(run.Owner!=player.ContentId || run.Territory!=client.TerritoryType || run.Job!=player.ClassJob.RowId)
                return "failed:精炼期间角色、区域或职业已改变。";
            if(now>=run.Deadline)return $"failed:精炼等待超时（{run.Step}），请检查装备与背包。";
            if(now<run.Next)return "running";
            run.Next=now+150;
        }
        var manager=InventoryManager.Instance();
        var equipped=manager==null?null:manager->GetInventoryContainer(InventoryType.EquippedItems);
        if(equipped==null || !equipped->IsLoaded || equipped->Items==null || equipped->Size<13 || equipped->Items[0].ItemId==0)
            return "running";
        var agent=AgentMaterialize.Instance();
        if(run==null)
        {
            if(!HasBondedGear(equipped))return "succeeded";
            if(!QuestManager.IsQuestComplete(66174u))return "failed:尚未解锁精炼魔晶石。";
            if(manager->GetEmptySlotsInBag() is 0 or >140)return "failed:精炼前请至少留一个背包空格。";
            if(agent==null || agent->IsAgentActive() || Visible("Materialize") || Visible("MaterializeDialog") ||
                Visible("Repair") || BellOpen() || BlockingReason()!="")return "failed:请先结束当前交互再精炼。";
            if(!ActionIdle() || CofferInventoryBusy())return "running";
            var actions=ActionManager.Instance();
            if(actions==null || !actions->UseAction(ActionType.GeneralAction,14))return "failed:未能打开精炼魔晶石窗口。";
            loopMateria=new(player.ContentId,client.TerritoryType,player.ClassJob.RowId);
            loopMateria.Enter(MateriaStep.Opening,now);
            return "running";
        }

        var menu=Ready("Materialize");
        if(run.Step==MateriaStep.Closing)return !Visible("Materialize") && !Visible("MaterializeDialog")?"succeeded":"running";
        if(UnsafeWindow() || Visible("SelectString") || Visible("Talk") || Visible("Repair") ||
            (Visible("MaterializeDialog") && run.Step is not (MateriaStep.Confirm or MateriaStep.Verify)))
            return "failed:精炼时出现意外窗口，未继续。";
        if(agent==null || menu==null || !agent->IsAgentActive())
            return run.Step==MateriaStep.Opening?"running":"failed:精炼窗口已关闭。";
        if(menu->Id==0 || agent->GetAddonId()!=menu->Id)return "failed:未能核实精炼窗口。";
        if(run.Step==MateriaStep.Opening)
        {
            run.Window=(nint)menu;
            run.WindowId=menu->Id;
            run.Enter(MateriaStep.Scan,now);
            MateriaCallback(menu,1,0); // 只选择已装备页。
            return "running";
        }
        if(run.Window!=(nint)menu || run.WindowId!=menu->Id || agent->Category!=0)
            return "failed:精炼窗口或装备分页已切换。";
        if(run.Step==MateriaStep.Scan)
        {
            if(!ActionIdle() || CofferInventoryBusy())return "running";
            if(!access.CanExtract(run.CompletedSlots) || !HasBondedGear(equipped))
            {
                run.Enter(MateriaStep.Closing,now);
                menu->Close(true);
                return "running";
            }
            if(manager->GetEmptySlotsInBag() is 0 or >140)return "failed:背包没有精炼所需空位。";
            if(agent->ItemCount is <1 or >14 || agent->ItemArraySorted==null)return "running";
            for(int row=0;row<agent->ItemCount;row++)
            {
                var entry=agent->ItemArraySorted[row];
                if(entry==null)continue;
                var piece=EquippedPiece(entry->Item);
                if(!piece.Eligible || EquippedPiece(&equipped->Items[piece.Slot])!=piece)continue;
                if((run.CompletedSlots&(1<<piece.Slot))!=0)return "failed:已精炼部位再次满精炼，已停止。";
                run.Selected=piece;
                run.Enter(MateriaStep.Confirm,now);
                MateriaCallback(menu,2,row);
                break;
            }
            return "running";
        }
        var selected=run.Selected;
        var current=EquippedPiece(&equipped->Items[selected.Slot]);
        if(run.Step==MateriaStep.Confirm)
        {
            var dialog=(AddonMaterializeDialog*)Ready("MaterializeDialog");
            if(dialog==null || dialog->ItemName==null || dialog->ItemName->GetText().Value==null ||
                dialog->YesButton==null || !dialog->YesButton->IsEnabled)return "running";
            if(!access.CanExtract(run.CompletedSlots) || current!=selected || !MateriaDialogMatches(dialog,agent,selected) ||
                manager->GetEmptySlotsInBag() is 0 or >140)
                return "failed:精炼确认页、装备、精炼度或空位不符，未确认。";
            if(CofferInventoryBusy())return "running";
            run.Before=ReadLoopMateria(manager);
            run.Enter(MateriaStep.Verify,now);
            CompanyClick(&dialog->AtkUnitBase,dialog->YesButton->OwnerNode);
            return "running";
        }
        if(Visible("MaterializeDialog") || CofferInventoryBusy())return "running";
        var result=LoopMateriaRules.Check(selected,current,run.Before,ReadLoopMateria(manager));
        if(result==LoopMateriaResult.Invalid)return "failed:精炼后装备或魔晶石数量异常，请人工核实。";
        if(result==LoopMateriaResult.Pending)return "running";
        log.Information($"CrossSort 已核实精炼 {selected.Id} · 部位 {selected.Slot} · 精炼度 {current.Bond} · 魔晶石 +1");
        run.CompletedSlots|=1<<selected.Slot;
        run.Enter(MateriaStep.Scan,now);
        return "running";
    }
}
