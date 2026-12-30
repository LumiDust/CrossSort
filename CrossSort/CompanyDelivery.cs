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
    private enum DeliveryStep { Menu,List,Scan,Reward,Verify,Close,Leave }
    private sealed record DeliveryItem(int Row,uint Id,InventoryType Page,int Slot,int Reward,int Seals,int Free,string Name);
    private sealed class DeliveryRun
    {
        internal DeliveryStep Step;
        internal ushort Window;
        internal DeliveryItem? Selected;
        internal int Count;
        internal long Deadline;
        internal void Wait(DeliveryStep next)
        {
            Step=next;
            Deadline=Environment.TickCount64+10000;
        }
    }
    private DeliveryRun? companyDelivery;

    private unsafe DeliveryItem? DeliveryCandidate(AddonGrandCompanySupplyList* list,CompanyPermissions access,byte gc)
    {
        var agent=AgentGrandCompanySupply.Instance();
        var inv=InventoryManager.Instance();
        if(inv==null || agent==null || !agent->IsAgentActive() || agent->ItemArray==null ||
           agent->OrderedItemArrayIndexes==null || agent->NumItems is <11 or >1000 ||
           list->SelectedTab!=2 || list->SelectedFilter!=2 || list->ExpertDeliveryList==null)
            throw new InvalidOperationException("请确认筹备稀有品页已选「隐去兵装库中的物品」。");
        var rows=list->ExpertDeliveryList->ListLength;
        if(rows<0 || rows>140 || rows>agent->NumItems)throw new InvalidOperationException("筹备列表长度异常。");
        int balance=checked((int)inv->GetCompanySeals(gc)),cap=checked((int)inv->GetMaxCompanySeals(gc));
        int free=checked((int)inv->GetEmptySlotsInBag());
        var registered=RegisteredGear();
        int row=0;
        DeliveryItem? candidate=null;
        HashSet<int> seen=[];
        foreach(int index in agent->OrderedItemArrayIndexesSpan)
        {
            if(index<0 || index>=agent->NumItems || !seen.Add(index))
                throw new InvalidOperationException("筹备列表排序异常。");
            ref var entry=ref agent->ItemArraySpan[index];
            if(index<11 || entry.ItemLocation!=1)continue;
            int visibleRow=row++;
            if(candidate!=null || !access.DeliveryIds.Contains(entry.ItemId) || entry.IsHighQuality ||
               entry.IsArmouryGearsetItem || entry.Slot>=35 || (uint)entry.Inventory>3)continue;
            var item=data.GetExcelSheet<Item>().GetRowOrDefault(entry.ItemId);
            if(item is not {} info || info.Name.IsEmpty || info.EquipSlotCategory.RowId==0 ||
               RelicWeapons.Identify(info,info.Name.ToString())!=0)continue;
            InventoryItem* slot;
            try{slot=SingleGear(entry.ItemId,true);}
            catch(InvalidOperationException){continue;} // 包含重复件、已穿戴、染色、投影、镶嵌或受保护装备。
            if(slot==null || slot->ItemId!=entry.ItemId || slot->Container!=entry.Inventory || slot->Slot!=entry.Slot)continue;
            if(!CompanyTask.CanDeliver(access,entry.ItemId,(int)entry.Inventory,entry.Slot,slot->Quantity,
               ReservedGear(entry.ItemId) || ArmoryLayout.Registered(entry.ItemId,registered),
               slot->Flags!=0 || slot->SpiritbondOrCollectability!=0,entry.SealReward,balance,cap))continue;
            candidate=new(visibleRow,entry.ItemId,entry.Inventory,entry.Slot,entry.SealReward,balance,free,info.Name.ToString());
        }
        if(rows!=row)throw new InvalidOperationException("背包和筹备列表不一致，未交装。");
        return candidate;
    }

    private static unsafe bool DeliveryMatches(AddonGrandCompanySupplyReward* reward,string name)
    {
        // 防止排序、换页或手动操作使所选行漂移，只认游戏确认页上完整的装备名。
        for(uint id=23;id<=24;id++)
        {
            var text=reward->GetTextNodeById(id);
            if(text!=null && text->GetText().Value!=null &&
                MemoryHelper.ReadSeStringNullTerminated((nint)text->GetText().Value).TextValue==name)return true;
        }
        return false;
    }

    private unsafe string TickCompanyDelivery(CompanyTask task,CompanyPermissions access)
    {
        const string supply="GrandCompanySupplyList",reward="GrandCompanySupplyReward",menu="SelectString";
        var state=PlayerState.Instance();
        var inv=InventoryManager.Instance();
        if(inv==null || state==null || state->GrandCompany!=task.Company || state->GetGrandCompanyRank()<=5 ||
           typeof(InventoryManager).Assembly.GetName().Version is not {Major:7,Minor:58})
            return "failed:无法核对版本、阵营或军衔。";
        if(UnsafeWindow() || Visible("GrandCompanyExchange"))return "failed:其他对话框已打开，请人工检查。";
        if(companyDelivery==null)
        {
            if(Visible(menu) || Visible(reward))return "failed:请先退出对话。";
            var reason=InteractCompanyNpc(CompanyDesk(task.Company).Shop+1);
            if(reason!="")return "failed:"+reason;
            companyDelivery=new();
            companyDelivery.Wait(DeliveryStep.Menu);
            return "running";
        }
        var run=companyDelivery;
        if(Environment.TickCount64>=run.Deadline)return $"failed:等待筹备超时（{run.Step}），请核实背包及余额。";
        var list=(AddonGrandCompanySupplyList*)Ready(supply);
        if(run.Step==DeliveryStep.Menu)
        {
            var choices=Ready(menu);
            if(choices==null)return "running";
            int index=NamedEntry(choices,"筹备任务");
            if(index<0)return "failed:未找到筹备任务。";
            run.Wait(DeliveryStep.List);
            SelectEntry(choices,index);
            return "running";
        }
        if(run.Step==DeliveryStep.List)
        {
            if(list==null)return "running";
            run.Window=list->Id;
            run.Wait(DeliveryStep.Scan);
            CompanyTab(&list->AtkUnitBase,13);
            return "running";
        }
        if(run.Step==DeliveryStep.Close)
        {
            if(Visible(supply))return "running";
            var choices=Ready(menu);
            if(choices!=null)
            {
                if(NamedEntry(choices,"筹备任务")<0)return "failed:人事负责人对话已切换。";
                run.Wait(DeliveryStep.Leave);
                SelectEntry(choices,-1);
            }
            else if(BlockingReason()=="" && ActionIdle())return "succeeded";
            return "running";
        }
        if(run.Step==DeliveryStep.Leave)return !Visible(menu) && BlockingReason()=="" && ActionIdle()?"succeeded":"running";
        if(list==null || list->Id!=run.Window)return "failed:筹备窗口已切换。";
        if(run.Step==DeliveryStep.Scan)
        {
            if(list->SelectedTab!=2)return "running";
            if(Visible(reward))return "failed:出现非本次选择的筹备窗口。";
            if(inv->GetEmptySlotsInBag()>=task.Slots || DeliveryCandidate(list,access,task.Company) is not {} next)
            {
                if(run.Count==0)return "failed:没有可安全交纳的白名单装备，或军票剩余容量不足。";
                run.Wait(DeliveryStep.Close);
                SelectEntry(&list->AtkUnitBase,-1);
                return "running";
            }
            run.Selected=next;
            run.Wait(DeliveryStep.Reward);
            AtkValue* args=stackalloc AtkValue[3];
            args[0]=default;args[1]=default;args[2]=default;
            args[0].SetInt(1);args[1].SetInt(next.Row);
            list->FireCallback(3,args,true);
            return "running";
        }
        var selected=run.Selected!;
        if(run.Step==DeliveryStep.Reward)
        {
            var dialog=(AddonGrandCompanySupplyReward*)Ready(reward);
            if(dialog==null || dialog->DeliverButton==null || !dialog->DeliverButton->IsEnabled)return "running";
            if(dialog->DeliverButton->OwnerNode==null || dialog->DeliverButton->OwnerNode->NodeId!=38 ||
               !DeliveryMatches(dialog,selected.Name) || selected!=DeliveryCandidate(list,access,task.Company))
                return "failed:筹备确认页、装备、保护规则或余额不符，未确认交纳。";
            run.Wait(DeliveryStep.Verify);
            CompanyClick(&dialog->AtkUnitBase,dialog->DeliverButton->OwnerNode);
            return "running";
        }
        if(Visible(reward))return "running";
        var original=inv->GetInventorySlot(selected.Page,selected.Slot);
        var seals=inv->GetCompanySeals(task.Company);
        if(original==null || original->ItemId!=0 || seals==selected.Seals)return "running";
        if(inv->GetEmptySlotsInBag()!=selected.Free+1 || seals<selected.Seals+selected.Reward ||
           seals>selected.Seals+(selected.Reward*3+1)/2)return "failed:交装后数量或军票变化异常。";
        run.Count++;
        log.Information($"CrossSort 已核实交装 {selected.Id} · 收到 {seals-selected.Seals} 军票");
        run.Wait(DeliveryStep.Scan);
        return "running";
    }
}
