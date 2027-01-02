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
    private enum DeliveryStep { Menu,List,Scan,Reward,Verify,Reopen,Close,Leave }
    private sealed record DeliveryItem(int Row,uint Id,InventoryType Page,int Slot,int Reward,int Seals,int Free,string Name);
    private sealed class DeliveryRun
    {
        internal DeliveryStep Step;
        internal ushort Window;
        internal DeliveryItem? Selected;
        internal int Count;
        internal bool CapacityBlocked;
        internal long Deadline;
        internal void Wait(DeliveryStep next)
        {
            Step=next;
            Deadline=Environment.TickCount64+10000;
        }
    }
    private DeliveryRun? companyDelivery;

    private unsafe DeliveryItem? DeliveryCandidate(AddonGrandCompanySupplyList* list,DeliveryRules access,byte gc,
        out bool capacityBlocked)
    {
        capacityBlocked=false;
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
        if(!access.RequireWhitelist && (!access.Valid || free is <0 or >140 || !CompanyTask.ValidSeals(balance,cap)))
            throw new InvalidOperationException("无法核实装备限制、背包或军票容量。");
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
            if(!access.RequireWhitelist && (entry.ItemId is 0 or >999999 || entry.Slot>=35 || (uint)entry.Inventory>3))
                throw new InvalidOperationException("筹备列表装备或格位无效。");
            if(candidate!=null || !access.Listed(entry.ItemId) || entry.IsHighQuality ||
               entry.IsArmouryGearsetItem || entry.Slot>=35 || (uint)entry.Inventory>3)continue;
            var item=data.GetExcelSheet<Item>().GetRowOrDefault(entry.ItemId);
            if(item is not {} info || info.Name.IsEmpty)
            {
                if(access.RequireWhitelist)continue;
                throw new InvalidOperationException("无法读取筹备装备数据。");
            }
            if(info.EquipSlotCategory.RowId==0 || !access.Target(entry.ItemId,info.LevelItem.RowId) ||
               RelicWeapons.Identify(info,info.Name.ToString())!=0)continue;
            InventoryItem* slot;
            try{slot=SingleGear(entry.ItemId,true);}
            catch(InvalidOperationException e) when(access.RequireWhitelist || e is ProtectedGearException){continue;}
            if(slot==null || slot->ItemId!=entry.ItemId || slot->Container!=entry.Inventory || slot->Slot!=entry.Slot)
            {
                if(access.RequireWhitelist)continue;
                throw new InvalidOperationException("筹备装备和背包格位不一致。");
            }
            if(!CompanyTask.Eligible(access,entry.ItemId,info.LevelItem.RowId,(int)entry.Inventory,entry.Slot,slot->Quantity,
               ReservedGear(entry.ItemId) || ArmoryLayout.Registered(entry.ItemId,registered),
               slot->Flags!=0 || slot->SpiritbondOrCollectability!=0))continue;
            if(!CompanyTask.ValidReward(entry.SealReward))
                throw new InvalidOperationException("筹备报酬无效，已停止交装。");
            if(!CompanyTask.RewardFits(entry.SealReward,balance,cap))
            {
                capacityBlocked=true;
                continue;
            }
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

    private unsafe bool VerifyDeliveryReward(AddonGrandCompanySupplyReward* dialog,DeliveryItem selected,
        DeliveryRules access,byte gc)
    {
        var values=dialog->AtkValuesSpan;
        var inv=InventoryManager.Instance();
        if(inv==null || dialog->AtkValues==null || values.Length<12 || values[9].Type!=AtkValueType.UInt ||
           values[11].Type!=AtkValueType.Bool || values[11].Bool || !DeliveryMatches(dialog,selected.Name))
            return false;
        var info=data.GetExcelSheet<Item>().GetRowOrDefault(selected.Id);
        if(info is not {} row || row.Name.ToString()!=selected.Name || row.EquipSlotCategory.RowId==0 ||
           RelicWeapons.Identify(row,selected.Name)!=0)return false;
        var slot=SingleGear(selected.Id,true);
        int seals=checked((int)inv->GetCompanySeals(gc));
        return slot!=null && CompanyTask.SameDelivery(selected.Id,(int)selected.Page,selected.Slot,
            selected.Seals,selected.Free,selected.Reward,slot->ItemId,(int)slot->Container,slot->Slot,
            seals,checked((int)inv->GetEmptySlotsInBag()),values[9].UInt) &&
            CompanyTask.CanDeliver(access,selected.Id,row.LevelItem.RowId,(int)slot->Container,slot->Slot,slot->Quantity,
                ReservedGear(selected.Id) || ArmoryLayout.Registered(selected.Id,RegisteredGear()),
                slot->Flags!=0 || slot->SpiritbondOrCollectability!=0,selected.Reward,seals,
                checked((int)inv->GetMaxCompanySeals(gc)));
    }

    private unsafe string TickCompanyDelivery(CompanyTask task,CompanyPermissions? legacy)
    {
        var access=task.Delivery(legacy);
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
        if(run.Step is DeliveryStep.Close or DeliveryStep.Leave)
        {
            var choices=Ready(menu);
            var exit=CompanyTask.ExitDelivery(Visible(supply),Visible(reward),Visible(menu),
                choices!=null,run.Step==DeliveryStep.Leave,BlockingReason()=="" && ActionIdle());
            if(exit==DeliveryExit.UnexpectedReward)return "failed:退出筹备时出现意外的报酬窗口。";
            if(exit==DeliveryExit.Done)return "succeeded";
            if(exit!=DeliveryExit.CloseMenu || choices==null)return "running";
            if(NamedEntry(choices,"筹备任务")<0)return "failed:人事负责人对话已切换。";
            run.Wait(DeliveryStep.Leave);
            SelectEntry(choices,-1);
            return "running";
        }
        // 国服交纳后会重建列表并分配新 ID。先核实到账，再重新绑定，不能复用上一行。
        if(run.Step==DeliveryStep.Reopen)
        {
            if(list==null || !CompanyTask.CanResumeDelivery(run.Count,(int)list->SelectedTab,
                (int)list->SelectedFilter,Visible(reward)))return "running";
            run.Window=list->Id;
            run.Wait(DeliveryStep.Scan);
            return "running";
        }
        if(run.Step!=DeliveryStep.Verify && list!=null && list->Id!=run.Window)
            return "failed:筹备窗口已切换。";
        if(run.Step==DeliveryStep.Scan)
        {
            if(list==null)return "running";
            if(list->SelectedTab!=2)return "running";
            if(Visible(reward))return "failed:出现非本次选择的筹备窗口。";
            bool scan=task.NeedsDelivery(legacy,run.Count,checked((int)inv->GetEmptySlotsInBag()));
            bool capacityBlocked=false;
            if(!scan || DeliveryCandidate(list,access,task.Company,out capacityBlocked) is not {} next)
            {
                if(!task.CanFinishDelivery(run.Count,scan))return task.IsGeneral
                    ? "failed:请核对背包空格、筹备报酬和军票容量。"
                    : "failed:没有可交装备。请核对白名单、排除清单、品级和军票容量。";
                run.CapacityBlocked=capacityBlocked;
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
            if(!task.NeedsDelivery(legacy,run.Count,checked((int)inv->GetEmptySlotsInBag())) ||
               dialog->DeliverButton->OwnerNode==null || dialog->DeliverButton->OwnerNode->NodeId!=38 ||
               !VerifyDeliveryReward(dialog,selected,access,task.Company) ||
               (list!=null && selected!=DeliveryCandidate(list,access,task.Company,out _)))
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
        run.Selected=null;
        log.Information($"CrossSort 已核实交装 {selected.Id} · 收到 {seals-selected.Seals} 军票");
        run.Wait(DeliveryStep.Reopen);
        return "running";
    }
}
