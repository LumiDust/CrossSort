using Dalamud.Memory;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private static unsafe int DesynthRow(AgentSalvage* agent,AddonSalvageItemSelector* menu,LoopItemSlot target)
    {
        const AgentSalvage.SalvageItemCategory bag=AgentSalvage.SalvageItemCategory.InventoryEquipment;
        if(agent->SelectedCategory!=bag || menu->SelectedCategory!=bag || agent->ItemList==null ||
           agent->ItemCount is 0 or >140 || menu->ItemCount!=agent->ItemCount)return -1;
        var state=PlayerState.Instance();
        int found=-1;
        for(int i=0;i<agent->ItemCount;i++)
        {
            ref var entry=ref agent->ItemList[i];
            if((int)entry.InventoryType!=target.Bag || entry.InventorySlot!=target.Slot)continue;
            if(found>=0 || entry.ItemId!=target.Id || entry.Quantity!=1 ||
               entry.ClassJob is <8 or >15 || state==null || !(state->GetDesynthesisLevel(entry.ClassJob)>0))
                throw new InvalidOperationException("分解行、物品或分解职业不符。");
            found=i;
        }
        return found;
    }

    private unsafe string LoopDesynth(InventoryManager* inv,LoopItemRun run,long now)
    {
        var agent=AgentSalvage.Instance();
        if(agent==null)return "failed:分解接口不可用。";
        if(run.Step==LoopItemStep.Prepare && run.Menu==0)
        {
            if(agent->IsAgentActive() || Visible("SalvageItemSelector"))return "failed:已有分解操作。";
            run.Enter(LoopItemStep.Selector,now);
            agent->Show();
            return "running";
        }
        var menu=(AddonSalvageItemSelector*)Ready("SalvageItemSelector");
        if(run.Step==LoopItemStep.Selector)
        {
            if(menu==null || !agent->IsAgentActive())return "running";
            if(agent->GetAddonId()!=menu->Id)return "failed:无法确认分解窗口来源。";
            run.Menu=(nint)menu;run.MenuId=menu->Id;
        }
        if(menu==null || run.Menu!=(nint)menu || run.MenuId!=menu->Id || !agent->IsAgentActive())
            return "failed:分解列表已关闭或替换。";
        if(run.Step is LoopItemStep.Prepare or LoopItemStep.Selector)
        {
            agent->SelectedCategory=AgentSalvage.SalvageItemCategory.InventoryEquipment;
            agent->ItemListRefresh(false);
            run.Enter(LoopItemStep.Select,now);
            return "running";
        }
        if(!ActionIdle() || CofferInventoryBusy() || BlockingReason()!="" || InventoryConflict()!="" ||
           inv->GetEmptySlotsInBag()<3 || SelectLoopItem(inv,run)!=run.Selected)
            return "failed:分解前角色、物品、物理槽位或保护规则已变化。";
        var row=DesynthRow(agent,menu,run.Selected);
        if(run.Step==LoopItemStep.Select)
        {
            if(row<0)return "running";
            run.Row=row;
            run.WarningDialog=0;
            run.Enter(LoopItemStep.Confirm,now);
            AtkValue* args=stackalloc AtkValue[2];
            args[0]=default;args[1]=default;
            args[0].SetInt(12);args[1].SetInt(row);
            menu->FireCallback(2,args,true);
            return "running";
        }
        var dialog=(AddonSalvageDialog*)Ready("SalvageDialog");
        if(dialog==null)return "running";
        // 国服 SalvageDialog.uld 的 8 是原道具名，25 是单件分解按钮。
        var name=dialog->GetTextNodeById(8);
        var selected=&agent->DesynthItemSlot;
        var button=dialog->DesynthesizeButton;
        if(run.Step!=LoopItemStep.Confirm || run.Row!=row ||
           selected->ItemId!=run.Id || (int)selected->Container!=run.Selected.Bag || selected->Slot!=run.Selected.Slot ||
           selected->Quantity!=1 || selected->Flags!=0 || selected->IsSymbolic ||
           run.WarningDialog!=0 && run.WarningDialog!=dialog->Id ||
           name==null || name->GetText().Value==null ||
           MemoryHelper.ReadSeStringNullTerminated((nint)name->GetText().Value).TextValue!=Name(run.Id) ||
           button==null || button->OwnerNode==null || button->OwnerNode->NodeId!=25)
            return "failed:分解确认窗口、物品或单件模式不符，未确认。";
        AtkComponentNode* warning=null;
        foreach(ref readonly var option in dialog->Checkboxes)
        {
            var box=option.Checkbox;
            if(option.Type==SalvageDialogCheckboxType.BulkDesynth)
            {
                if(option.IsCheckedCached || box!=null && box->IsChecked)return "failed:不允许批量分解。";
                continue;
            }
            if(box==null || box->OwnerNode==null || !box->OwnerNode->IsVisible())continue;
            if(option.Type==SalvageDialogCheckboxType.Warning)
            {
                // 国服 Addon 1831 仅指已核实的副本掉落。镶嵌、收藏品等其他警告均拒绝。
                if(Info(run.Id).Rarity is not (2 or 3) || box->ButtonTextNode==null ||
                   box->ButtonTextNode->GetText().Value==null ||
                   MemoryHelper.ReadSeStringNullTerminated((nint)box->ButtonTextNode->GetText().Value).TextValue!="分解珍稀及独占道具")
                    return "failed:出现未授权的分解警告。";
                if(!option.IsCheckedCached || !box->IsChecked)
                {
                    if(!box->IsEnabled || warning!=null || run.WarningDialog!=0)return "failed:未能核实单件掉落提示。";
                    warning=box->OwnerNode;
                }
            }
            else if(option.Type!=SalvageDialogCheckboxType.GuaranteeNQ)return "failed:未知的分解选项。";
        }
        if(warning!=null)
        {
            run.WarningDialog=dialog->Id;
            CompanyClick(&dialog->AtkUnitBase,warning);
            return "running";
        }
        if(!button->IsEnabled)return "failed:分解按钮不可用。";
        run.Enter(LoopItemStep.Result,now);
        CompanyClick(&dialog->AtkUnitBase,button->OwnerNode);
        return "running";
    }

    private Dictionary<uint,int> LoopBoxDrops(LoopItemRun run,Dictionary<uint,int> after)
    {
        var items=data.GetExcelSheet<Item>();
        var source=items.GetRow(run.Id);
        int level=LoopItemsRules.BoxLevel(source.Description.ToString());
        int slot=LoopItemsRules.BoxSlot(source.Name.ToString());
        bool pair=source.Rarity is 2 or 3 || slot==13 && run.Job is 1 or 19;
        var job=source.Rarity==1?CurrentJob():"骑士";
        int seen=0;
        Dictionary<uint,int> drops=[];
        foreach(var (id,count) in after)
        {
            int gained=count-run.Before.GetValueOrDefault(id);
            if(gained<=0)continue;
            if(gained!=1 || items.GetRowOrDefault(id) is not {} item || item.LevelItem.RowId!=level ||
               item.ClassJobCategory.ValueNullable is not {} roles ||
               !roles.Name.ToString().Split(' ',StringSplitOptions.RemoveEmptyEntries).Contains(job))
                throw new InvalidOperationException("开箱后出现不符的物品、职业或品级。");
            int part=(int)item.EquipSlotCategory.RowId;
            if(pair?part is not (1 or 2):part!=slot)
                throw new InvalidOperationException("开箱后装备部位不符。");
            seen|=1<<part;
            drops.Add(id,1);
        }
        if(pair?seen!=6 || drops.Count!=2:drops.Count!=1)drops.Clear();
        return drops;
    }

    private unsafe string LoopItemResult(InventoryManager* inv,LoopItemRun run,long now)
    {
        if(CofferInventoryBusy() || Visible("SalvageDialog"))return "running";
        var selected=run.Selected;
        var original=&LoopContainer(inv,(InventoryType)selected.Bag)->Items[selected.Slot];
        if(original->ItemId==run.Id)return "running";
        var after=LoopItemCounts(inv);
        Dictionary<uint,int> drops=[];
        var result=Ready("SalvageResult");
        if(run.Open)drops=LoopBoxDrops(run,after);
        else
        {
            if(result==null)return "running";
            var agent=AgentSalvage.Instance();
            if(agent==null || !agent->IsSalvageResultAddonOpen || agent->DesynthItemId!=run.Id)
                return "failed:分解结果窗口与原物品不符。";
            foreach(ref readonly var entry in agent->DesynthResults)
            {
                if(entry.ItemId==0 || entry.Quantity==0)continue;
                if(entry.Quantity<0 || entry.ItemId>=2000000)return "failed:分解产物数量或编号异常。";
                uint id=entry.ItemId%1000000;
                drops[id]=checked(drops.GetValueOrDefault(id)+entry.Quantity);
            }
        }
        if(!LoopItemsRules.Delta(run.Before,after,run.Id,drops))return "running";
        run.Completed++;
        run.Enter(LoopItemStep.Settling,now);
        if(!run.Open)result->Close(true);
        log.Information($"CrossSort 循环已核实{(run.Open?"开箱":"分解")} #{run.Id} · {run.Completed}/{run.Limit}");
        return "running";
    }
}
